// SceneSandbox — the pixel-art proof scene (Nearest filtering, PixelPerfect camera).
//
// Proves: crisp integer-scaled pixel art, a REAL tilemap world (AmoyFeels.Tilemaps:
// ground + obstacle layers, collision built from the obstacle layer), a flipbook
// player (AmoyFeels.Animate: walk/idle clips, flip X by direction), Box2D bodies +
// sensors (coin pickups fire OnSensorEnter), parallax backgrounds + camera follow
// (AmoyFeels.Feel), coin juice (shake + particles + an OutBack pop tween from
// AmoyFeels.Tween), gamepad/keyboard movement through ActionMap/InputHub, and small
// NEAREST-filtered "pixel text" for the HUD.
//
// World convention: the tilemap owns the coordinates — 24x16 tiles of 16px starting at
// the world origin, ROW 0 = TOP (Y-up), so the map spans world [0,384]x[0,256].

using System.Globalization;
using AmoyFeels;
using PopTween = AmoyFeels.Tween; // the AmoyFeels.Tween NAMESPACE shadows the Tween class inside AmoyFeels.* — alias it
using IOPath = System.IO.Path;


namespace AmoyFeels.DemoGame;

sealed class SceneSandbox : IDemoScene, IWorldProbe
{
    const float TileSize = 16f;
    const int MapTilesX = 24;
    const int MapTilesY = 16;
    const float MoveSpeed = 96f; // pixels per second

    // TileSet indices (Art.TileSheet, row-major): 0/1 grass checker pair,
    // 2 stone border, 3 rock obstacle. Tiles >= FirstSolidTile block movement.
    const int TileGrassLight = 0;
    const int TileGrassDark = 1;
    const int TileStone = 2;
    const int TileRock = 3;
    const int FirstSolidTile = 2;

    readonly Renderer _renderer;
    readonly InputHub _hub;
    readonly ActionMap _map;
    readonly AmoyFeels.AudioPlayer? _audio;
    readonly AmoyFeels.SoundHandle _blip;
    readonly AmoyFeels.Bus? _bus;

    void PlayBlip()
    {
        if (_audio is not null && _bus is not null)
            _audio.Play(_blip, 1f, _bus);
    }
    readonly GameClock _gameplay;
    readonly GameClock _ui; // pop tweens tick here so they finish inside the hit-stop
    readonly FixedStepAccumulator _fixed = new(1f / 60f, 8);

    readonly OrthoCamera2D _camera = new()
    {
        Position = new float2(192, 128),
        Zoom = 2,
        PixelPerfect = true, // crisp pixel art: integer zoom + snapped sprite positions
        ViewSize = new float2(480, 270),
    };

    // The follow driver owns _camera; drawing goes through _drawCamera so the shake
    // offset never leaks into the follow state (and the HUD stays screen-fixed).
    readonly OrthoCamera2D _drawCamera = new()
    {
        Position = new float2(192, 128),
        Zoom = 2,
        PixelPerfect = true,
        ViewSize = new float2(480, 270),
    };

    readonly SdfFont _hudFont;
    readonly Texture2D _hudText;
    readonly Texture2D _coin;
    readonly Texture2D _white;
    readonly Texture2D _spark;

    // Tile world (AmoyFeels.Tilemaps). File-backed for hot reload (M8): seeded to
    // disk on first run, re-imported from Tiled CSV on change.
    TileMap _tileMap;
    readonly string[] _tileCsvPaths = null!;
    readonly string _playerBmpPath = null!;
    readonly TileSet _tileSet;
    TileMapCollision _tileCollision = null!;

    // Player flipbook (AmoyFeels.Animate).
    Texture2D _walkTex;
    SpriteSheet _walkSheet;
    AnimationClip _walkClip;
    AnimationClip _idleClip;
    readonly Animator _animator = new();
    bool _facingLeft;

    // Feel (AmoyFeels.Feel): follow camera, trauma shake, particle bursts, parallax.
    readonly CameraFollow2D _follow;
    readonly ScreenShake _shake = new();
    readonly ParticleSystem2D _particles = new(256);
    readonly ParallaxLayer _skyLayer;
    readonly ParallaxLayer _hillLayer;

    // Coin-juice pops (AmoyFeels.Tween): a quick OutBack scale-pop that then disappears.
    sealed class Pop
    {
        public float2 Pos;
        public float Scale = 1f;
        public float Flash;
    }

    readonly List<Pop> _pops = [];
    readonly TweenManager _tweens = new();

    PhysicsWorld2D _physics = null!;
    readonly List<(Body2DHandle Handle, float2 Pos, bool Collected)> _coins = [];

