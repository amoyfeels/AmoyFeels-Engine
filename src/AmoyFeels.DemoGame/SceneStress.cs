// SceneStress — renderer stress field + auto-ramp benchmark (the "stats for nerds" backing).
//
// A field of N animated sprites (~85% on texture A, ~15% on texture B so batch runs
// split visibly in the stats) drawn through the 2D batcher. The scene exists to put
// REAL pressure on the renderer: the interesting number is draw calls vs sprites,
// which is the batching proof the self-test asserts.
//
// Controls: [ / ] (gamepad dpad left/right) halve/double N (100..50000) · + / - (Minus/
// Equal) fine-step ±500 · WASD/arrows/gamepad left stick pan · Q / E (gamepad triggers)
// zoom 0.25..4. Console: `stress <n>` sets N instantly (0 = empty field), `stress auto`
// starts the benchmark (same as key F3).
//
// Auto-ramp benchmark: N grows ×1.5 every 0.75 s of REAL time and the ramp STOPS the
// moment a short (~0.5 s) rolling FPS window drops below 15. Each step prints
// "stress auto: N=… fps=… draws=…" and the stop prints a result block (max count held
// at ≥15 fps, the count that broke, draw calls / batches / drawn / culled / texture
// binds / frame ms at the breaking point, peak memory). Ramping halts at the stop;
// manual ± controls keep working afterwards.
//
// The scene runs with vsync OFF (Enter) and restores the previous present mode when
// the game switches away (OnLeave). All timing is on the REAL clock — the
// seconds-not-frames rule — so hit-stop/time-scale never distorts the benchmark.
//
// All scene drawing is exactly N sprites: status text goes through the ImGui HUD so
// the batcher numbers stay exact (the self-test asserts SpritesSubmitted == 2000).

using System.Globalization;
using AmoyFeels.Input;
using AmoyFeels.Render;
using AmoyFeels.Time;
using Brutal.GlfwApi;
using Brutal.Numerics;

namespace AmoyFeels.DemoGame;

sealed class SceneStress : IDemoScene
{
    /// <summary>
    /// Decorative sprites drawn outside the N-sprite field (the additive glow band).
    /// The stress selftest's submission count is field + this — assert the invariant,
    /// not a magic number.
    /// </summary>
    public const int GlowBandSprites = 7;
    public const int DefaultCount = 2000;
    const int MinCount = 100;
    const int MaxCount = 50_000;
    const float RampIntervalSeconds = 0.75f;
    const float ShortWindowSeconds = 0.5f;
    const float BreakFps = 15f;

    readonly Renderer _renderer;
    readonly InputHub _hub;
    readonly ActionMap _map;
    readonly GameClock _real;

    readonly OrthoCamera2D _camera = new()
    {
        Position = new float2(0, 0),
        Zoom = 1f,
        PixelPerfect = false,
        ViewSize = new float2(1280, 720),
    };

    readonly Texture2D _texA;
    readonly Texture2D _texB;

    int _count = DefaultCount;
    int _positionedFor = -1;
    float2[] _positions = new float2[DefaultCount];
    bool _wasVsync = true;

    // Input edge memory (scenes poll state; a press must act exactly once).
    bool _prevHalve, _prevDouble, _prevMinus, _prevEqual;

    // Auto-ramp state. All times are real-clock seconds.
    bool _autoActive;
    float _autoStepElapsed;
    float _autoHeldSeconds;
    int _autoLastGood;
    float _shortWindowStart;
    int _shortWindowFrames;
    float _shortFps;
    float _peakMemoryBytes;

    public SceneStress(Renderer renderer, InputHub hub, ActionMap map, GameClock real)
    {
        _renderer = renderer;
        _hub = hub;
        _map = map;
        _real = real;

        // Two procedural textures, two filters: the pixel blob (Nearest) and the coin
        // (Linear) — the dual-filter story again, and two batch runs per chunk.
        _texA = renderer.CreateTexture2D(16, 16, Art.Blob(16, 88, 140, 220));
        renderer.SetFilter(_texA, TextureFilter.Nearest);
        _texB = renderer.CreateTexture2D(16, 16, Art.Coin(16));
        renderer.SetFilter(_texB, TextureFilter.Linear);
    }

    public int Count => _count;

    public bool AutoActive => _autoActive;

    /// <summary>The last per-step line the auto ramp printed (echoed by the HUD).</summary>
    public string LastEventLine { get; private set; } = "";

    /// <summary>The result-block headline, kept for the HUD after the ramp stops.</summary>
    public string LastResultLine { get; private set; } = "";

    public string Status =>
        $"sprites {_count}  {(_autoActive ? $"AUTO ramping ({_shortFps:F0} fps)" : "manual  [ ] halve/double  F3 bench")}";

    /// <summary>Turns vsync OFF for honest stress numbers, remembering the previous mode.</summary>
    public void Enter()
    {
        _wasVsync = _renderer.VsyncEnabled;
        _renderer.SetVsync(false);
    }

