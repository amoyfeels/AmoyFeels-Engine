namespace AmoyFeels;

/// <summary>
/// One group's aligned SoA component spans, as yielded by
/// <see cref="World.QuerySoa{T1, T2}"/> — the deepest DOD shape: every field is its
/// own contiguous array (X[] and Y[] separately), so hot loops sweep pure scalar
/// spans (SIMD-friendly: <c>System.Numerics.Vector&lt;float&gt;</c> or plain
/// auto-vectorized loops). Row <c>i</c> of <see cref="X"/> and <see cref="Y"/>
/// belongs to <see cref="Entities"/>[<c>i</c>] — the lockstep invariant is per
/// FIELD: removal moves X and Y rows together, always.
///
/// The spans borrow world memory: do NOT add/remove components during the loop.
/// </summary>
public readonly ref struct SoaSpans
{
    /// <summary>The owning entities, row-aligned with both field spans.</summary>
    public ReadOnlySpan<Entity> Entities { get; }

    /// <summary>Live span of the X field column.</summary>
    public Span<float> X { get; }

    /// <summary>Live span of the Y field column.</summary>
    public Span<float> Y { get; }

    internal SoaSpans(ReadOnlySpan<Entity> entities, Span<float> x, Span<float> y)
    {
        Entities = entities;
        X = x;
        Y = y;
    }
}

/// <summary>
/// One group's two SoA component spans, as yielded by
/// <see cref="World.QuerySoa{T1, T2}"/>:
/// <code>
/// foreach (var g in world.QuerySoa&lt;Position, Velocity&gt;())
/// {
///     var px = g.First.X;  var py = g.First.Y;
///     var vx = g.Second.X; var vy = g.Second.Y;
///     for (var i = 0; i &lt; px.Length; i++)
///     {
///         px[i] += vx[i] * dt;
///         py[i] += vy[i] * dt;
///     }
/// }
/// </code>
/// </summary>
public readonly ref struct SoaPair<T1, T2>
    where T1 : struct
    where T2 : struct
{
    /// <summary>Aligned spans of the first component's X/Y fields.</summary>
    public SoaSpans First { get; }

    /// <summary>Aligned spans of the second component's X/Y fields.</summary>
    public SoaSpans Second { get; }

    internal SoaPair(SoaSpans first, SoaSpans second)
    {
        First = first;
        Second = second;
    }
}

/// <summary>
/// The SoA pair query returned by <see cref="World.QuerySoa{T1, T2}"/>: one linear
/// sweep per group over per-field contiguous arrays. Both component types must be
/// SoA-split first (<see cref="World.UseSoa{T}"/>). Groups are yielded in creation
/// order; a group qualifies when its signature holds BOTH component types.
/// </summary>
public ref struct SoaQuery<T1, T2>
    where T1 : struct
    where T2 : struct
{
    private readonly World _world;
    private readonly int _key1;
    private readonly int _key2;

    internal SoaQuery(World world, int key1, int key2)
    {
        _world = world;
        _key1 = key1;
        _key2 = key2;
    }

    /// <summary>Struct enumerator — zero allocation.</summary>
    public Enumerator GetEnumerator() => new(_world.Groups, _key1, _key2);

    /// <summary>
    /// DATA-PARALLEL SoA sweep: field spans are chunked across <paramref name="jobs"/>'
    /// workers and joined before returning (the loop-attachment law). THE KERNEL
    /// CONTRACT (see <see cref="SoaKernel"/>): rows are independent — write only your
    /// own rows and the result is bit-identical to the sequential loop. Small groups
    /// and single-worker pools run inline. Do NOT add/remove components mid-sweep.
    /// DEBUG HAZARD: writing outside your spans races the other chunks — a kernel bug,
    /// not an engine one.
    /// </summary>
    public void Parallel(JobSystem jobs, SoaKernel kernel, int minChunkRows = 4096)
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

            var first = (SoaColumn<T1>)group.Columns[_key1]!;
            var second = (SoaColumn<T2>)group.Columns[_key2]!;
            var entities = group.Entities;
            ParallelSweep.Run(jobs, n, minChunkRows, (s, e) => kernel(
                new SoaSpans(new ReadOnlySpan<Entity>(entities, s, e - s),
                    new Span<float>(first.X, s, e - s), new Span<float>(first.Y, s, e - s)),
                new SoaSpans(new ReadOnlySpan<Entity>(entities, s, e - s),
                    new Span<float>(second.X, s, e - s), new Span<float>(second.Y, s, e - s))));
        }
    }

    /// <summary>The per-group enumerator (used by <c>foreach</c>).</summary>
    public ref struct Enumerator
    {
        private readonly List<Group> _groups;
        private readonly int _key1;
        private readonly int _key2;
        private int _groupIndex;
        private SoaPair<T1, T2> _current;

        internal Enumerator(List<Group> groups, int key1, int key2)
        {
            _groups = groups;
            _key1 = key1;
            _key2 = key2;
            _groupIndex = 0;
            _current = default;
        }

        /// <summary>Advances to the next group holding both SoA components.</summary>
        public bool MoveNext()
        {
            while (_groupIndex < _groups.Count)
            {
                var group = _groups[_groupIndex++];
                if (!World.ContainsBoth(group, _key1, _key2))
                    continue;

                var n = group.Count;
                var first = (SoaColumn<T1>)group.Columns[_key1]!;
                var second = (SoaColumn<T2>)group.Columns[_key2]!;
                _current = new SoaPair<T1, T2>(
                    new SoaSpans(new ReadOnlySpan<Entity>(group.Entities, 0, n),
                        new Span<float>(first.X, 0, n), new Span<float>(first.Y, 0, n)),
                    new SoaSpans(new ReadOnlySpan<Entity>(group.Entities, 0, n),
                        new Span<float>(second.X, 0, n), new Span<float>(second.Y, 0, n)));
                return true;
            }

            return false;
        }

        /// <summary>The current group's aligned SoA pair.</summary>
        public SoaPair<T1, T2> Current => _current;
    }
}

