// SceneSandbox — the pixel-art proof scene (Nearest filtering, PixelPerfect camera).
//
// Proves: crisp integer-scaled pixel art, batched tile ground, Box2D bodies + sensors
// (coin pickups fire OnSensorEnter), gamepad/keyboard movement through ActionMap/InputHub,
// camera follow with pixel snapping, and small NEAREST-filtered "pixel text" for the HUD.

using AmoyFeels.Input;
using AmoyFeels.Physics2D;
using AmoyFeels.Render;
using AmoyFeels.Text;
using AmoyFeels.Time;
using Brutal.Numerics;

namespace AmoyFeels.DemoGame;

sealed class SceneSandbox : IDemoScene
{
    const float TileSize = 16f;
    const int MapTilesX = 24;
    const int MapTilesY = 16;
    const float MoveSpeed = 96f; // pixels per second

    readonly Renderer _renderer;
    readonly InputHub _hub;
    readonly ActionMap _map;
    readonly AmoyFeels.Audio.AudioPlayer? _audio;
    readonly AmoyFeels.Audio.SoundHandle _blip;
    readonly GameClock _gameplay;
    readonly FixedStepAccumulator _fixed = new(1f / 60f, 8);

    readonly OrthoCamera2D _camera = new()
    {
        Position = new float2(0, 0),
        Zoom = 2,
        PixelPerfect = true, // crisp pixel art: integer zoom + snapped sprite positions
        ViewSize = new float2(480, 270),
    };

    readonly FontAtlas _hudFont;
    readonly Texture2D _hudText;
    readonly Texture2D _tile;
    readonly Texture2D _coin;
    readonly Texture2D _blob;
    readonly Texture2D _white;

    PhysicsWorld2D _physics = null!;
    readonly List<(Body2DHandle Handle, float2 Pos, bool Collected)> _coins = [];
    readonly List<(float2 Pos, float2 Half)> _rocks = [];
    Body2DHandle _player;
    float2 _playerStart;
    bool _sensorsHooked;

    public SceneSandbox(Renderer renderer, InputHub hub, ActionMap map, AmoyFeels.Audio.AudioPlayer? audio, string fontPath, GameClock gameplay)
    {
        _renderer = renderer;
        _hub = hub;
        _map = map;
        _audio = audio;
        _gameplay = gameplay;
        _blip = audio is null ? default : audio.LoadTone(1320, 0.07f, 0.35f);

        // Small pixel text: Nearest filtering keeps the glyphs crunchy at 2x zoom.
        _hudFont = new FontAtlas(fontPath, 12);
        _hudText = renderer.CreateTexture2D(_hudFont.Width, _hudFont.Height, _hudFont.Rgba);
        renderer.SetFilter(_hudText, TextureFilter.Nearest);

        _tile = renderer.CreateTexture2D(16, 16, Art.Tile(16, 92, 148, 84));
        renderer.SetFilter(_tile, TextureFilter.Nearest);
        _coin = renderer.CreateTexture2D(8, 8, Art.Coin());
        renderer.SetFilter(_coin, TextureFilter.Nearest);
        _blob = renderer.CreateTexture2D(12, 12, Art.Blob(12, 74, 120, 210));
        renderer.SetFilter(_blob, TextureFilter.Nearest);
        _white = renderer.CreateTexture2D(4, 4, Art.White());
        renderer.SetFilter(_white, TextureFilter.Nearest);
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

    /// <summary>Short status line for the HUD.</summary>
    public string Status => $"coins {Score}/{_coins.Count}";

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
        _rocks.Clear();
        if (_physics is not null)
            _physics.Dispose();
        _physics = new PhysicsWorld2D(new float2(0, 0)); // top-down: no gravity
        _sensorsHooked = false;
        _playerStart = new float2(0, -20);
        BuildWorld();
    }

