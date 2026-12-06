namespace AmoyFeels;

/// <summary>
/// One group's aligned component spans, as yielded by
/// <see cref="World.QuerySpans{T1, T2}"/>. <see cref="First"/> row <c>i</c> and
/// <see cref="Second"/> row <c>i</c> belong to <see cref="Entities"/>[<c>i</c>] —
/// always, the alignment invariant guarantees it. The spans borrow world memory: do
/// NOT add/remove components while iterating (re-query afterwards); row pairing
/// survives even that (lockstep swap-remove), but the visited set may wobble.
/// </summary>
public readonly ref struct SpanPair<T1, T2>
    where T1 : struct
    where T2 : struct
{
    /// <summary>The owning entities, row-aligned with both spans.</summary>
    public ReadOnlySpan<Entity> Entities { get; }

    /// <summary>Live span of the first component column.</summary>
    public Span<T1> First { get; }

    /// <summary>Live span of the second component column.</summary>
    public Span<T2> Second { get; }

    internal SpanPair(ReadOnlySpan<Entity> entities, Span<T1> first, Span<T2> second)
    {
        Entities = entities;
        First = first;
        Second = second;
    }
}

/// <summary>
/// The span query returned by <see cref="World.QuerySpans{T1, T2}"/> — the hot-loop
/// shape: one linear sweep per group over contiguous arrays, no per-entity lookups.
/// <code>
/// foreach (var spans in world.QuerySpans&lt;Position, Velocity&gt;())
/// {
///     var pos = spans.First;
///     var vel = spans.Second;
///     for (var i = 0; i &lt; pos.Length; i++)
///         pos[i].X += vel[i].X * dt;
/// }
/// </code>
/// Groups are yielded in creation order; a group is included when its signature
/// holds BOTH component types (extra components are fine).
/// </summary>
public ref struct QuerySpans<T1, T2>
    where T1 : struct
    where T2 : struct
{
    private readonly World _world;
    private readonly int _key1;
    private readonly int _key2;

    internal QuerySpans(World world, int key1, int key2)
    {
        _world = world;
        _key1 = key1;
        _key2 = key2;
    }

    /// <summary>Struct enumerator — zero allocation.</summary>
    public Enumerator GetEnumerator() => new(_world.Groups, _key1, _key2);

    /// <summary>
    /// DATA-PARALLEL sweep of every qualifying group: rows are split into chunks and
    /// run across <paramref name="jobs"/>' workers, joined before returning (the
    /// loop-attachment law). THE KERNEL CONTRACT (see <see cref="SpanKernel{T1, T2}"/>):
    /// rows are independent — write only your own rows and the result is
    /// bit-identical to the sequential <c>foreach</c>, whatever the chunking.
    /// Groups sweep one after another (each parallel inside); small groups and
    /// single-worker pools run inline. Do NOT add/remove components during the sweep.
    /// DEBUG HAZARD: a kernel that writes outside its spans races the other chunks —
    /// that is a game bug, not an engine one; keep kernels local.
    /// </summary>
    public void Parallel(JobSystem jobs, SpanKernel<T1, T2> kernel, int minChunkRows = 4096)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(kernel);

        foreach (var group in _world.Groups)
        {
            if (!World.ContainsBoth(group, _key1, _key2))
                continue;

            var n = group.Count;
            if (n == 0)
                continue;

            var first = ((GroupColumn<T1>)group.Columns[_key1]!).Items;
            var second = ((GroupColumn<T2>)group.Columns[_key2]!).Items;
            ParallelSweep.Run(jobs, n, minChunkRows,
                (s, e) => kernel(new Span<T1>(first, s, e - s), new Span<T2>(second, s, e - s)));
        }
    }

    /// <summary>The per-group enumerator (used by <c>foreach</c>).</summary>
    public ref struct Enumerator
    {
        private readonly List<Group> _groups;
        private readonly int _key1;
        private readonly int _key2;
        private int _groupIndex;
        private SpanPair<T1, T2> _current;

        internal Enumerator(List<Group> groups, int key1, int key2)
        {
            _groups = groups;
            _key1 = key1;
            _key2 = key2;
            _groupIndex = 0;
            _current = default;
        }

        /// <summary>Advances to the next group holding both components.</summary>
        public bool MoveNext()
        {
            while (_groupIndex < _groups.Count)
            {
                var group = _groups[_groupIndex++];
                if (!World.ContainsBoth(group, _key1, _key2))
                    continue;

                var n = group.Count;
                _current = new SpanPair<T1, T2>(
                    new ReadOnlySpan<Entity>(group.Entities, 0, n),
                    new Span<T1>(((GroupColumn<T1>)group.Columns[_key1]!).Items, 0, n),
                    new Span<T2>(((GroupColumn<T2>)group.Columns[_key2]!).Items, 0, n));
                return true;
            }

            return false;
        }

        /// <summary>The current group's aligned span pair.</summary>
        public SpanPair<T1, T2> Current => _current;
    }
}