    /// <summary>Coin-pickup bot (AMOYFEELS_BOT=1): seeks the nearest uncollected coin each
    /// frame — the headless gameplay E2E test drives the real movement + sensor pickups.</summary>
    readonly bool _bot = Environment.GetEnvironmentVariable("AMOYFEELS_BOT") == "1";
    NavGrid? _navGrid;
    Pathfinder? _pathfinder;
    readonly Path _botPath = new();
    float2 _botTarget = new(float.MinValue, float.MinValue);
    float _botRepath;
    int _botWaypoint;
    Body2DHandle _player;
    float2 _playerStart;
    bool _sensorsHooked;
    int _paintedTiles;

    // Materials & effects (M7): player palette swap + white-flash channel.
    Material2D? _paletteMaterial;
    Texture2D[] _palettes = [];
    int _paletteIndex;
    float _playerFlash;
    int _flashCount;

    public SceneSandbox(Renderer renderer, InputHub hub, ActionMap map, AmoyFeels.AudioPlayer? audio, AmoyFeels.Bus? bus,
        string fontPath, GameClock gameplay, GameClock ui)
    {
        _renderer = renderer;
        _hub = hub;
        _map = map;
        _audio = audio;
        _bus = bus;
        _gameplay = gameplay;
        _ui = ui;
        _blip = audio is null ? default : audio.LoadTone(1320, 0.07f, 0.35f);

        // SDF glyphs: crisp at any zoom — the per-size bitmap atlas is retired.
        _hudFont = new SdfFont(renderer, fontPath, 12, SystemFont.FindEmojiFont());

        // File-backed assets (M8 hot reload): seed assets/ on first run from the
        // procedural art, then load through the real loaders — editing a seeded file
        // (with `watch on`) reloads it live via ReloadPlayerTexture/ReloadTileMap.
        var assetsDir = IOPath.Combine(Environment.CurrentDirectory, "assets");
        Directory.CreateDirectory(assetsDir);
        _tileCsvPaths =
        [
            IOPath.Combine(assetsDir, "tilemap.ground.csv"),
            IOPath.Combine(assetsDir, "tilemap.obstacles.csv")
        ];
        _playerBmpPath = IOPath.Combine(assetsDir, "player.bmp");
        if (!File.Exists(_tileCsvPaths[0]) || !File.Exists(_tileCsvPaths[1]))
            ExportCsvMap(BuildTileMap());
        if (!File.Exists(_playerBmpPath))
            Bmp.Save(_playerBmpPath, 64, 16, Art.WalkSheet(16));

        // Tilemap: one 4-tile sheet (grass x2, stone, rock), 2 layers.
        _tileSet = new TileSet(renderer.CreateTexture2D(64, 16, Art.TileSheet(16)), 16, 16);
        renderer.SetFilter(_tileSet.Texture!, TextureFilter.Nearest);
        _tileMap = LoadCsvMap();
        _paintedTiles = CountPaintedTiles();

        if (_bot)
        {
            // A* nav grid from the obstacle layer: empty (no tile) and non-solid tiles are
            // walkable; stone/rock (>= FirstSolidTile) block. Eroded by the player radius.
            // A* nav grid from the obstacle layer: empty (no tile) and non-solid tiles are
            // walkable; stone/rock (>= FirstSolidTile) block. Eroded by the player radius.
            var navWalk = new bool[MapTilesX, MapTilesY];
            for (var y = 0; y < MapTilesY; y++)
                for (var x = 0; x < MapTilesX; x++)
                    navWalk[x, y] = _tileMap.GetTile(1, x, y) < FirstSolidTile;
            _navGrid = NavGrid.FromBoolGrid(navWalk, TileSize).Eroded(6f);
            _pathfinder = new Pathfinder(_navGrid);
        }

        // Player flipbook: 4-frame walk sheet -> SpriteSheet -> clips -> Animator.
        var walk = TextureLoader.Load(_playerBmpPath);
        _walkTex = renderer.CreateTexture2D(walk.Width, walk.Height, walk.Rgba);
        renderer.SetFilter(_walkTex, TextureFilter.Nearest);
        _walkSheet = new SpriteSheet(walk.Width, walk.Height, 16, 16, 4);
        _walkClip = new AnimationClip("walk", _walkSheet.AllFrames(), loop: true, defaultFrameDuration: 0.12f);
        _idleClip = new AnimationClip("idle", [_walkSheet.Frame(0)], loop: true, defaultFrameDuration: 0.25f);

        _coin = renderer.CreateTexture2D(8, 8, Art.Coin());
        renderer.SetFilter(_coin, TextureFilter.Nearest);
        _white = renderer.CreateTexture2D(4, 4, Art.White());
        renderer.SetFilter(_white, TextureFilter.Nearest);
        _spark = renderer.CreateTexture2D(8, 8, Art.Glow(8));
        renderer.SetFilter(_spark, TextureFilter.Nearest);

        // Palette swap (M7): one PaletteSwap material + three N×1 recolor strips (Nearest).
        _paletteMaterial = BuiltInMaterials.PaletteSwap(renderer);
        _palettes = new Texture2D[3];
        for (var i = 0; i < _palettes.Length; i++)
        {
            _palettes[i] = renderer.CreateTexture2D(8, 1, Art.PaletteStrip(i + 1, 8));
            renderer.SetFilter(_palettes[i], TextureFilter.Nearest);
        }

        // Parallax backgrounds: two depth layers. The brief's 0.3/0.6 are the
        // HORIZONTAL drift; Y factor 0 keeps each layer screen-anchored vertically so
        // it always covers the view (Parallax tiles horizontally only, RepeatX).
        var sky = renderer.CreateTexture2D(256, 256, Art.Gradient(256,
            new float4(0.16f, 0.20f, 0.38f, 1), new float4(0.42f, 0.48f, 0.66f, 1), new float4(0.72f, 0.56f, 0.44f, 1)));
        var hills = renderer.CreateTexture2D(128, 128, Art.Glow(128));
        _skyLayer = new ParallaxLayer
        {
            Texture = sky,
            ScrollFactor = new float2(0.3f, 0f),
            Offset = new float2(0, 128),
            Tint = new float4(1, 1, 1, 0.9f),
            DrawLayer = -2,
            RepeatX = true,
        };
        _hillLayer = new ParallaxLayer
        {
            Texture = hills,
            ScrollFactor = new float2(0.6f, 0f),
            Offset = new float2(64, 96),
            Tint = new float4(0.55f, 0.62f, 0.85f, 0.55f),
            DrawLayer = -1,
            RepeatX = true,
        };

        _follow = new CameraFollow2D(_camera) { Deadzone = new float2(6, 6) };
    }

