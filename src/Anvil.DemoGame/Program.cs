// Anvil DemoGame — the integration layer: ECS + Jolt physics + Vulkan renderer + camera,
// with a Dear ImGui debug overlay (HUD) and an in-game console.
// Twelve boxes fall onto a ground plane, a beacon cube spins overhead.
//
// Controls: ` (backquote) toggles the console, F1 toggles the HUD, Esc quits.
// Console commands: spawn <n>, gravity <y>, vsync <on|off>, reset, stats, quit.
//
// Apple silicon: run through the Vulkan launcher (GLFW can't dlopen Homebrew's loader):
//   ../../with-vulkan.sh dotnet run
// NativeAOT check:
//   dotnet publish -c Release -r osx-arm64 -p:PublishAot=true

using System.Diagnostics;
using Anvil;
using Anvil.Ecs;
using Anvil.Physics;
using Anvil.Render;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Abstractions;
using Brutal.Numerics;

using var game = new Game();
game.Run();

sealed class Game : IDisposable
{
    const float FixedStep = 1f / 60f;
    const int InitialBoxCount = 12;
    static readonly float4 QuatIdentity = new(0, 0, 0, 1);

    World _world = new();
    SystemScheduler _systems = new();
    PhysicsWorld _physics = new();
    readonly List<(Entity Entity, BodyHandle Handle)> _bodies = [];
    readonly Random _rng = new(42);
    AppWindow? _window;
    Renderer? _renderer;
    DebugOverlay? _overlay;
    ConsoleWindow? _console;
    Anvil.Audio.AudioPlayer? _audio;
    Anvil.Audio.SoundHandle _blip;
    Texture2D? _groundTexture;
    bool _hudVisible = true;
    float _smoothedFps = 60f;

