using Brutal.JoltApi;
using AmoyFeels.Numerics;

namespace AmoyFeels.Physics;

/// <summary>Opaque reference to a body in a <see cref="PhysicsWorld"/>.</summary>
public struct BodyHandle
{
    /// <summary>Index into the world's internal body table; not a Jolt body ID.</summary>
    public int Id;
}

/// <summary>A body's transform and activity snapshot.</summary>
public struct Body
{
    /// <summary>World-space centre of the body.</summary>
    public float3 Position;

    /// <summary>World-space rotation as a quaternion in (x, y, z, w) order.</summary>
    public float4 Rotation;

    /// <summary>True while the body is still simulating, false once it has come to rest.</summary>
    public bool IsAwake;
}

/// <summary>
/// A self-contained Jolt physics world: box bodies on two collision layers (static and moving),
/// fixed-timestep stepping and body snapshots. Gravity is Jolt's default (0, -9.81, 0).
///
/// One PhysicsWorld at a time: Jolt's allocator/factory/type registration is process-global,
/// so the constructor registers it and Dispose unregisters it. Bodies live until Dispose
/// (there is no removal API yet).
/// </summary>
public sealed class PhysicsWorld : IDisposable
{
    private const ushort STATIC_LAYER = 0;
    private const ushort MOVING_LAYER = 1;
    private const int MAX_BODIES = 1024;

    private readonly TempAllocatorImpl _tempAllocator;
    private readonly JobSystemThreadPool _jobSystem;
    private readonly BroadPhaseLayerInterfaceTable _broadPhaseLayers;
    private readonly ObjectLayerPairFilterTable _pairFilter;
    private readonly ObjectVsBroadPhaseLayerFilterTable _broadPhaseFilter;
    private readonly PhysicsSystem _physicsSystem;
    private readonly BodyInterface _bodyInterface;

    // BodyHandle.Id → Jolt body ID. Internal on purpose: Jolt body IDs are engine-internal.
    private readonly List<uint> _bodyIds = [];

    private bool _disposed;

    /// <summary>Creates the world: Jolt types, job system, collision layers and the physics system.</summary>
    public PhysicsWorld()
    {
        // Jolt needs an allocator, a factory and its types registered before anything else.
        Jolt.RegisterDefaultAllocator();
        Factory.Instance = Factory.Create();
        Jolt.RegisterTypes();

        _tempAllocator = TempAllocatorImpl.Create(10 * 1024 * 1024);
        _jobSystem = JobSystemThreadPool.Create(2048, 8, -1);

        // One broad phase layer per object layer; moving objects collide with static ones and
        // each other.
        _broadPhaseLayers = BroadPhaseLayerInterfaceTable.Create(2, 2);
        _broadPhaseLayers.MapObjectToBroadPhaseLayer(STATIC_LAYER, 0);
        _broadPhaseLayers.MapObjectToBroadPhaseLayer(MOVING_LAYER, 1);

        _pairFilter = ObjectLayerPairFilterTable.Create(2);
        _pairFilter.EnableCollision(STATIC_LAYER, MOVING_LAYER);
        _pairFilter.EnableCollision(MOVING_LAYER, MOVING_LAYER);

        _broadPhaseFilter = ObjectVsBroadPhaseLayerFilterTable.Create(_broadPhaseLayers, 2, _pairFilter, 2);

        _physicsSystem = PhysicsSystem.Create();
        _physicsSystem.Init(MAX_BODIES, 0, MAX_BODIES, MAX_BODIES, _broadPhaseLayers, _broadPhaseFilter, _pairFilter);
        _bodyInterface = _physicsSystem.GetBodyInterface(); // Default gravity is (0, -9.81, 0).
    }

    /// <summary>Adds an immovable box centred at <paramref name="pos"/> with the given half extents.</summary>
    public BodyHandle AddStaticBox(float3 pos, float3 halfExtents) =>
        AddBox(pos, halfExtents, MotionType.Static, STATIC_LAYER, Activation.DontActivate, 0);

    /// <summary>
    /// Adds a dynamic box centred at <paramref name="pos"/>. Jolt derives mass from shape density,
    /// so the density is set from the box volume to hit the requested <paramref name="mass"/>.
    /// </summary>
    public BodyHandle AddDynamicBox(float3 pos, float3 halfExtents, float mass)
    {
        if (mass <= 0)
            throw new ArgumentOutOfRangeException(nameof(mass), mass, "Mass must be positive.");
        return AddBox(pos, halfExtents, MotionType.Dynamic, MOVING_LAYER, Activation.Activate, mass);
    }

    /// <summary>Advances the simulation by <paramref name="dt"/> seconds.</summary>
    public void Step(float dt) => _physicsSystem.Update(dt, 1, _tempAllocator, _jobSystem);

    /// <summary>Sets the world gravity vector, e.g. (0, -9.81, 0) for the Earth default.</summary>
    public void SetGravity(float3 gravity) => _physicsSystem.SetGravity(gravity);

    /// <summary>Reads a body's transform and activity. False if the handle is not from this world.</summary>
    public bool TryGetBody(BodyHandle handle, out Body body)
    {
        if (handle.Id < 0 || handle.Id >= _bodyIds.Count)
        {
            body = default;
            return false;
        }

        var id = _bodyIds[handle.Id];
        var rotation = _bodyInterface.GetRotation(id);
        body = new Body
        {
            Position = _bodyInterface.GetPosition(id),
            Rotation = new float4(rotation.X, rotation.Y, rotation.Z, rotation.W),
            IsAwake = _bodyInterface.IsActive(id),
        };
        return true;
    }

    /// <summary>Destroys every body, then the Jolt world, its job system and type registrations.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        // Bodies are IDs, not IDisposable: remove and destroy them while the physics system
        // still exists.
        foreach (var id in _bodyIds)
        {
            _bodyInterface.RemoveBody(id);
            _bodyInterface.DestroyBody(id);
        }

        _bodyIds.Clear();

        // Disposed in reverse dependency order.
        _physicsSystem.Dispose();
        _broadPhaseFilter.Dispose();
        _pairFilter.Dispose();
        _broadPhaseLayers.Dispose();
        _jobSystem.Dispose();
        _tempAllocator.Dispose();

        Jolt.UnregisterTypes();
        Factory.DestroyInstance();
    }

    private BodyHandle AddBox(float3 pos, float3 halfExtents, MotionType motion, ushort layer, Activation activation, float mass)
    {
        if (halfExtents.X <= 0 || halfExtents.Y <= 0 || halfExtents.Z <= 0)
            throw new ArgumentOutOfRangeException(nameof(halfExtents), halfExtents, "Half extents must be positive.");

        using var shape = BoxShapeSettings.Create(halfExtents, 0.05f, default);
        if (motion == MotionType.Dynamic)
        {
            var volume = 8f * halfExtents.X * halfExtents.Y * halfExtents.Z;
            shape.SetDensity(mass / volume);
        }

        // ENGINE SEAM: the quaternion type is Brutal plumbing (boundary law).
        using var settings = BodyCreationSettings.Create(shape, pos, Brutal.Numerics.floatQuat.Identity, motion, layer);
        var id = _bodyInterface.CreateAndAddBody(settings, activation);
        _bodyIds.Add(id);
        return new BodyHandle { Id = _bodyIds.Count - 1 };
    }
}