    /// <summary>Collected coin count (HUD + console + self-test).</summary>
    public int Score { get; private set; }

    /// <summary>Coins still on the map.</summary>
    public int CoinsRemaining
    {
        get
        {
            var n = 0;
            foreach (var (_, _, collected) in _coins)
                if (!collected)
                    n++;
            return n;
        }
    }

    /// <summary>Short status line for the HUD (tile + collision-body counts included).</summary>
    public string Status => $"coins {Score}/{_coins.Count}  tiles {_paintedTiles}  bodies {TileBodyCount}";

    /// <summary>Static collision bodies built from the obstacle layer (HUD + self-test).</summary>
    public int TileBodyCount => _tileCollision?.BodyCount ?? 0;

    /// <summary>All live physics bodies (tile collision + coins + player) — stats panel.</summary>
    public int PhysicsBodyCount => TileBodyCount + _coins.Count + 1;

    // ---- IWorldProbe (P1 editor panels) -------------------------------------------
    // Entity ids: 1 = player, 2.. = coins (stable list indices). Collected coins stay
    // listed. Writable seams use real engine APIs only (velocity via SetLinearVelocity,
    // the player's flash channel): Transform.Position is read-only because
    // PhysicsWorld2D v1 has no body teleport.

    public void ListEntities(List<EntityInfo> into)
    {
        into.Add(new EntityInfo { Id = 1, Name = "player", Parent = 0 });
        for (var i = 0; i < _coins.Count; i++)
            into.Add(new EntityInfo
            {
                Id = 2 + i,
                Name = _coins[i].Collected ? $"coin {i} (collected)" : $"coin {i}",
                Parent = 0,
            });
    }

    public IEnumerable<FieldDesc> Describe(int id, string typeName)
    {
        if (!TryHandle(id, out var handle) || !_physics.TryGetBody(handle, out var body))
            return Array.Empty<FieldDesc>();

        switch (typeName)
        {
            case "Transform":
                return new[]
                {
                    new FieldDesc { Name = "Position", Kind = FieldKind.Vec2,
                        Value = FieldText.Vec2(body.Position.X, body.Position.Y), Writable = false },
                    new FieldDesc { Name = "Rotation", Kind = FieldKind.Float,
                        Value = FieldText.Float(body.Rotation), Writable = false },
                };
            case "PhysicsBody":
            {
                var vel = _physics.GetLinearVelocity(handle);
                return new[]
                {
                    new FieldDesc { Name = "BodyType", Kind = FieldKind.Enum,
                        Value = body.IsSensor ? "sensor" : "dynamic", Writable = false },
                    new FieldDesc { Name = "Awake", Kind = FieldKind.Bool,
                        Value = FieldText.Bool(body.IsAwake), Writable = false },
                    // Velocity is read-only here on purpose (live-proven): the player's
                    // velocity is re-driven from input every frame, and the coins are
                    // static sensors (Box2D silently ignores SetLinearVelocity on those).
                    new FieldDesc { Name = "Velocity", Kind = FieldKind.Vec2,
                        Value = FieldText.Vec2(vel.X, vel.Y), Writable = false },
                };
            }
            case "Sprite2D":
                return id == 1
                    ? new[]
                    {
                        new FieldDesc { Name = "Texture", Kind = FieldKind.String,
                            Value = "player", Writable = false },
                        new FieldDesc { Name = "Flash", Kind = FieldKind.Float,
                            Value = FieldText.Float(_playerFlash), Writable = true },
                    }
                    : new[]
                    {
                        new FieldDesc { Name = "Texture", Kind = FieldKind.String,
                            Value = "coin", Writable = false },
                        new FieldDesc { Name = "Collected", Kind = FieldKind.Bool,
                            Value = FieldText.Bool(_coins[id - 2].Collected), Writable = false },
                    };
            default:
                return Array.Empty<FieldDesc>();
        }
    }