    public void Run()
    {
        _window = new AppWindow("Anvil DemoGame", new int2(1280, 720), resizable: true);
        _renderer = new Renderer(_window.Native);

        // Audio is optional: a machine without an output device still runs the game.
        try
        {
            _audio = new Anvil.Audio.AudioPlayer();
            _blip = _audio.LoadTone(660, 0.08f, 0.4f);
        }
        catch (Exception e)
        {
            Log.Warn($"audio disabled: {e.Message}");
        }

        // The overlay owns the ImGui context + Vulkan backend; the console below draws
        // through it. Attach it to the renderer so EndFrame records it in the frame.
        _overlay = new DebugOverlay(_renderer, _window.Native);
        _renderer.Overlay = _overlay;

        // Procedural checkerboard for the ground slab (no Anvil.Assets dependency here).
        _groundTexture = _renderer.CreateTexture2D(256, 256, Primitives.MakeCheckerboard(256, 32));

        // In-game console (Brutal.ImGui.Abstractions): typed [TerminalAction] commands.
        _console = new ConsoleWindow();
        _console.DisableMessageFading();
        _console.Terminal.RegisterCommand(SpawnCommand);
        _console.Terminal.RegisterCommand(GravityCommand);
        _console.Terminal.RegisterCommand(ResetCommand);
        _console.Terminal.RegisterCommand(StatsCommand);
        _console.Terminal.RegisterCommand(QuitCommand);
        _console.Terminal.RegisterCommand(VsyncCommand);
        _console.Terminal.OnOutput += (message, _) =>
        {
            _console.Print($"terminal: {message}");
            Console.WriteLine($"terminal: {message}"); // parse errors also reach stdout, so they are observable
        };
        _console.Print("Anvil console ready — try: spawn 5, stats, reset, help via commands"u8);

        // Self-test hook (ANVIL_SELFTEST=1): run real command lines through the terminal
        // parser so automated verification can observe them on stdout. No effect otherwise.
        if (Environment.GetEnvironmentVariable("ANVIL_SELFTEST") == "1")
        {
            foreach (var cmd in new[] { "stats", "spawn 2", "gravity -3.7", "vsync off", "vsync on", "reset", "quit" })
            {
                Console.WriteLine($"selftest submit: {cmd}");
                _console.Submit(cmd);
            }
        }

        // AppWindow.OnKey: (key, scancode, action, mods, windowIndex) with raw GLFW ints
        // (press=1, release=0, repeat=2) per the Anvil.Core docs.
        _window.OnKey += (key, _, action, _, _) =>
        {
            if (action != 1)
                return;

            switch (key)
            {
                case GlfwKey.Escape:
                    // While typing in the console, Esc closes the console instead of the game.
                    if (_console is { IsOpen: true } && _overlay?.WantCaptureKeyboard == true)
                        _console.Hide();
                    else
                        _window.Native.ShouldClose = true;
                    break;
                case GlfwKey.GraveAccent:
                    if (_console is { } console)
                    {
                        if (console.IsOpen)
                            console.Hide();
                        else
                            console.Show();
                    }
                    break;
                case GlfwKey.F1:
                    _hudVisible = !_hudVisible;
                    break;
            }
        };

        BuildScene(InitialBoxCount);

        var camera = new Camera { Position = new float3(11, 8, 11), Target = new float3(0, 1.5f, 0) };
        _audio?.SetListener(camera.Position, camera.Target - camera.Position);

        var time = new TimeInfo();
        var accumulator = 0f;
        var clock = Stopwatch.StartNew();
        Span<Entity> buffer = stackalloc Entity[256];

        while (!_window.ShouldClose)
        {
            _window.PollEvents();

            time.Delta = MathF.Min((float)clock.Elapsed.TotalSeconds, 0.05f);
            clock.Restart();
            time.Total += time.Delta;
            time.Frame++;
            if (time.Delta > 0.0001f)
                _smoothedFps = _smoothedFps * 0.95f + (1f / time.Delta) * 0.05f;

            accumulator += time.Delta;
            while (accumulator >= FixedStep)
            {
                _physics.Step(FixedStep);
                accumulator -= FixedStep;
            }

            foreach (var (entity, handle) in _bodies)
            {
                if (!_physics.TryGetBody(handle, out var body))
                    continue;
                var scale = _world.Get<Transform>(entity).Scale;
                _world.Set(entity, new Transform { Position = body.Position, Rotation = body.Rotation, Scale = scale });
            }

            _systems.Update(_world, time);

            _renderer.BeginFrame(camera.View(), camera.Projection(_window.Size.X / (float)_window.Size.Y));

            _world.Query<Renderable>(buffer, out var count);
            for (var i = 0; i < count; i++)
            {
                var e = buffer[i];
                ref var renderable = ref _world.Get<Renderable>(e);
                var transform = _world.Get<Transform>(e);
                if (renderable.Texture is { } texture)
                    _renderer.DrawTextured(renderable.Mesh, transform.LocalToWorld(), texture);
                else
                    _renderer.Draw(renderable.Mesh, transform.LocalToWorld(), renderable.Color);
            }

            // Debug UI (inside the ImGui frame that Renderer.BeginFrame opened).
            if (_hudVisible && _overlay is { } overlay)
            {
                overlay.Begin("Anvil — HUD");
                overlay.Text($"FPS {_smoothedFps:F0}   frame {time.Delta * 1000f:F2} ms");
                overlay.Text($"entities {count}   physics bodies {_bodies.Count}");
                overlay.Text($"present {_renderer.PresentModeName}   window {_window.Size.X}x{_window.Size.Y}");
                overlay.Text("F1 HUD   ` console   Esc quit");
                overlay.End();
            }

            if (_console is { IsOpen: true } && _overlay is not null)
            {
                var viewport = ImGui.GetMainViewport();
                _console.Draw(viewport.Pos, viewport.Size, time.Delta);
            }

            _renderer.EndFrame();

            if (time.Frame % 300 == 0)
                Log.Info($"frame {time.Frame}, dt {time.Delta * 1000f:F1} ms, entities {count}");
        }
    }

