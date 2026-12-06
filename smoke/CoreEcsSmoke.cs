/*
 * CoreEcsSmoke
 *
 * Headless smoke test for AmoyFeels.Core + AmoyFeels.Ecs: builds a world of 100 entities
 * with Transform plus a smoke-local Velocity component, runs MovementSystem and
 * SpinSystem through SystemScheduler for 60 fixed steps, prints a few resulting
 * transforms, exercises the rest of the World API, then prints "CoreEcsSmoke OK".
 */
#:project ../src/AmoyFeels.Core/AmoyFeels.Core.csproj
#:project ../src/AmoyFeels.Ecs/AmoyFeels.Ecs.csproj

using AmoyFeels;
using AmoyFeels.Ecs;
using AmoyFeels.Numerics;

var world = new World();
var scheduler = new SystemScheduler();
scheduler.Add(new MovementSystem());
scheduler.Add(new SpinSystem());

const int EntityCount = 100;
var entities = new Entity[EntityCount];
for (var i = 0; i < EntityCount; i++)
{
    var entity = world.Create();
    world.Add(entity, new Transform
    {
        Position = new float3(i, 0, 0),
        Rotation = new float4(0, 0, 0, 1),
        Scale = new float3(1, 1, 1),
    });
    world.Add(entity, new Velocity { Value = new float3(1, 0.5f, 0) });
    entities[i] = entity;
}

var time = new TimeInfo { Delta = 1f / 60f, Total = 0, Frame = 0 };
const int Steps = 60;
for (var step = 0; step < Steps; step++)
{
    time.Frame = step + 1;
    time.Total += time.Delta;
    scheduler.Update(world, time);
}

foreach (var i in new[] { 0, 50, 99 })
{
    ref var t = ref world.Get<Transform>(entities[i]);
    Console.WriteLine(
        $"entity {entities[i].Id}: pos=({t.Position.X:F2}, {t.Position.Y:F2}, {t.Position.Z:F2})  rot=({t.Rotation.X:F2}, {t.Rotation.Y:F2}, {t.Rotation.Z:F2}, {t.Rotation.W:F2})");
}

var localToWorld = world.Get<Transform>(entities[0]).LocalToWorld();
Console.WriteLine(
    $"entity {entities[0].Id} LocalToWorld translation: ({localToWorld.Translation.X:F2}, {localToWorld.Translation.Y:F2}, {localToWorld.Translation.Z:F2})");

// --- World API beyond the two systems ---
var probe = world.Create();
if (!world.IsAlive(probe))
    throw new InvalidOperationException("fresh entity should be alive");
world.Add(probe, new Velocity { Value = new float3(9, 9, 9) });
if (!world.Has<Velocity>(probe))
    throw new InvalidOperationException("Has<Velocity> should be true after Add");
world.Set(probe, new Velocity { Value = new float3(3, 3, 3) });
if (world.Get<Velocity>(probe).Value.X != 3)
    throw new InvalidOperationException("Set should overwrite the component");
world.Remove<Velocity>(probe);
if (world.TryGet<Velocity>(probe, out _))
    throw new InvalidOperationException("TryGet should fail after Remove");
world.Destroy(probe);
if (world.IsAlive(probe))
    throw new InvalidOperationException("destroyed entity should not be alive");

Span<Entity> queryResults = stackalloc Entity[256];
world.Query<Transform>(queryResults, out var transformCount);
if (transformCount != EntityCount)
    throw new InvalidOperationException($"expected {EntityCount} entities with Transform, got {transformCount}");

// MovementSystem integrates Position += Velocity * Delta; entity 0 started at x=0 with vx=1.
var expectedX = time.Total;
var actualX = world.Get<Transform>(entities[0]).Position.X;
if (MathF.Abs(actualX - expectedX) > 1e-3f)
    throw new InvalidOperationException($"movement mismatch: expected x={expectedX}, got {actualX}");

Console.WriteLine("CoreEcsSmoke OK");

sealed class MovementSystem : ISystem
{
    public void Update(World world, in TimeInfo time)
    {
        Span<Entity> buffer = stackalloc Entity[256];
        world.Query<Velocity>(buffer, out var count);
        for (var i = 0; i < count; i++)
        {
            ref var transform = ref world.Get<Transform>(buffer[i]);
            var velocity = world.Get<Velocity>(buffer[i]);
            transform.Position += velocity.Value * time.Delta;
        }
    }
}

sealed class SpinSystem : ISystem
{
    public void Update(World world, in TimeInfo time)
    {
        var yaw = QuaternionFromAxisAngle(0, 1, 0, time.Delta * 2f);
        Span<Entity> buffer = stackalloc Entity[256];
        world.Query<Transform>(buffer, out var count);
        for (var i = 0; i < count; i++)
        {
            ref var transform = ref world.Get<Transform>(buffer[i]);
            transform.Rotation = Multiply(transform.Rotation, yaw);
        }
    }

    // Quaternion helpers keep the smoke self-contained; components are (x, y, z, w).
    private static float4 QuaternionFromAxisAngle(float x, float y, float z, float radians)
    {
        var half = radians * 0.5f;
        var s = MathF.Sin(half);
        return new float4(x * s, y * s, z * s, MathF.Cos(half));
    }

    private static float4 Multiply(float4 a, float4 b)
    {
        return new float4(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);
    }
}

/// <summary>Smoke-local component: proves user-defined generic components work.</summary>
struct Velocity
{
    public float3 Value;
}
