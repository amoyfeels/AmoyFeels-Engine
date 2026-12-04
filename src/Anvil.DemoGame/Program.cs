// Anvil DemoGame — the integration layer: ECS + Jolt physics + Vulkan renderer + camera.
// Twelve boxes fall onto a ground plane, a beacon cube spins overhead, Esc quits.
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
using Brutal.Numerics;

using var game = new Game();
game.Run();

sealed class Game : IDisposable
{
    const float FixedStep = 1f / 60f;
    const int BoxCount = 12;
    static readonly float4 QuatIdentity = new(0, 0, 0, 1);

    readonly World _world = new();
    readonly SystemScheduler _systems = new();
    readonly PhysicsWorld _physics = new();
    readonly List<(Entity Entity, BodyHandle Handle)> _bodies = [];
    AppWindow? _window;
    Renderer? _renderer;

    public void Run()
    {
        _window = new AppWindow("Anvil DemoGame", new int2(1280, 720));
        _renderer = new Renderer(_window.Native);
        _window.OnKey += (key, _, _, _, _) => { if (key == GlfwKey.Escape) _window.Native.ShouldClose = true; };

        // Ground: 24x1x24 slab, static body.
        var ground = _world.Create();
        _world.Add(ground, new Transform { Position = new float3(0, -0.5f, 0), Rotation = QuatIdentity, Scale = new float3(24, 1, 24) });
        _world.Add(ground, new Renderable { Mesh = Primitives.Cube(), Color = new float4(0.22f, 0.25f, 0.30f, 1) });
        _bodies.Add((ground, _physics.AddStaticBox(new float3(0, -0.5f, 0), new float3(12, 0.5f, 12))));

        // Boxes dropped from staggered heights.
        var rng = new Random(42);
        for (var i = 0; i < BoxCount; i++)
        {
            var pos = new float3((float)(rng.NextDouble() * 6 - 3), 2f + i * 1.1f, (float)(rng.NextDouble() * 6 - 3));
            var e = _world.Create();
            _world.Add(e, new Transform { Position = pos, Rotation = QuatIdentity, Scale = new float3(1, 1, 1) });
            _world.Add(e, new Renderable
            {
                Mesh = Primitives.Cube(),
                Color = new float4((float)rng.NextDouble() * 0.7f + 0.3f, (float)rng.NextDouble() * 0.7f + 0.3f, (float)rng.NextDouble() * 0.7f + 0.3f, 1),
            });
            _bodies.Add((e, _physics.AddDynamicBox(pos, new float3(0.5f, 0.5f, 0.5f), 1f)));
        }

        // Beacon: a spinning cube driven by a system (no physics), proving ECS updates.
        var beacon = _world.Create();
        _world.Add(beacon, new Transform { Position = new float3(0, 6, 0), Rotation = QuatIdentity, Scale = new float3(1.4f, 1.4f, 1.4f) });
        _world.Add(beacon, new Renderable { Mesh = Primitives.Cube(), Color = new float4(1f, 0.8f, 0.2f, 1) });
        _world.Add(beacon, new Spin { Speed = 1.2f });
        _systems.Add(new SpinSystem());

        var camera = new Camera { Position = new float3(11, 8, 11), Target = new float3(0, 1.5f, 0) };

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
                _renderer.Draw(renderable.Mesh, transform.LocalToWorld(), renderable.Color);
            }
            _renderer.EndFrame();

            if (time.Frame % 300 == 0)
                Log.Info($"frame {time.Frame}, dt {time.Delta * 1000f:F1} ms, entities {count}");
        }
    }

    public void Dispose()
    {
        _renderer?.Dispose();
        _window?.Dispose();
        _physics.Dispose();
    }
}

struct Renderable
{
    public Mesh Mesh;
    public float4 Color;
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