    public void SetField(int id, string typeName, string field, string value)
    {
        if (!TryHandle(id, out var handle))
            throw new ArgumentException($"unknown entity {id}");

        // Values arrive pre-validated and invariant-canonicalized ("x,y", "0.5").
        switch (typeName, field)
        {
            case ("Sprite2D", "Flash") when id == 1:
                _playerFlash = float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                return;
            default:
                throw new ArgumentException($"{typeName}.{field} is not writable in this scene");
        }
    }

    bool TryHandle(int id, out Body2DHandle handle)
    {
        if (id == 1)
        {
            handle = _player;
            return true;
        }
        if (id >= 2 && id - 2 < _coins.Count)
        {
            handle = _coins[id - 2].Handle;
            return true;
        }
        handle = default;
        return false;
    }

    /// <summary>Alive particles (AmoyFeels.Feel emission-order pool walk) — stats panel.</summary>
    public int AliveParticleCount
    {
        get
        {
            var n = 0;
            for (var i = _particles.NextAliveSlot(-1); i >= 0; i = _particles.NextAliveSlot(i))
                n++;
            return n;
        }
    }

    /// <summary>Painted (non-empty) tiles across both layers (HUD).</summary>
    public int PaintedTiles => _paintedTiles;

    /// <summary>Player flipbook state "clip:frame" (self-test: animation advances while moving).</summary>
    public string PlayerAnimState => $"{_animator.CurrentClip?.Name ?? "none"}:{_animator.CurrentFrameIndex}";

    /// <summary>Completed coin-pop tweens (self-test: the OutBack pop reaches its target).</summary>
    public int PopCompletedCount { get; private set; }

    /// <summary>Current screen-shake trauma (self-test: decays below 0.05 within 2.5 s).</summary>
    public float ShakeTrauma => _shake.Trauma;

    /// <summary>Player position in world px (self-test diagnostics).</summary>
    public float2 PlayerPosition => BodyPos(_player);

    /// <summary>Player velocity in px/s (self-test diagnostics).</summary>
    public float2 PlayerVelocity => _physics.GetLinearVelocity(_player);

    /// <summary>The world's gravity (console command target; meaningless for top-down but real).</summary>
    public void SetGravity(float y) => _physics.SetGravity(new float2(0, y));

    /// <summary>Drops n extra coins near the player (console command).</summary>
    public void SpawnCoins(int n)
    {
        var playerPos = BodyPos(_player);
        for (var i = 0; i < n; i++)
        {
            var angle = i * 2.4f;
            var pos = playerPos + new float2(MathF.Cos(angle) * (40 + i * 8), MathF.Sin(angle) * (40 + i * 8));
            AddCoin(pos);
        }
    }

    /// <summary>Rebuilds the world (used by Enter and the scene switch).</summary>
    public void Enter()
    {
        Score = 0;
        _coins.Clear();
        ResetJuice();
        if (_physics is not null)
            _physics.Dispose();
        _physics = new PhysicsWorld2D(new float2(0, 0)); // top-down: no gravity
        _sensorsHooked = false;
        _playerStart = new float2(MapTilesX * TileSize * 0.5f, MapTilesY * TileSize * 0.5f);
        BuildWorld();
    }

    void ResetJuice()
    {
        _pops.Clear();
        _tweens.KillAll();
        _particles.Clear();
        _shake.Reset();
        PopCompletedCount = 0;
    }

    /// <summary>
    /// The tilemap world: ground layer = grass checker, obstacle layer = a stone
    /// border ring plus a few rock runs (kept clear of the centre corridor the
    /// self-test drives through). Row 0 = TOP per the Tilemaps convention.
    /// </summary>
    // ---------------------------------------------------------------- hot reload

