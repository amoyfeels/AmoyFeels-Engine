namespace AmoyFeels;

/// <summary>
/// One entity and two of its components, as yielded by <see cref="World.Query{T1, T2}"/>.
/// <see cref="First"/> and <see cref="Second"/> are live references: writing through
/// them writes the components in the world. A <c>ref struct</c> — it borrows world
/// memory and never escapes the loop it lives in.
/// </summary>
public ref struct QueryPair<T1, T2>
    where T1 : struct
    where T2 : struct
{
    /// <summary>The entity these components belong to.</summary>
    public Entity Entity;

    /// <summary>Live reference to the first component.</summary>
    public ref T1 First;

    /// <summary>Live reference to the second component.</summary>
    public ref T2 Second;

    internal QueryPair(Entity entity, ref T1 first, ref T2 second)
    {
        Entity = entity;
        First = ref first;
        Second = ref second;
    }
}

/// <summary>
/// The pair query returned by <see cref="World.Query{T1, T2}"/>: enumerate it to walk
/// every entity holding BOTH components.
/// <code>
/// foreach (var pair in world.Query&lt;Position, Velocity&gt;())
///     pair.First.X += pair.Second.X * dt;
/// </code>
///
/// How it stays correct: component stores are sparse sets whose dense orders DIVERGE
/// after removals (swap-remove), so this query drives off the SMALLER store's dense
/// list and finds the other component by O(1) sparse-array probe. Entities are never
/// mis-paired — unlike a span-by-span join, which would silently mix entity parts.
/// Iteration order is unspecified. Adding/removing components during enumeration is
/// allowed but the visit set may wobble (a swapped-in entity can be seen twice or
/// skipped); the PAIRING stays correct either way.
/// </summary>
public ref struct QueryPairs<T1, T2>
    where T1 : struct
    where T2 : struct
{
    private readonly ComponentStore<T1> _store1;
    private readonly ComponentStore<T2> _store2;
    private readonly bool _firstDrives;

    internal QueryPairs(ComponentStore<T1> store1, ComponentStore<T2> store2)
    {
        _store1 = store1;
        _store2 = store2;
        // the smaller dense list drives: fewer sparse probes overall
        _firstDrives = store1.Count <= store2.Count;
    }

    /// <summary>Struct enumerator — zero allocation, no boxing.</summary>
    public Enumerator GetEnumerator() => new(_store1, _store2, _firstDrives);

    /// <summary>The per-entity enumerator (used by <c>foreach</c>).</summary>
    public ref struct Enumerator
    {
        private readonly ComponentStore<T1> _store1;
        private readonly ComponentStore<T2> _store2;
        private readonly bool _firstDrives;
        private readonly int _driverCount;
        private int _index;
        private QueryPair<T1, T2> _current;

        internal Enumerator(ComponentStore<T1> store1, ComponentStore<T2> store2, bool firstDrives)
        {
            _store1 = store1;
            _store2 = store2;
            _firstDrives = firstDrives;
            // snapshot the driver length: a removal during enumeration shrinks the
            // store, and the snapshot keeps MoveNext inside the original bounds
            _driverCount = firstDrives ? store1.Count : store2.Count;
            _index = 0;
            _current = default;
        }

        /// <summary>Advances to the next entity holding both components.</summary>
        public bool MoveNext()
        {
            while (_index < _driverCount)
            {
                var dense = _index++;
                if (_firstDrives)
                {
                    var id = _store1.EntityAt(dense);
                    var slot2 = _store2.SparseSlot(id);
                    if (slot2 == 0)
                        continue; // lacks the second component

                    _current = new QueryPair<T1, T2>(
                        new Entity(id),
                        ref _store1.ItemRefAt(dense),
                        ref _store2.ItemRefAt(slot2 - 1));
                }
                else
                {
                    var id = _store2.EntityAt(dense);
                    var slot1 = _store1.SparseSlot(id);
                    if (slot1 == 0)
                        continue;

                    _current = new QueryPair<T1, T2>(
                        new Entity(id),
                        ref _store1.ItemRefAt(slot1 - 1),
                        ref _store2.ItemRefAt(dense));
                }

                return true;
            }

            return false;
        }

        /// <summary>The current entity's component pair.</summary>
        public QueryPair<T1, T2> Current => _current;
    }
}