    /// <summary>Builds the ground, boxes and beacon and registers the systems.</summary>
    void BuildScene(int boxCount)
    {
        var ground = _world.Create();
        _world.Add(ground, new Transform { Position = new float3(0, -0.5f, 0), Rotation = QuatIdentity, Scale = new float3(24, 1, 24) });
        _world.Add(ground, new Renderable { Mesh = Primitives.Cube(), Color = new float4(1, 1, 1, 1), Texture = _groundTexture });
        _bodies.Add((ground, _physics.AddStaticBox(new float3(0, -0.5f, 0), new float3(12, 0.5f, 12))));

        SpawnBoxes(boxCount);

        // Beacon: a spinning cube driven by a system (no physics), proving ECS updates.
        var beacon = _world.Create();
        _world.Add(beacon, new Transform { Position = new float3(0, 6, 0), Rotation = QuatIdentity, Scale = new float3(1.4f, 1.4f, 1.4f) });
        _world.Add(beacon, new Renderable { Mesh = Primitives.Cube(), Color = new float4(1f, 0.8f, 0.2f, 1) });
        _world.Add(beacon, new Spin { Speed = 1.2f });
        _systems.Add(new SpinSystem());
    }

    /// <summary>Drops n dynamic boxes from staggered heights.</summary>
    void SpawnBoxes(int n)
    {
        for (var i = 0; i < n; i++)
        {
            var pos = new float3((float)(_rng.NextDouble() * 6 - 3), 2f + i * 1.1f, (float)(_rng.NextDouble() * 6 - 3));
            var e = _world.Create();
            _world.Add(e, new Transform { Position = pos, Rotation = QuatIdentity, Scale = new float3(1, 1, 1) });
            _world.Add(e, new Renderable
            {
                Mesh = Primitives.Cube(),
                Color = new float4((float)_rng.NextDouble() * 0.7f + 0.3f, (float)_rng.NextDouble() * 0.7f + 0.3f, (float)_rng.NextDouble() * 0.7f + 0.3f, 1),
            });
            _bodies.Add((e, _physics.AddDynamicBox(pos, new float3(0.5f, 0.5f, 0.5f), 1f)));
        }
    }

    /// <summary>Rebuilds the whole scene from scratch (reset command).</summary>
    void ResetScene()
    {
        _bodies.Clear();
        _world = new World();
        _systems = new SystemScheduler();
        // Anvil.Physics documents one PhysicsWorld per process (Jolt type registration is
        // process-global): Dispose unregisters, the fresh ctor re-registers.
        _physics.Dispose();
        _physics = new PhysicsWorld();
        BuildScene(InitialBoxCount);
    }

    // ---- Console commands: plain methods with [TerminalAction]; the terminal parses
    // ---- typed arguments (see samples/Hello/HelloImGuiAbstractions.cs).

    [TerminalAction("spawn", "Drop n boxes: spawn <count>")]
    void SpawnCommand(int count = 1)
    {
        var n = Math.Clamp(count, 1, 200);
        SpawnBoxes(n);
        _audio?.Play(_blip);
        _console?.Print($"spawned {n} box(es)");
    }

    [TerminalAction("gravity", "Set gravity Y in m/s^2: gravity <y>")]
    void GravityCommand(string y = "-9.81")
    {
        // The terminal's own float parsing is culture-sensitive ("-3.7" parses as -37 on
        // comma-decimal locales), so the raw token is parsed here with the invariant culture.
        if (!float.TryParse(y, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var gy))
        {
            _console?.Print($"gravity: cannot parse '{y}' (use e.g. gravity -3.7)");
            return;
        }

        _physics.SetGravity(new float3(0, gy, 0));
        _console?.Print($"gravity set to (0, {gy:F2}, 0)");
        Log.Info($"gravity: y={gy:F2} (note: 'reset' restores the default -9.81)");
    }

    [TerminalAction("reset", "Clear and respawn the scene")]
    void ResetCommand()
    {
        ResetScene();
        _audio?.Play(_blip);
        _console?.Print($"scene reset — {InitialBoxCount} boxes");
    }

    [TerminalAction("stats", "Print fps, frame time, entities and bodies")]
    void StatsCommand()
    {
        Span<Entity> buffer = stackalloc Entity[256];
        _world.Query<Renderable>(buffer, out var count);
        _console?.Print($"fps {_smoothedFps:F0} | entities {count} | physics bodies {_bodies.Count}");
    }

