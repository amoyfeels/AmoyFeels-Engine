namespace AmoyFeels;

internal interface IComponentStore
{
    void RemoveEntity(int entityId);
}

/// <summary>
/// Global counter behind per-type ids. Lives on a non-generic class so every
/// <see cref="ComponentTypeId{T}" /> instantiation draws from the same sequence.
/// </summary>
internal static class ComponentTypeIdCounter
{
    private static int s_next;

    internal static int Next() => Interlocked.Increment(ref s_next);
}

/// <summary>
/// Reflection-free component type key: one static generic field per component type,
/// so stores can be keyed without typeof/GetTypes/Activator (NativeAOT-safe).
/// </summary>
internal static class ComponentTypeId<T> where T : struct
{
    internal static readonly int Id = ComponentTypeIdCounter.Next();
}

/// <summary>
/// Sparse-set store for one component type: O(1) add/get/remove, dense storage for
/// iteration. Unordered after removals (swap-remove).
/// </summary>
internal sealed class ComponentStore<T> : IComponentStore where T : struct
{
    private int[] _sparse = new int[64]; // entityId -> dense index + 1 (0 = absent)
    private int[] _entities = new int[16]; // dense entity ids
    private T[] _items = new T[16];
    private int _count;

    /// <summary>Adds or overwrites the component.</summary>
    public void Add(int entityId, T value)
    {
        EnsureSparse(entityId);
        var slot = _sparse[entityId];
        if (slot != 0)
        {
            _items[slot - 1] = value;
            return;
        }

        if (_count == _items.Length)
        {
            Array.Resize(ref _items, _items.Length * 2);
            Array.Resize(ref _entities, _entities.Length * 2);
        }

        _entities[_count] = entityId;
        _items[_count] = value;
        _sparse[entityId] = _count + 1;
        _count++;
    }

    public ref T GetRef(int entityId)
    {
        var slot = SlotOf(entityId);
        if (slot == 0)
            throw new InvalidOperationException("Entity does not have this component.");
        return ref _items[slot - 1];
    }

    public bool TryGet(int entityId, out T value)
    {
        var slot = SlotOf(entityId);
        if (slot == 0)
        {
            value = default;
            return false;
        }

        value = _items[slot - 1];
        return true;
    }

    public bool Has(int entityId) => SlotOf(entityId) != 0;

    public void Remove(int entityId)
    {
        var slot = SlotOf(entityId);
        if (slot != 0)
            RemoveAt(slot - 1);
    }

    public void RemoveEntity(int entityId) => Remove(entityId);

    public void Query(Span<Entity> results, out int count)
    {
        count = Math.Min(results.Length, _count);
        for (var i = 0; i < count; i++)
            results[i] = new Entity(_entities[i]);
    }

    // ---- internals for the pair query (QueryPairs.cs): the dense columns and the
    // sparse probe, exposed to sibling code only — the public surface stays tiny.
    internal int Count => _count;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal int EntityAt(int denseIndex) => _entities[denseIndex];

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal ref T ItemRefAt(int denseIndex) => ref _items[denseIndex];

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal int SparseSlot(int entityId) => SlotOf(entityId);

    private int SlotOf(int entityId) => (uint)entityId < (uint)_sparse.Length ? _sparse[entityId] : 0;

    private void EnsureSparse(int entityId)
    {
        if (entityId < _sparse.Length)
            return;

        var capacity = _sparse.Length * 2;
        while (entityId >= capacity)
            capacity = checked(capacity * 2);
        Array.Resize(ref _sparse, capacity);
    }

    private void RemoveAt(int index)
    {
        var last = _count - 1;
        var removedId = _entities[index];
        if (index != last)
        {
            var movedId = _entities[last];
            _entities[index] = movedId;
            _items[index] = _items[last];
            _sparse[movedId] = index + 1;
        }

        _sparse[removedId] = 0;
        _count--;
    }
}
