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
/// How it stays correct: entities live in signature groups whose columns share one
/// dense row order (the lockstep invariant — see <see cref="Group"/>), so within a
/// group the two components are row-aligned BY CONSTRUCTION. No probing, no
/// mis-pairing — the old sparse-set span-by-span trap cannot occur here. Iteration
/// order is unspecified (group creation order, then rows). Adding/removing
/// components during enumeration is allowed but the visit set may wobble (a
/// swapped-in entity can be seen twice or skipped); the PAIRING stays correct
/// either way. For the allocation-free span-sweep shape see
/// <see cref="World.QuerySpans{T1, T2}"/>.
/// </summary>
public ref struct QueryPairs<T1, T2>
    where T1 : struct
    where T2 : struct
{
    private readonly World _world;
    private readonly int _key1;
    private readonly int _key2;

    internal QueryPairs(World world, int key1, int key2)
    {
        _world = world;
        _key1 = key1;
        _key2 = key2;
    }

    /// <summary>Struct enumerator — zero allocation, no boxing.</summary>
    public Enumerator GetEnumerator() => new(_world.Groups, _key1, _key2);

    /// <summary>The per-entity enumerator (used by <c>foreach</c>).</summary>
    public ref struct Enumerator
    {
        private readonly List<Group> _groups;
        private readonly int _key1;
        private readonly int _key2;
        private int _groupIndex;
        private int _row;
        private QueryPair<T1, T2> _current;

        internal Enumerator(List<Group> groups, int key1, int key2)
        {
            _groups = groups;
            _key1 = key1;
            _key2 = key2;
            _groupIndex = 0;
            _row = 0;
            _current = default;
        }

        /// <summary>Advances to the next entity holding both components.</summary>
        public bool MoveNext()
        {
            // groups are only ever appended, so index walking is allocation-free and
            // deterministic; each step clamps to the group's LIVE count (the
            // documented wobble: a swap-remove can move rows, pairing stays correct)
            while (_groupIndex < _groups.Count)
            {
                var group = _groups[_groupIndex];
                if (!World.ContainsBoth(group, _key1, _key2) || _row >= group.Count)
                {
                    _groupIndex++;
                    _row = 0;
                    continue;
                }

                var row = _row++;
                _current = new QueryPair<T1, T2>(
                    group.Entities[row],
                    ref ((GroupColumn<T1>)group.Columns[_key1]!).Items[row],
                    ref ((GroupColumn<T2>)group.Columns[_key2]!).Items[row]);
                return true;
            }

            return false;
        }

        /// <summary>The current entity's component pair.</summary>
        public QueryPair<T1, T2> Current => _current;
    }
}