    /// <summary>Writes the map's layers as Tiled CSV files (cell = tile index + 1,
    /// 0 = empty — TileMapIO.FromCsvLayers' documented convention).</summary>
    void ExportCsvMap(TileMap map)
    {
        for (var layer = 0; layer < 2; layer++)
        {
            var rows = new List<string>(MapTilesY);
            for (var y = 0; y < MapTilesY; y++)
            {
                var cells = new string[MapTilesX];
                for (var x = 0; x < MapTilesX; x++)
                {
                    var tile = map.GetTile(layer, x, y);
                    cells[x] = (tile < 0 ? 0 : tile + 1).ToString(CultureInfo.InvariantCulture);
                }
                rows.Add(string.Join(',', cells));
            }
            File.WriteAllText(_tileCsvPaths[layer], string.Join('\n', rows) + "\n");
        }
    }

    TileMap LoadCsvMap()
    {
        var csvs = new[] { File.ReadAllText(_tileCsvPaths[0]), File.ReadAllText(_tileCsvPaths[1]) };
        return TileMapIO.FromCsvLayers(csvs, (int)TileSize, ["ground", "obstacles"]);
    }

    /// <summary>Hot reload: re-imports the tilemap CSVs and rebuilds the world via
    /// the existing Enter() seam (collision + physics). v1 honesty: rebuilding the
    /// world also resets player/coins to their start state — a tilemap edit is a
    /// world edit.</summary>
    public void ReloadTileMap()
    {
        _tileMap = LoadCsvMap();
        _paintedTiles = CountPaintedTiles();
        Enter();
    }

    /// <summary>Hot reload: re-reads player.bmp and swaps the walk texture.
    /// Swap contract: the NEW texture is created first (the watcher's Update() runs
    /// at frame start, outside Begin/EndFrame as Renderer.CreateTexture2D
    /// requires), then the sheet/clips rebuild against it. The old handle is
    /// dropped from use; GPU memory of replaced textures stays owned by the
    /// renderer until its Dispose (per-texture free is a future Renderer API), so
    /// repeated reloads accumulate GPU memory within a dev session. Stated
    /// honestly rather than promised away.</summary>
    public void ReloadPlayerTexture()
    {
        var t = TextureLoader.Load(_playerBmpPath);
        var fresh = _renderer.CreateTexture2D(t.Width, t.Height, t.Rgba);
        _renderer.SetFilter(fresh, TextureFilter.Nearest);
        _walkTex = fresh;
        _walkSheet = new SpriteSheet(t.Width, t.Height, 16, 16, 4);
        _walkClip = new AnimationClip("walk", _walkSheet.AllFrames(), loop: true, defaultFrameDuration: 0.12f);
        _idleClip = new AnimationClip("idle", [_walkSheet.Frame(0)], loop: true, defaultFrameDuration: 0.25f);
    }

    TileMap BuildTileMap()
    {
        var map = new TileMap(MapTilesX, MapTilesY, (int)TileSize);
        var ground = map.AddLayer("ground");
        var obstacles = map.AddLayer("obstacles");

        for (var y = 0; y < MapTilesY; y++)
        {
            for (var x = 0; x < MapTilesX; x++)
                map.SetTile(ground, x, y, (x + y) % 2 == 0 ? TileGrassLight : TileGrassDark);
        }

        // Stone border ring.
        for (var x = 0; x < MapTilesX; x++)
        {
            map.SetTile(obstacles, x, 0, TileStone);
            map.SetTile(obstacles, x, MapTilesY - 1, TileStone);
        }

        for (var y = 1; y < MapTilesY - 1; y++)
        {
            map.SetTile(obstacles, 0, y, TileStone);
            map.SetTile(obstacles, MapTilesX - 1, y, TileStone);
        }

        // Rock runs — obstacle patches away from the centre corridor (cols 10-14).
        for (var x = 3; x <= 6; x++)
            map.SetTile(obstacles, x, 4, TileRock);
        for (var x = 17; x <= 20; x++)
            map.SetTile(obstacles, x, 6, TileRock);
        for (var x = 3; x <= 6; x++)
            map.SetTile(obstacles, x, 11, TileRock);
        for (var x = 16; x <= 19; x++)
            map.SetTile(obstacles, x, 13, TileRock);
        map.SetTile(obstacles, 8, 2, TileRock);
        map.SetTile(obstacles, 8, 3, TileRock);
        map.SetTile(obstacles, 15, 12, TileRock);
        map.SetTile(obstacles, 15, 13, TileRock);

        return map;
    }