/// <summary>
/// Per-world SoA accessors for one component type: how to read its X/Y fields and
/// how to rebuild a value from two floats. Declared once per type via
/// <see cref="World.UseSoa{T}"/> before the first component of that type is added.
/// Delegates compile per type at the call site — zero reflection, zero boxing,
/// NativeAOT-safe (the future sugar: a source generator can emit these calls).
/// </summary>
internal sealed class SoaConfig<T>
    where T : struct
{
    internal readonly Func<T, float> GetX;
    internal readonly Func<T, float> GetY;
    internal readonly Func<float, float, T> Make;

    internal SoaConfig(Func<T, float> getX, Func<T, float> getY, Func<float, float, T> make)
    {
        GetX = getX;
        GetY = getY;
        Make = make;
    }
}

/// <summary>
/// Field-level SoA column: X and Y live in SEPARATE contiguous arrays (the deepest
/// DOD form — SIMD-ready), kept in lockstep row order with every other column of the
/// group. Swap-removal moves both field rows together, so row i always belongs to
/// one entity — the mis-pairing trap cannot occur at field level either.
/// Per-entity <c>ref T</c> access is impossible on split storage (a ref needs the
/// value's contiguous bytes) — reads materialize through the accessors
/// (<see cref="TryGet"/> path), writes scatter through them (<see cref="Set"/> path),
/// and hot loops use the spans from <see cref="World.QuerySoa{T1, T2}"/>.
/// </summary>
internal sealed class SoaColumn<T> : IGroupColumn
    where T : struct
{
    internal readonly SoaConfig<T> Config;
    internal float[] X = new float[16];
    internal float[] Y = new float[16];

    internal SoaColumn(SoaConfig<T> config) => Config = config;

    public void EnsureCapacity(int needed)
    {
        if (needed <= X.Length)
            return;

        var capacity = X.Length * 2;
        while (needed > capacity)
            capacity = checked(capacity * 2);
        Array.Resize(ref X, capacity);
        Array.Resize(ref Y, capacity);
    }

    public void ClearRow(int row)
    {
        X[row] = 0;
        Y[row] = 0;
    }

    public void CopyFrom(IGroupColumn source, int sourceRow, int destRow)
    {
        var other = (SoaColumn<T>)source;
        X[destRow] = other.X[sourceRow];
        Y[destRow] = other.Y[sourceRow];
    }

    public void SwapRemove(int row, int lastRow)
    {
        // the field-level lockstep invariant: X and Y move together, always
        X[row] = X[lastRow];
        Y[row] = Y[lastRow];
    }

    public IGroupColumn CloneEmpty() => new SoaColumn<T>(Config);

    internal void Scatter(int row, T value)
    {
        X[row] = Config.GetX(value);
        Y[row] = Config.GetY(value);
    }

    internal T Materialize(int row) => Config.Make(X[row], Y[row]);
}