    [TerminalAction("vsync", "Toggle vsync: vsync <on|off>")]
    void VsyncCommand(string mode = "on")
    {
        // Token parsed as string: the terminal's typed parsing is culture-sensitive upstream.
        if (!mode.Equals("on", StringComparison.OrdinalIgnoreCase) && !mode.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            _console?.Print($"vsync: use 'vsync on' or 'vsync off' (got '{mode}')");
            return;
        }

        var enable = mode.Equals("on", StringComparison.OrdinalIgnoreCase);
        if (_renderer!.SetVsync(enable))
            _console?.Print($"vsync {(enable ? "on" : "off")} → {_renderer.PresentModeName}");
        else
            _console?.Print($"vsync off not supported by this surface (staying on {_renderer.PresentModeName})");
        Log.Info($"vsync: present mode {_renderer.PresentModeName}");
    }

    [TerminalAction("quit", "Close the game")]
    void QuitCommand()
    {
        _console?.Print("quitting");
        _window!.Native.ShouldClose = true;
    }

    public void Dispose()
    {
        _console?.Dispose();   // draws through the overlay's context — dispose first
        _renderer?.Dispose();  // owns the overlay (context, backend, render pass)
        _window?.Dispose();
        _audio?.Dispose();
        _physics.Dispose();
    }
}
partial class GameCommands
{
}


struct Renderable
{
    public Mesh Mesh;
    public float4 Color;
    public Texture2D? Texture;
}

struct Spin
{
    public float Speed;
}

sealed class SpinSystem : ISystem
{
    public void Update(World world, in TimeInfo time)
    {
        Span<Entity> buffer = stackalloc Entity[64];
        world.Query<Spin>(buffer, out var count);
        for (var i = 0; i < count; i++)
        {
            var e = buffer[i];
            var speed = world.Get<Spin>(e).Speed;
            var t = world.Get<Transform>(e);
            var delta = QuatAxisAngle(new float3(0, 1, 0), speed * time.Delta);
            t.Rotation = QuatMul(delta, t.Rotation);
            world.Set(e, t);
        }
    }

    static float4 QuatAxisAngle(float3 axis, float radians)
    {
        var half = radians * 0.5f;
        var s = MathF.Sin(half);
        return new float4(axis.X * s, axis.Y * s, axis.Z * s, MathF.Cos(half));
    }

    static float4 QuatMul(float4 a, float4 b) => new(
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);
}

static class Primitives
{
    /// <summary>Procedural RGBA8 checkerboard with two colours.</summary>
    public static byte[] MakeCheckerboard(int size, int cell)
    {
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var light = ((x / cell) + (y / cell)) % 2 == 0;
                var i = (y * size + x) * 4;
                pixels[i] = light ? (byte)200 : (byte)60;
                pixels[i + 1] = light ? (byte)205 : (byte)70;
                pixels[i + 2] = light ? (byte)215 : (byte)95;
                pixels[i + 3] = 255;
            }
        }
        return pixels;
    }

    public static Mesh Cube()
    {
        var p = new float3[]
        {
            new(-0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, 0.5f, -0.5f), new(-0.5f, 0.5f, -0.5f),
            new(-0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f),
            new(-0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, -0.5f),
            new(0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, -0.5f),
            new(-0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, 0.5f), new(-0.5f, -0.5f, 0.5f),
            new(-0.5f, 0.5f, -0.5f), new(0.5f, 0.5f, -0.5f), new(0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f),
        };
        var n = new float3[]
        {
            new(0, 0, -1), new(0, 0, -1), new(0, 0, -1), new(0, 0, -1),
            new(0, 0, 1), new(0, 0, 1), new(0, 0, 1), new(0, 0, 1),
            new(-1, 0, 0), new(-1, 0, 0), new(-1, 0, 0), new(-1, 0, 0),
            new(1, 0, 0), new(1, 0, 0), new(1, 0, 0), new(1, 0, 0),
            new(0, -1, 0), new(0, -1, 0), new(0, -1, 0), new(0, -1, 0),
            new(0, 1, 0), new(0, 1, 0), new(0, 1, 0), new(0, 1, 0),
        };
        var colors = new float4[24];
        Array.Fill(colors, new float4(1, 1, 1, 1));
        var idx = new uint[]
        {
            0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 8, 10, 9, 8, 11, 10,
            12, 13, 14, 12, 14, 15, 16, 17, 18, 16, 18, 19, 20, 22, 21, 20, 23, 22,
        };
        return new Mesh { Positions = p, Normals = n, Colors = colors, Indices = idx };
    }
}
