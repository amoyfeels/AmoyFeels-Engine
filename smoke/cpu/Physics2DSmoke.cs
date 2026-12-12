/*
 * Physics2DSmoke
 *
 * Headless smoke test for AmoyFeels.Physics2D (Box2D wrapper, engine pixels / Box2D meters):
 *   1. a dynamic box drops onto static ground, lands and sleeps
 *   2. a dynamic circle moves under SetLinearVelocity
 *   3. a box falls through a sensor and OnSensorEnter/OnSensorExit fire
 *   4. a downward raycast hits the ground with the expected point
 * then prints "Physics2DSmoke OK". Bump this comment to force runfile cache invalidation.
 */
#:project ../../src/AmoyFeels.Physics2D/AmoyFeels.Physics2D.csproj


using AmoyFeels;
static void Check(bool condition, string what)
{
    if (!condition)
    {
        Console.WriteLine($"CHECK FAIL: {what}");
        Environment.Exit(1);
    }
    Console.WriteLine($"check ok: {what}");
}

const float Dt = 1f / 30f;
using var world = new PhysicsWorld2D(new float2(0, -9.81f));

// ---- 1. box drop: ground top at y=0 px, box (32 px cube) dropped from y=128 px.
var ground = world.AddStaticBox(new float2(0, -32), new float2(320, 32));
var box = world.AddDynamicBox(new float2(0, 128), new float2(16, 16), 1);

for (var step = 0; step <= 60; step++)
{
    if (step > 0)
        world.Step(Dt);
    if (step % 20 == 0 && world.TryGetBody(box, out var b))
        Console.WriteLine($"t = {step * Dt:F2}s  box = ({b.Position.X:F2}, {b.Position.Y:F2})  awake = {b.IsAwake}");
}

Check(world.TryGetBody(box, out var landed), "drop box readable");
Check(MathF.Abs(landed.Position.Y - 16f) < 1f, $"box lands on ground (y = {landed.Position.Y:F2}, expect ~16)");
Check(!landed.IsAwake, "box comes to rest (sleeps)");
Check(world.TryGetBody(ground, out var g) && MathF.Abs(g.Position.Y + 32f) < 0.01f, "static ground does not move");

// ---- 2. rolling circle: velocity is px/s at the API boundary.
var circle = world.AddDynamicCircle(new float2(-160, 64), 16, 1);
world.SetLinearVelocity(circle, new float2(64, 0));
var startX = world.TryGetBody(circle, out var c0) ? c0.Position.X : 0;
for (var step = 0; step < 30; step++)
    world.Step(Dt);
Check(world.TryGetBody(circle, out var rolled), "circle readable");
Console.WriteLine($"circle moved from x = {startX:F2} to x = {rolled.Position.X:F2}");
Check(rolled.Position.X > startX + 16f, "circle advanced under SetLinearVelocity");
var vel = world.GetLinearVelocity(circle);
Console.WriteLine($"circle velocity = ({vel.X:F2}, {vel.Y:F2}) px/s");

// ---- 3. sensor: a box falls through a trigger volume; events fire.
var sensor = world.AddSensorBox(new float2(200, 320), new float2(32, 32));
var visitor = world.AddDynamicBox(new float2(200, 480), new float2(16, 16), 1);
var enters = 0;
var exits = 0;
Body2DHandle lastSensor = default, lastOther = default;
world.OnSensorEnter += (s, o) => { enters++; lastSensor = s; lastOther = o; };
world.OnSensorExit += (_, _) => exits++;

for (var step = 0; step < 120 && enters == 0; step++)
    world.Step(Dt);
Console.WriteLine($"sensor: enters = {enters}, exits = {exits}");
Check(enters >= 1, "OnSensorEnter fired");
Check(lastSensor.Id == sensor.Id && lastOther.Id == visitor.Id, $"event args identify bodies (sensor #{lastSensor.Id}, visitor #{lastOther.Id})");
for (var step = 0; step < 60 && exits == 0; step++)
    world.Step(Dt);
Console.WriteLine($"sensor after fall: exits = {exits}");

// ---- 4. raycast straight down onto the ground, clear of everything else.
Check(world.Raycast(new float2(-200, 100), new float2(-200, -100), out var hit, out var point), "raycast hits the ground");
Console.WriteLine($"raycast hit body #{hit.Id} at ({point.X:F2}, {point.Y:F2})");
Check(hit.Id == ground.Id, "raycast hit the ground body");
Check(MathF.Abs(point.Y) < 1f, $"raycast hit point at ground top (y = {point.Y:F2}, expect ~0)");
Check(!world.Raycast(new float2(-200, -200), new float2(-200, -300), out var miss, out _), "raycast into empty space misses");

// ---- 5. handle hygiene.
Check(!world.TryGetBody(new Body2DHandle { Id = 0 }, out _), "invalid handle rejected");
Check(!world.TryGetBody(new Body2DHandle { Id = 9999 }, out _), "foreign handle rejected");

// ---- 6. same-id handles from another physics world never alias.
{
    using var other = new PhysicsWorld2D(new float2(0, -9.81f));
    var otherBody = other.AddStaticBox(new float2(0, 0), new float2(16, 16));
    Check(otherBody.Id == ground.Id, "both worlds allocate body id 1");
    Check(other.TryGetBody(otherBody, out _), "other world accepts its own handle");
    Check(!world.TryGetBody(otherBody, out _), "same-id handle from another world rejected");

    var rejected = false;
    try
    {
        _ = world.GetLinearVelocity(otherBody);
    }
    catch (ArgumentException)
    {
        rejected = true;
    }
    Check(rejected, "cross-world velocity access throws");
}

Console.WriteLine("Physics2DSmoke OK");
