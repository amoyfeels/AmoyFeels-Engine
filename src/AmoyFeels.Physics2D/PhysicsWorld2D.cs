// AmoyFeels.Physics2D — Box2D wrapper for the 2D engine.
//
// UNIT CONVENTION (important):
//   The ENGINE works in PIXELS. Box2D works in METERS. Every public position, size,
//   velocity and raycast parameter is in PIXELS (and px/s for velocities); this
//   wrapper converts on the way in and out using `pixelsPerMeter` (default 32 px/m).
//   Gravity is the ONE exception: it is physics-native and passed in m/s².
//
// Notes:
//   - One shape per body (box or circle). Handles are 1-based; 0 = invalid.
//   - Bodies live until Dispose — v1 has no per-body removal (Box2D's destroy is not
//     exposed on the body handle in the binding we build on).
//   - Sensor events are polled during Step() and re-raised as OnSensorEnter/OnSensorExit.
//   - Handle mapping uses each shape's UserData pointer (an integer round-trip, never
//     dereferenced) — AOT-safe, no reflection, no dictionaries of native ids.

using Brutal.Box2DApi;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>Opaque body reference. <see cref="Id"/> is 0 for invalid.</summary>
public struct Body2DHandle
{
    /// <summary>1-based body id; 0 means invalid.</summary>
    public int Id;

    /// <summary>The physics world this handle belongs to; 0 for detached handles.</summary>
    internal int WorldId;
}

/// <summary>A body's snapshot in ENGINE units (pixels, radians).</summary>
public struct Body2D
{
    /// <summary>World position in pixels.</summary>
    public float2 Position;

    /// <summary>Rotation in radians (counter-clockwise).</summary>
    public float Rotation;

    /// <summary>False when the body has come to rest.</summary>
    public bool IsAwake;

    /// <summary>True for trigger volumes (no collision response).</summary>
    public bool IsSensor;
}

/// <summary>
/// 2D physics world on Box2D. The engine speaks pixels; Box2D speaks meters —
/// this wrapper converts at the boundary (see the file header). Gravity is in m/s².
/// </summary>
public sealed class PhysicsWorld2D : IDisposable
{
    private static int s_nextWorldId;

    private readonly B2World _world;
    private readonly float _pixelsPerMeter;
    private readonly int _worldId = Interlocked.Increment(ref s_nextWorldId);
    private readonly List<(B2Body Body, B2Shape Shape, bool IsSensor, bool Alive)> _bodies = [];
    private bool _disposed;

    /// <summary>Creates the world. <paramref name="gravity"/> is in m/s² (e.g. (0, -9.81)).</summary>
    /// <param name="gravity">World gravity in m/s².</param>
    /// <param name="pixelsPerMeter">Scale between engine pixels and Box2D meters.</param>
    public PhysicsWorld2D(float2 gravity, float pixelsPerMeter = 32f)
    {
        if (pixelsPerMeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerMeter), pixelsPerMeter, "Pixels per meter must be positive.");