    int CountPaintedTiles()
    {
        var n = 0;
        for (var layer = 0; layer < _tileMap.LayerCount; layer++)
        {
            for (var y = 0; y < MapTilesY; y++)
            {
                for (var x = 0; x < MapTilesX; x++)
                {
                    if (_tileMap.GetTile(layer, x, y) >= 0)
                        n++;
                }
            }
        }

        return n;
    }

    void BuildWorld(bool defaultCoins = true)
    {
        HookSensors();

        // The obstacle layer becomes the static collision (greedy run merge). This
        // replaces the old hand-placed border walls and rocks entirely.
        _tileCollision = new TileMapCollision(_physics, _tileMap, static t => t >= FirstSolidTile);
        _tileCollision.BuildStatic(1);

        // Player: dynamic circle, velocity-driven (top-down movement).
        _player = _physics.AddDynamicCircle(_playerStart, 7, 1);

        // Coins as sensors — one sits exactly 40px straight above the player so the
        // self-test can drive into it deterministically. A restored save replaces these
        // with its own coin list (positions included, so `spawn` coins survive).
        if (!defaultCoins)
            return;
        AddCoin(_playerStart + new float2(0, 40));
        AddCoin(new float2(120, 200));
        AddCoin(new float2(264, 192));
        AddCoin(new float2(104, 72));
        AddCoin(new float2(280, 64));
        AddCoin(new float2(192, 216));
    }

    void HookSensors()
    {
        if (_sensorsHooked)
            return;
        _sensorsHooked = true;
        _physics.OnSensorEnter += (sensor, visitor) =>
        {
            if (visitor.Id != _player.Id)
                return;
            for (var i = 0; i < _coins.Count; i++)
            {
                if (_coins[i].Handle.Id != sensor.Id || _coins[i].Collected)
                    continue;
                _coins[i] = (_coins[i].Handle, _coins[i].Pos, true);
                Score++;
                PlayBlip();
                Log.Info($"coin collected: score {Score}/{_coins.Count}");
                if (_bot)
                    Console.WriteLine($"[bot] coin {Score}/{_coins.Count} collected");
                Juice(_coins[i].Pos);
            }
        };
    }

    /// <summary>
    /// The coin-pickup juice: trauma shake, a gold particle burst, and an OutBack
    /// scale-pop that then disappears. The pop tween runs on the UI clock so it
    /// finishes even inside the 0.08 s hit-stop that follows a pickup.
    /// </summary>
    void Juice(float2 pos)
    {
        _shake.AddTrauma(0.35f);

        _particles.Emit(new ParticleConfig
        {
            Position = pos,
            VelocityMin = new float2(-70, -40),
            VelocityMax = new float2(70, 140),
            LifeSecondsMin = 0.4f,
            LifeSecondsMax = 0.6f,
            SizeStart = new float2(3, 3),
            SizeEnd = new float2(1, 1),
            ColorStart = new float4(1f, 0.85f, 0.3f, 1f),
            ColorEnd = new float4(1f, 0.55f, 0.1f, 0f),
            GravityY = -260f,
        }, 14);

        var pop = new Pop { Pos = pos, Flash = 1f };
        _pops.Add(pop);
        var tween = new PopTween(v => pop.Scale = v, 1f, 1.8f, 0.18f, EaseKind.OutBack);
        tween.OnComplete += () =>
        {
            _pops.Remove(pop);
            PopCompletedCount++;
        };
        _tweens.Add(tween);
        // M7: the collected coin flashes white over the pop's lifetime (effects channel).
        _tweens.Add(new PopTween(v => pop.Flash = v, 1f, 0f, 0.18f, EaseKind.Linear));
    }

    /// <summary>Active player palette: 0 = material off, 1..3 = PaletteSwap recolors.</summary>
    public int PaletteIndex => _paletteIndex;

    /// <summary>How many times <see cref="FlashPlayer"/> fired. Persistent — the flash itself fades in ~0.4 s.</summary>
    public int FlashCount => _flashCount;

    /// <summary>Sets the player's palette-swap recolor (0 = plain draw, 1..3 = palette strips).</summary>
    public void SetPalette(int index) => _paletteIndex = Math.Clamp(index, 0, _palettes.Length);

    /// <summary>Fires the player's white flash (effects channel; fades over ~0.4 s of scene time).</summary>
    public void FlashPlayer()
    {
        _playerFlash = 1f;
        _flashCount++;
    }

    void AddCoin(float2 pos)
    {
        var handle = _physics.AddSensorBox(pos, new float2(6, 6));
        _coins.Add((handle, pos, false));
    }

