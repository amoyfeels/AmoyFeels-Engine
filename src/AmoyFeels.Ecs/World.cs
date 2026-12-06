namespace AmoyFeels;

/// <summary>
/// Entity/component storage. Reflection-free (NativeAOT-safe): component stores are
/// keyed by static generic type ids and created purely through generic instantiation.
/// Entity ids are never recycled within a world's lifetime.
/// </summary>
public sealed class World
{
    // stores indexed by ComponentTypeId<T>.Id — an O(1) array read on every hot-path
    // call (a Dictionary lookup hashed once per Get/Add/Set; at millions of calls per
    // frame that hash WAS the ECS's cost). Sparse type ids keep the array tiny.
    private IComponentStore?[] _stores = new IComponentStore?[16];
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

        foreach (var store in _stores)
            store?.RemoveEntity(entity.Id);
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

    /// <summary>
    /// Pair query: every entity holding BOTH <typeparamref name="T1"/> and
    /// <typeparamref name="T2"/>, as live component pairs. Zero allocation; drives off
    /// the smaller store and sparse-probes the other (correct under removals — see
    /// <see cref="QueryPairs{T1, T2}"/>).
    /// <code>
    /// foreach (var pair in world.Query&lt;Position, Velocity&gt;())
    ///     pair.First.X += pair.Second.X * dt;
    /// </code>
    /// </summary>
    public QueryPairs<T1, T2> Query<T1, T2>()
        where T1 : struct
        where T2 : struct
        => new(Store<T1>(), Store<T2>());

    /// <summary>
    /// Creates <paramref name="count"/> entities in one call and writes them into
    /// <paramref name="results"/> (at most results.Length). The bulk-population twin of
    /// <see cref="Create"/> — one alive-array pass instead of per-call overhead.
    /// </summary>
    public void CreateBulk(int count, Span<Entity> results)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Count must be >= 0.");
        var n = Math.Min(count, results.Length);
        for (var i = 0; i < n; i++)
            results[i] = Create();
    }

    /// <summary>
    /// Adds <typeparamref name="T"/> to many entities in one call — the bulk twin of
    /// <see cref="Add{T}(Entity, T)"/>. <paramref name="values"/> may be shorter than
    /// <paramref name="entities"/> (the tail keeps default(T)), and overwrites existing
    /// components exactly like <see cref="Set{T}(Entity, T)"/>.
    /// </summary>
    public void AddBulk<T>(ReadOnlySpan<Entity> entities, ReadOnlySpan<T> values) where T : struct
    {
        var store = Store<T>();
        for (var i = 0; i < entities.Length; i++)
        {
            RequireAlive(entities[i]);
            store.Add(entities[i].Id, i < values.Length ? values[i] : default);
        }
    }

    private ComponentStore<T> Store<T>() where T : struct
    {
        var key = ComponentTypeId<T>.Id;
        if (key >= _stores.Length)
            Array.Resize(ref _stores, Math.Max(key + 1, _stores.Length * 2));
        if (_stores[key] is not ComponentStore<T> store)
        {
            store = new ComponentStore<T>();
            _stores[key] = store;
        }

        return store;
    }

    private void RequireAlive(Entity entity)
    {
        if (!IsAlive(entity))
            throw new InvalidOperationException($"Entity {entity.Id} is not alive in this world.");
    }
}