        _pixelsPerMeter = pixelsPerMeter;
        _world = Box2D.CreateWorld(B2WorldDef.Default);
        _world.SetGravity(gravity);
    }

    /// <summary>Raises when a shape begins overlapping a sensor. Args: (sensor, visitor).</summary>
    public event Action<Body2DHandle, Body2DHandle>? OnSensorEnter;

    /// <summary>Raises when a shape stops overlapping a sensor. Args: (sensor, visitor).</summary>
    public event Action<Body2DHandle, Body2DHandle>? OnSensorExit;

    /// <summary>Static (immovable) box centred at <paramref name="posPixels"/>.</summary>
    public Body2DHandle AddStaticBox(float2 posPixels, float2 halfExtentsPixels) =>
        AddBox(posPixels, halfExtentsPixels, B2BodyType.Static, 0, isSensor: false);

    /// <summary>Dynamic box. Mass is in kg; the shape density is derived from it.</summary>
    public Body2DHandle AddDynamicBox(float2 posPixels, float2 halfExtentsPixels, float mass, bool fixedRotation = false)
    {
        if (mass <= 0)
            throw new ArgumentOutOfRangeException(nameof(mass), mass, "Mass must be positive.");
        return AddBox(posPixels, halfExtentsPixels, B2BodyType.Dynamic, mass, isSensor: false, fixedRotation: fixedRotation);
    }

    /// <summary>Kinematic box: moved by velocity, not by forces.</summary>
    public Body2DHandle AddKinematicBox(float2 posPixels, float2 halfExtentsPixels) =>
        AddBox(posPixels, halfExtentsPixels, B2BodyType.Kinematic, 0, isSensor: false);

    /// <summary>Static trigger volume: no collision response, fires sensor events.</summary>
    public Body2DHandle AddSensorBox(float2 posPixels, float2 halfExtentsPixels) =>
        AddBox(posPixels, halfExtentsPixels, B2BodyType.Static, 0, isSensor: true);

    /// <summary>Dynamic circle. Mass is in kg; the shape density is derived from it.</summary>
    public Body2DHandle AddDynamicCircle(float2 posPixels, float radiusPixels, float mass, bool fixedRotation = false)
    {
        if (radiusPixels <= 0)
            throw new ArgumentOutOfRangeException(nameof(radiusPixels), radiusPixels, "Radius must be positive.");
        if (mass <= 0)
            throw new ArgumentOutOfRangeException(nameof(mass), mass, "Mass must be positive.");

        var body = _world.CreateBody(new B2BodyDef
        {
            Type = B2BodyType.Dynamic,
            Position = ToMeters(posPixels),
            FixedRotation = fixedRotation,
        });

        var handle = NextHandle();
        var radius = radiusPixels / _pixelsPerMeter;
        var def = ShapeDefFor(handle, isSensor: false);
        def.Density = mass / (MathF.PI * radius * radius);
        var shape = body.CreateCircleShape(def, new B2Circle { Center = new float2(0, 0), Radius = radius });
        RegisterLast(body, shape, isSensor: false);

        return handle;
    }

    /// <summary>Sets the world gravity in m/s².</summary>
    public void SetGravity(float2 gravityMeters) => _world.SetGravity(gravityMeters);

    /// <summary>Advances the simulation and dispatches pending sensor events.</summary>
    public void Step(float dt)
    {
        _world.Step(dt, 4);
        PumpSensorEvents();
    }

    /// <summary>Reads a body's transform in engine units. False if the handle is not from this world.</summary>
    public bool TryGetBody(Body2DHandle handle, out Body2D body)
    {
        if (handle.WorldId != _worldId || handle.Id < 1 || handle.Id > _bodies.Count)
        {
            body = default;
            return false;
        }

        var entry = _bodies[handle.Id - 1];
        // NOTE: B2Rot.GetAngle() calls b2Rot_GetAngle, which the shipped native
        // box2d library does NOT export (it is header-inline upstream) — computing
        // atan2 from the sin/cos pair instead.
        var rot = entry.Body.GetRotation();
        body = new Body2D
        {
            Position = ToPixels(entry.Body.GetPosition()),
            Rotation = MathF.Atan2(rot.S, rot.C),
            IsAwake = entry.Body.IsAwake(),
            IsSensor = entry.IsSensor,
        };
        return true;
    }

    /// <summary>Sets the linear velocity in pixels per second.</summary>
    public void SetLinearVelocity(Body2DHandle handle, float2 velocityPixelsPerSecond) =>
        GetBody(handle).SetLinearVelocity(ToMeters(velocityPixelsPerSecond));

    /// <summary>Gets the linear velocity in pixels per second.</summary>
    public float2 GetLinearVelocity(Body2DHandle handle) =>
        ToPixels(GetBody(handle).GetLinearVelocity());

    /// <summary>
    /// Casts a ray and reports the closest hit. Coordinates in pixels; sensors are
    /// not hit (Box2D queries skip sensors only when the filter says so — v1 hits
    /// everything solid).
    /// </summary>
    public bool Raycast(float2 fromPixels, float2 toPixels, out Body2DHandle hit, out float2 hitPointPixels)
    {
        var result = _world.CastRayClosest(ToMeters(fromPixels), ToMeters(toPixels - fromPixels), new B2QueryFilter());
        if (result.Hit)
        {
            hit = HandleFromShape(result.ShapeId);
            hitPointPixels = ToPixels(result.Point);
            return true;
        }

        hit = default;
        hitPointPixels = default;
        return false;
    }

    /// <summary>Destroys the world and all bodies.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _bodies.Clear();
        _world.Dispose();
    }

    /// <summary>Destroys a body in Box2D immediately. Returns false if the handle is invalid or already destroyed.</summary>
    public bool DestroyBody(Body2DHandle handle)
    {
        if (_disposed || handle.WorldId != _worldId || handle.Id < 1 || handle.Id > _bodies.Count)
            return false;
        var entry = _bodies[handle.Id - 1];
        if (!entry.Alive)
            return false;
        entry.Body.Dispose();
        _bodies[handle.Id - 1] = default;
        return true;
    }

    private Body2DHandle AddBox(float2 posPixels, float2 halfExtentsPixels, B2BodyType type, float mass, bool isSensor, bool fixedRotation = false)
    {
        if (halfExtentsPixels.X <= 0 || halfExtentsPixels.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(halfExtentsPixels), halfExtentsPixels, "Half extents must be positive.");

        var body = _world.CreateBody(new B2BodyDef
        {
            Type = type,
            Position = ToMeters(posPixels),
            FixedRotation = fixedRotation,
        });

        var handle = NextHandle();
        var half = ToMeters(halfExtentsPixels);
        var def = ShapeDefFor(handle, isSensor);
        if (type == B2BodyType.Dynamic && mass > 0)
        {
            var area = 4f * half.X * half.Y;
            def.Density = mass / area;
        }

        var shape = body.CreatePolygonShape(def, Box2D.MakeBox(half.X, half.Y));
        RegisterLast(body, shape, isSensor);
        return handle;
    }

    private unsafe B2ShapeDef ShapeDefFor(Body2DHandle handle, bool isSensor)
    {
        var def = B2ShapeDef.Default;
        // The handle id rides in the shape's UserData pointer — an integer
        // round-trip, never dereferenced. Lets events and raycasts map back in O(1).
        def.UserData = (void*)(long)handle.Id;
        def.IsSensor = isSensor;
        // Sensor events are OFF by default in Box2D, even for sensors, and the
        // visitor shape must opt in too — so every shape enables them.
        def.EnableSensorEvents = true;
        return def;
    }

    private Body2DHandle NextHandle()
    {
        // The entry is registered by the Add* methods right after the shape exists;
        // reserve the slot here so the handle value is known before shape creation.
        _bodies.Add(default);
        return new Body2DHandle { Id = _bodies.Count, WorldId = _worldId };
    }

    private void RegisterLast(B2Body body, B2Shape shape, bool isSensor) =>
        _bodies[^1] = (body, shape, isSensor, true);

    private B2Body GetBody(Body2DHandle handle)
    {
        if (handle.WorldId != _worldId || handle.Id < 1 || handle.Id > _bodies.Count || !_bodies[handle.Id - 1].Alive)
            throw new ArgumentException("Handle is not from this world or has been destroyed.", nameof(handle));
        return _bodies[handle.Id - 1].Body;
    }

    private void PumpSensorEvents()
    {
        unsafe
        {
            var events = _world.GetSensorEvents();
            for (var i = 0; i < events.BeginCount; i++)
            {
                var e = events.BeginEvents[i];
                OnSensorEnter?.Invoke(HandleFromShape(e.SensorShapeId), HandleFromShape(e.VisitorShapeId));
            }

            for (var i = 0; i < events.EndCount; i++)
            {
                var e = events.EndEvents[i];
                // End events can reference destroyed shapes; the binding's validity
                // check keeps us from reading stale UserData.
                if (!e.SensorShapeId.IsValid() || !e.VisitorShapeId.IsValid())
                    continue;
                OnSensorExit?.Invoke(HandleFromShape(e.SensorShapeId), HandleFromShape(e.VisitorShapeId));
            }
        }
    }

    private Body2DHandle HandleFromShape(B2Shape shape)
    {
        unsafe
        {
            var userData = shape.GetUserData();
            return userData == null ? default : new Body2DHandle { Id = (int)(long)userData, WorldId = _worldId };
        }
    }

    private float2 ToMeters(float2 pixels) => pixels / _pixelsPerMeter;

    private float2 ToPixels(float2 meters) => meters * _pixelsPerMeter;
}