    public void Update(float dt)
    {
        // Movement: WASD/arrows/dpad via ActionMap, left stick via InputHub (Y-up stick).
        var move = new float2(0, 0);
        if (_map.IsDown("left"))
            move.X -= 1;
        if (_map.IsDown("right"))
            move.X += 1;
        if (_map.IsDown("up"))
            move.Y += 1;
        if (_map.IsDown("down"))
            move.Y -= 1;
        move += _hub.GetGamepad(0).LeftStick;

        // Coin-pickup bot (AMOYFEELS_BOT=1, the headless gameplay test): seek the nearest
        // uncollected coin through the REAL movement path — physics velocity, sensor
        // pickups, juice — exactly what a player's stick would do.
        if (_bot)
        {
            var hero = BodyPos(_player);

            // nearest uncollected coin
            float2? target = null;
            var bestDist = float.MaxValue;
            foreach (var (_, pos, collected) in _coins)
            {
                if (collected) continue;
                var d = pos - hero;
                var mag = d.X * d.X + d.Y * d.Y;
                if (mag < bestDist) { bestDist = mag; target = pos; }
            }

            if (target is { } coinPos)
            {
                // repath on a timer or when the target coin changes
                _botRepath -= dt;
                if (_botRepath <= 0f || _botTarget != coinPos)
                {
                    _botRepath = 0.4f;
                    _botTarget = coinPos;
                    _pathfinder!.FindPath(_navGrid!.WorldToCell(hero), _navGrid.WorldToCell(coinPos), _botPath);
                    PathSmoother.Smooth(_botPath);
                    _botWaypoint = Math.Min(1, _botPath.WaypointCount - 1);
                }

                // steer through the smoothed waypoints
                if (_botPath.Status == PathStatus.Found && _botPath.WaypointCount > 0)
                {
                    var wp = _botPath.WaypointAt(Math.Min(_botWaypoint, _botPath.WaypointCount - 1));
                    var to = wp - hero;
                    var toLen = MathF.Sqrt(to.X * to.X + to.Y * to.Y);
                    if (toLen < 5f && _botWaypoint < _botPath.WaypointCount - 1)
                    {
                        _botWaypoint++;
                        wp = _botPath.WaypointAt(_botWaypoint);
                        to = wp - hero;
                        toLen = MathF.Sqrt(to.X * to.X + to.Y * to.Y);
                    }
                    if (toLen > 2f)
                        move = to / toLen;
                }
            }
        }

        var len = MathF.Sqrt(move.X * move.X + move.Y * move.Y);
        if (len > 1f)
            move /= len;

        _physics.SetLinearVelocity(_player, move * MoveSpeed);
        // Fixed-rate physics on the gameplay clock: TimeScale (slow-mo/hit-stop) and the
        // pause freeze reach the simulation automatically (AmoyFeels.Time).
        _fixed.Advance(_gameplay, _physics.Step);

        // Flipbook (AmoyFeels.Animate) on the gameplay clock: walk while moving,
        // idle when still, flip X by horizontal direction.
        var vel = _physics.GetLinearVelocity(_player);
        var moving = vel.X * vel.X + vel.Y * vel.Y > 4f;
        _animator.Play(moving ? _walkClip : _idleClip);
        if (vel.X < -4f)
            _facingLeft = true;
        else if (vel.X > 4f)
            _facingLeft = false;
        _animator.Update(dt);

        // Camera follow (deadzone + smoothing; PixelPerfect snapping is built in).
        _follow.Target = BodyPos(_player);
        _follow.Update(dt, vel);
        _shake.Update(dt);

        // Juice tick. Pops deliberately run on the UI clock: the coin hit-stop zeroes
        // the gameplay delta for ~0.08 s and the pop should still finish.
        _particles.Update(dt);
        _tweens.Update(_ui.Delta);
        _playerFlash = MathF.Max(0f, _playerFlash - dt / 0.4f);
    }

