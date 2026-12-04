namespace AmoyFeels.Ecs;

/// <summary>
/// Entity/component storage. Reflection-free (NativeAOT-safe): component stores are
/// keyed by static generic type ids and created purely through generic instantiation.
/// Entity ids are never recycled within a world's lifetime.
/// </summary>
public sealed class World
{
    private readonly Dictionary<int, IComponentStore> _stores = new();
    private bool[] _alive = new bool[64];
    private int _nextEntityId = 1;

    public Entity Create()
    {
        var id = _nextEntityId++;
        if (id >= _alive.Length)
            Array.Resize(ref _alive, _alive.Length * 2);
        _alive[id] = true;
        return new Entity(id);
    }

    /// <summary>Destroys the entity and removes all of its components. Idempotent.</summary>
    public void Destroy(Entity entity)
    {
        if (!IsAlive(entity))
            return;

        foreach (var store in _stores.Values)
            store.RemoveEntity(entity.Id);
        _alive[entity.Id] = false;
    }

    public bool IsAlive(Entity entity) => entity.Id > 0 && entity.Id < _nextEntityId && _alive[entity.Id];

    public void Add<T>(Entity entity, T value) where T : struct
    {
        RequireAlive(entity);
        Store<T>().Add(entity.Id, value);
    }

    /// <summary>Ref to the live component. Throws if the entity lacks the component.</summary>
    public ref T Get<T>(Entity entity) where T : struct
    {
        RequireAlive(entity);
        return ref Store<T>().GetRef(entity.Id);
    }

    public bool TryGet<T>(Entity entity, out T value) where T : struct
    {
        value = default;
        return IsAlive(entity) && Store<T>().TryGet(entity.Id, out value);
    }

    /// <summary>Adds the component, or overwrites it if present.</summary>
    public void Set<T>(Entity entity, T value) where T : struct
    {
        RequireAlive(entity);
        Store<T>().Add(entity.Id, value);
    }

    public bool Has<T>(Entity entity) where T : struct
        => IsAlive(entity) && Store<T>().Has(entity.Id);

    public void Remove<T>(Entity entity) where T : struct
    {
        if (IsAlive(entity))
            Store<T>().Remove(entity.Id);
    }

    /// <summary>
    /// Fills <paramref name="results" /> with entities that have component T (in
    /// unspecified order), at most results.Length of them, and reports how many were
    /// written via <paramref name="count" />. Span-based so queries never allocate.
    /// </summary>
    public void Query<T>(Span<Entity> results, out int count) where T : struct
        => Store<T>().Query(results, out count);

    private ComponentStore<T> Store<T>() where T : struct
    {
        var key = ComponentTypeId<T>.Id;
        if (!_stores.TryGetValue(key, out var store))
        {
            store = new ComponentStore<T>();
            _stores[key] = store;
        }

        return (ComponentStore<T>)store;
    }

    private void RequireAlive(Entity entity)
    {
        if (!IsAlive(entity))
            throw new InvalidOperationException($"Entity {entity.Id} is not alive in this world.");
    }
}