    void BuildWorld(bool defaultCoins = true)
    {
        HookSensors();

        // Border walls (static) around the map.
        var mapW = MapTilesX * TileSize;
        var mapH = MapTilesY * TileSize;
        _physics.AddStaticBox(new float2(0, mapH / 2), new float2(mapW / 2 + 8, 8));
        _physics.AddStaticBox(new float2(0, -mapH / 2), new float2(mapW / 2 + 8, 8));
        _physics.AddStaticBox(new float2(-mapW / 2, 0), new float2(8, mapH / 2 + 8));
        _physics.AddStaticBox(new float2(mapW / 2, 0), new float2(8, mapH / 2 + 8));

        // Rocks (static obstacles), drawn as darker blobs.
        foreach (var (pos, half) in new (float2, float2)[]
                 {
                     (new float2(-70, 30), new float2(14, 10)), (new float2(60, -20), new float2(12, 12)),
                     (new float2(20, 60), new float2(10, 14)), (new float2(-40, -55), new float2(16, 9)),
                 })
        {
            _rocks.Add((pos, half));
            _physics.AddStaticBox(pos, half);
        }

        // Player: dynamic circle, velocity-driven (top-down movement).
        _player = _physics.AddDynamicCircle(_playerStart, 7, 1);

        // Coins as sensors — one sits exactly 40px straight above the player so the
        // self-test can drive into it deterministically. A restored save replaces these
        // with its own coin list (positions included, so `spawn` coins survive).
        if (!defaultCoins)
            return;
        AddCoin(_playerStart + new float2(0, 40));
        AddCoin(new float2(-90, 70));
        AddCoin(new float2(95, 55));
        AddCoin(new float2(-110, -60));
        AddCoin(new float2(110, -70));
        AddCoin(new float2(0, 85));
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
                _audio?.Play(_blip);
                Log.Info($"coin collected: score {Score}/{_coins.Count}");
            }
        };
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

        var len = MathF.Sqrt(move.X * move.X + move.Y * move.Y);
        if (len > 1f)
            move /= len;

        _physics.SetLinearVelocity(_player, move * MoveSpeed);
        // Fixed-rate physics on the gameplay clock: TimeScale (slow-mo/hit-stop) and the
        // pause freeze reach the simulation automatically (AmoyFeels.Time).
        _fixed.Advance(_gameplay, _physics.Step);

        // Camera follow (smooth lerp; the PixelPerfect camera snaps rendering to whole px).
        var target = BodyPos(_player);
        var t = 1f - MathF.Exp(-6f * dt);
        _camera.Position += (target - _camera.Position) * t;
    }

    public void Draw(Renderer r, bool acceptInput)
    {
        r.Begin2D(_camera);

        // ---- Layer 0: tile ground (batched; alternating tints = cheap checker variation).
        for (var ty = 0; ty < MapTilesY; ty++)
        {
            for (var tx = 0; tx < MapTilesX; tx++)
            {
                var world = TileToWorld(tx, ty);
                var pathRow = ty == MapTilesY / 2;
                var tint = pathRow
                    ? new float4(1.35f, 1.12f, 0.82f, 1)
                    : ((tx + ty) % 2 == 0 ? new float4(1f, 1f, 1f, 1) : new float4(0.86f, 0.94f, 0.84f, 1));
                r.DrawSprite(_tile, new Sprite2D
                {
                    Position = world,
                    Size = new float2(TileSize, TileSize),
                    Color = tint,
                    Origin = new float2(0.5f, 0.5f),
                    Layer = 0,
                });
            }
        }

        // ---- Layer 1: rocks.
        foreach (var (pos, half) in _rocks)
        {
            r.DrawSprite(_blob, new Sprite2D
            {
                Position = pos,
                Size = new float2(half.X * 2, half.Y * 2),
                Color = new float4(0.55f, 0.55f, 0.60f, 1),
                Origin = new float2(0.5f, 0.5f),
                Layer = 1,
            });
        }

        // ---- Layer 2: coins (collected ones stop drawing; their sensor stays — documented
        //      PhysicsWorld2D v1 limitation: no per-body removal).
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

        // ---- Layer 3: player.
        var p = BodyPos(_player);
        r.DrawSprite(_blob, new Sprite2D
        {
            Position = p,
            Size = new float2(15, 15),
            Color = new float4(1, 1, 1, 1),
            Origin = new float2(0.5f, 0.5f),
            Layer = 3,
        });

        // ---- Layer 4: pixel HUD text, screen-anchored through the camera.
        var visible = new float2(_camera.ViewSize.X / _camera.Zoom, _camera.ViewSize.Y / _camera.Zoom);
        var hudLeft = _camera.Position.X - visible.X / 2 + 8;
        var hudTop = _camera.Position.Y + visible.Y / 2 - 8;
        Text(r, $"coins {Score}/{_coins.Count}", new float2(hudLeft, hudTop), 220, new float4(1, 1, 0.75f, 1), 4);
        Text(r, "WASD/arrows + gamepad | 1: VN  2: sandbox", new float2(hudLeft, hudTop - 18), 260, new float4(0.92f, 0.92f, 0.86f, 0.95f), 4);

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
        _rocks.Clear();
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
        Score = state.Score;
        Log.Info($"sandbox restored: score {Score}, coins {_coins.Count}, player {state.PlayerPos}");
    }

    float2 TileToWorld(int tx, int ty) => new(
        (tx - MapTilesX / 2 + 0.5f) * TileSize,
        (ty - MapTilesY / 2 + 0.5f) * TileSize);

    float2 BodyPos(Body2DHandle handle) =>
        _physics.TryGetBody(handle, out var body) ? body.Position : new float2(0, 0);

    /// <summary>Draws small pixel text; TextLayout is +Y-DOWN, the world is Y-UP (flipped).</summary>
    void Text(Renderer r, string text, float2 topLeft, float maxWidth, float4 color, int layer)
    {
        var layout = TextLayout.Layout(_hudFont, text, new float2(0, 0), maxWidth, color);
        foreach (var q in layout.Quads)
        {
            r.DrawSprite(_hudText, new Sprite2D
            {
                Position = new float2(topLeft.X + q.Position.X, topLeft.Y - q.Position.Y),
                Size = q.Size,
                Color = q.Color,
                UvMin = q.UvMin,
                UvMax = q.UvMax,
                Layer = layer,
            });
        }
    }
}