    public void Draw(Renderer r, bool acceptInput)
    {
        // Shake is visual-only: applied to the draw camera, never to the follow state.
        _drawCamera.Position = _camera.Position + _shake.Offset;
        r.Begin2D(_drawCamera);

        var visible = new float2(_drawCamera.ViewSize.X / _drawCamera.Zoom, _drawCamera.ViewSize.Y / _drawCamera.Zoom);

        // ---- Parallax backgrounds (AmoyFeels.Feel): two depth layers behind all.
        Parallax.DrawLayer(r, _drawCamera, _skyLayer, visible);
        Parallax.DrawLayer(r, _drawCamera, _hillLayer, visible);

        // ---- Tilemap world (AmoyFeels.Tilemaps): ground + obstacles, culled to view.
        TileMapDraw.Draw(r, _tileMap, _tileSet, _drawCamera, 0, 0);
        TileMapDraw.Draw(r, _tileMap, _tileSet, _drawCamera, 1, 1);

        // ---- Layer 2: coins (collected ones stop drawing; their sensor stays —
        //      documented PhysicsWorld2D v1 limitation: no per-body removal), then the
        //      pop tweens and the particle bursts.
        foreach (var (handle, pos, collected) in _coins)
        {
            if (collected)
                continue;
            r.DrawSprite(_coin, new Sprite2D
            {
                Position = pos,
                Size = new float2(12, 12),
                Color = new float4(1, 1, 1, 1),
                Origin = new float2(0.5f, 0.5f),
                Layer = 2,
            });
        }

        foreach (var pop in _pops)
        {
            r.DrawSprite(_coin, new Sprite2D
            {
                Position = pop.Pos,
                Size = new float2(12 * pop.Scale, 12 * pop.Scale),
                Color = new float4(1, 1, 1, 1),
                Origin = new float2(0.5f, 0.5f),
                Layer = 2,
                Flash = pop.Flash,
            });
        }

        _particles.Draw(r, _spark, 2);

        // ---- Layer 3: the flipbook player (frame + flip from the Animator).
        var p = BodyPos(_player);
        var frame = _animator.CurrentClip is null ? _walkSheet.Frame(0) : _animator.CurrentFrame;
        var playerSprite = new Sprite2D
        {
            Position = p,
            Size = new float2(16, 16),
            UvMin = frame.UvMin,
            UvMax = frame.UvMax,
            FlipX = _facingLeft,
            Color = new float4(1, 1, 1, 1),
            Origin = new float2(0.5f, 0.5f),
            Layer = 3,
            Flash = _playerFlash,
        };
        if (_paletteIndex > 0)
            r.DrawSprite(_paletteMaterial!, _walkTex, _palettes[_paletteIndex - 1], playerSprite);
        else
            r.DrawSprite(_walkTex, playerSprite);

        // ---- Layer 4: pixel HUD text, screen-anchored through the DRAW camera so the
        //      shake offset cancels out and the HUD stays put on screen.
        var hudLeft = _drawCamera.Position.X - visible.X / 2 + 8;
        var hudTop = _drawCamera.Position.Y + visible.Y / 2 - 8;
        Text(r, $"coins {Score}/{_coins.Count}   tiles {_paintedTiles}   bodies {TileBodyCount}",
            new float2(hudLeft, hudTop), 260, new float4(1, 1, 0.75f, 1), 4);
        Text(r, "WASD/arrows + gamepad | 1: VN  2: sandbox", new float2(hudLeft, hudTop - 18), 260,
            new float4(0.92f, 0.92f, 0.86f, 0.95f), 4);

        r.End2D();
    }

    /// <summary>Captures what the player did — the sandbox's save-game component.</summary>
    public SandboxSaveState CaptureState()
    {
        var coins = new float2[_coins.Count];
        var collected = new bool[_coins.Count];
        for (var i = 0; i < _coins.Count; i++)
        {
            coins[i] = _coins[i].Pos;
            collected[i] = _coins[i].Collected;
        }

        return new SandboxSaveState
        {
            PlayerPos = BodyPos(_player),
            PlayerVel = _physics.GetLinearVelocity(_player),
            CameraPos = _camera.Position,
            Score = Score,
            CoinPos = coins,
            CoinCollected = collected,
        };
    }

    /// <summary>Rebuilds the world at the saved state (spawns preserved via coin positions).</summary>
    public void RestoreState(in SandboxSaveState state)
    {
        Score = 0;
        _coins.Clear();
        ResetJuice();
        if (_physics is not null)
            _physics.Dispose();
        _physics = new PhysicsWorld2D(new float2(0, 0));
        _sensorsHooked = false;
        _playerStart = state.PlayerPos;
        BuildWorld(defaultCoins: false);
        for (var i = 0; i < state.CoinPos.Length; i++)
        {
            AddCoin(state.CoinPos[i]);
            if (i < state.CoinCollected.Length && state.CoinCollected[i])
                _coins[^1] = (_coins[^1].Handle, _coins[^1].Pos, true);
        }

        _physics.SetLinearVelocity(_player, state.PlayerVel);
        _camera.Position = state.CameraPos;
        _follow.Target = BodyPos(_player);
        Score = state.Score;
        Log.Info($"sandbox restored: score {Score}, coins {_coins.Count}, player {state.PlayerPos}");
    }

    float2 BodyPos(Body2DHandle handle) =>
        _physics.TryGetBody(handle, out var body) ? body.Position : new float2(0, 0);

    /// <summary>Draws small pixel text through the SDF pipeline.</summary>
    void Text(Renderer r, string text, float2 topLeft, float maxWidth, float4 color, int layer)
    {
        _hudFont.DrawText(text, topLeft, maxWidth, color, layer);
    }
}