    /// <summary>Called by the game when switching away: stops the ramp and restores vsync.</summary>
    public void OnLeave()
    {
        _autoActive = false;
        _renderer.SetVsync(_wasVsync);
    }

    /// <summary>
    /// Sets the sprite count instantly (console `stress &lt;n&gt;`). 0 clears the field.
    /// Any manual count change takes over from the auto benchmark (cancels ramping).
    /// </summary>
    public void SetCount(int n)
    {
        _autoActive = false;
        _count = Math.Clamp(n, 0, MaxCount);
    }

    /// <summary>Starts the auto-ramp benchmark (console `stress auto`, key F3).</summary>
    public void StartAutoBenchmark()
    {
        _count = 1000;
        _autoActive = true;
        _autoStepElapsed = 0f;
        _autoHeldSeconds = 0f;
        _autoLastGood = 0;
        _shortWindowStart = _real.TotalUnscaled;
        _shortWindowFrames = 0;
        _shortFps = 0f;
        _peakMemoryBytes = Environment.WorkingSet;
        _wasVsync = _renderer.VsyncEnabled;
        _renderer.SetVsync(false);
        LastEventLine = $"stress auto: ramping from {_count}, stop below {BreakFps:F0} fps";
        Console.WriteLine(LastEventLine);
    }

    public void Update(float dt)
    {
        var realDt = _real.Delta;
        var now = _real.TotalUnscaled;

        HandleInput(realDt);

        // Short rolling window (~0.5 s): the reactive FPS gauge the ramp decides on.
        _shortWindowFrames++;
        var windowElapsed = now - _shortWindowStart;
        if (windowElapsed >= ShortWindowSeconds)
        {
            _shortFps = _shortWindowFrames / windowElapsed;
            _shortWindowStart = now;
            _shortWindowFrames = 0;
        }

        if (!_autoActive)
            return;

        _autoStepElapsed += realDt;
        _autoHeldSeconds += realDt;
        _peakMemoryBytes = Math.Max(_peakMemoryBytes, Environment.WorkingSet);

        // Stop the MOMENT the window is below the floor — but only once the current
        // count has been held for a whole window, so the measurement belongs to it.
        if (_autoHeldSeconds >= ShortWindowSeconds && _shortFps > 0.1f && _shortFps < BreakFps)
        {
            StopAuto(broke: true);
            return;
        }

        if (_autoStepElapsed < RampIntervalSeconds)
            return;

        _autoStepElapsed = 0f;
        _autoHeldSeconds = 0f;

        // The count just held survived a full window at >= BreakFps.
        if (_shortFps >= BreakFps)
            _autoLastGood = _count;

        // Min/Max, not Math.Clamp: at the ceiling the "+500 floor" would exceed the max
        // and Clamp(min > max) THROWS (found the hard way — see the selftest ramp).
        var next = Math.Min(MaxCount, Math.Max(_count + 500, (int)(_count * 1.5f)));
        if (next == _count)
        {
            StopAuto(broke: false); // ceiling reached without ever breaking
            return;
        }

        _count = next;
        LastEventLine = string.Create(CultureInfo.InvariantCulture, $"stress auto: N={_count} fps={_shortFps:F1} draws={_renderer.Stats.DrawCalls}");
        Console.WriteLine(LastEventLine);
    }

    void StopAuto(bool broke)
    {
        _autoActive = false;
        var s = _renderer.Stats;
        var frameMs = _shortFps > 0.1f ? 1000f / _shortFps : 0f;
        var peak = Fmt.FormatBytes((long)_peakMemoryBytes);

        Console.WriteLine(broke
            ? string.Create(CultureInfo.InvariantCulture, $"stress auto: STOP — rolling fps {_shortFps:F1} < {BreakFps:F0} at {_count} sprites")
            : $"stress auto: STOP — ceiling {MaxCount} reached without dropping below {BreakFps:F0} fps");
        Console.WriteLine($"stress auto: max held >=15fps: {_autoLastGood} | broke at: {(broke ? _count.ToString() : "(none)")}");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"stress auto: draws {s.DrawCalls} batches {s.Batches} drawn {s.SpritesDrawn} culled {s.SpritesCulled} binds {s.TextureBinds} frame {frameMs:F2} ms"));
        Console.WriteLine($"stress auto: peak memory {peak}");

        LastResultLine = $"stress auto done: max {_autoLastGood} sprites held >=15 fps | peak {peak}";
        Console.WriteLine(LastResultLine);
    }

    void HandleInput(float realDt)
    {
        if (Edge(ref _prevHalve, _hub.KeyDown(GlfwKey.LeftBracket) | PadDown(GamepadButton.DpadLeft)))
            SetCountKey(_count <= 0 ? DefaultCount : Math.Max(MinCount, _count / 2));
        if (Edge(ref _prevDouble, _hub.KeyDown(GlfwKey.RightBracket) | PadDown(GamepadButton.DpadRight)))
            SetCountKey(_count <= 0 ? DefaultCount : Math.Min(MaxCount, _count * 2));
        if (Edge(ref _prevMinus, _hub.KeyDown(GlfwKey.Minus)))
            SetCountKey(_count - 500);
        if (Edge(ref _prevEqual, _hub.KeyDown(GlfwKey.Equal)))
            SetCountKey(_count + 500);

        // Camera pan: WASD/arrows (ActionMap) + gamepad left stick.
        var pad = _hub.GetGamepad(0);
        var panX = (_map.IsDown("right") ? 1f : 0f) - (_map.IsDown("left") ? 1f : 0f) + pad.LeftStick.X;
        var panY = (_map.IsDown("up") ? 1f : 0f) - (_map.IsDown("down") ? 1f : 0f) + pad.LeftStick.Y;
        const float panSpeed = 700f;
        _camera.Position += new float2(panX * panSpeed * realDt, panY * panSpeed * realDt);

        // Zoom: Q/E held (or the analog triggers), 0.25..4.
        var zoomRate = (_hub.KeyDown(GlfwKey.E) ? 1f : 0f) + pad.RightTrigger
                       - (_hub.KeyDown(GlfwKey.Q) ? 1f : 0f) - pad.LeftTrigger;
        if (zoomRate != 0f)
            _camera.Zoom = Math.Clamp(_camera.Zoom * MathF.Pow(2f, zoomRate * realDt), 0.25f, 4f);
    }

    void SetCountKey(int n) => _count = Math.Clamp(n, MinCount, MaxCount);

    bool PadDown(GamepadButton button) => _hub.GetGamepad(0).IsDown(button);

    static bool Edge(ref bool prev, bool now)
    {
        var pressed = now && !prev;
        prev = now;
        return pressed;
    }

    public void Draw(Renderer renderer, bool acceptInput)
    {
        // Spawn-in-view (the user's ask): whenever the count changes, the field is laid
        // out across the CURRENT camera view, so all N sprites are actually visible —
        // real raster pressure instead of off-screen waste. Panning/zooming afterwards
        // explores away and back; the next count change refills the view.
        if (_positionedFor != _count)
            RespawnInView();

        renderer.Begin2D(_camera);

        // ~15% (i % 20 < 3) use texture B on layer 1: layer sorting keeps runs coalesced
        // (2 runs per chunk) while batch splits still show in the stats. Everything
        // animates cheaply (wobble + tint).
        var t = (float)_real.TotalUnscaled;
        for (var i = 0; i < _count; i++)
        {
            var pos = _positions[i];
            var wobble = MathF.Sin(t * 1.7f + i * 0.37f) * 0.45f;
            var tint = 0.72f + 0.28f * (0.5f + 0.5f * MathF.Sin(i * 1.13f));

            var secondary = i % 20 < 3;
            renderer.DrawSprite(secondary ? _texB : _texA, new Sprite2D
            {
                Position = pos,
                Size = new float2(16, 16),
                Color = secondary
                    ? new float4(tint, tint * 0.72f, tint * 0.35f, 1f)
                    : new float4(tint * 0.35f, tint * 0.72f, tint, 1f),
                Rotation = wobble,
                Layer = secondary ? 1 : 0,
            });
        }

        // ---- M7 blend modes: an additive "fire glow" band along the bottom of the view.
        //      Additive over the field proves the per-blend pipeline split under load.
        var extentX = _camera.ViewSize.X / _camera.Zoom;
        var extentY = _camera.ViewSize.Y / _camera.Zoom;
        var bandLeft = _camera.Position.X - extentX * 0.5f;
        var bandY = _camera.Position.Y - extentY * 0.5f + 26f;
        for (var i = 0; i < GlowBandSprites; i++)
        {
            var pulse = 0.72f + 0.28f * MathF.Sin(t * 2.3f + i * 0.9f);
            renderer.DrawSprite(_texB, new Sprite2D
            {
                Position = new float2(bandLeft + (i + 0.5f) * extentX / GlowBandSprites, bandY),
                Size = new float2(96f * pulse, 56f * pulse),
                Color = new float4(1f, 0.55f * pulse, 0.18f * pulse, 0.85f),
                Origin = new float2(0.5f, 0.5f),
                Blend = BlendMode.Additive,
                Layer = 2,
            });
        }

        renderer.End2D();
    }

    /// <summary>Lays the field out as a grid covering the current camera view.</summary>
    void RespawnInView()
    {
        if (_positions.Length < _count)
            _positions = new float2[Math.Max(_count, _positions.Length * 2)];

        var extentX = _camera.ViewSize.X / _camera.Zoom;
        var extentY = _camera.ViewSize.Y / _camera.Zoom;
        var cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(_count * extentX / MathF.Max(extentY, 1f))));
        var rows = Math.Max(1, (_count + cols - 1) / cols);
        var cellW = extentX / cols;
        var cellH = extentY / rows;
        var originX = _camera.Position.X - extentX * 0.5f;
        var originY = _camera.Position.Y - extentY * 0.5f;

        for (var i = 0; i < _count; i++)
        {
            var col = i % cols;
            var row = i / cols;
            _positions[i] = new float2(originX + (col + 0.5f) * cellW, originY + (row + 0.5f) * cellH);
        }

        _positionedFor = _count;
    }
}
