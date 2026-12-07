namespace AmoyFeels;

/// <summary>
/// Entity/component storage. Reflection-free (NativeAOT-safe): component stores are
/// keyed by static generic type ids and created purely through generic instantiation.
/// Entity ids are never recycled within a world's lifetime.
///
/// Storage model: entities sharing one component-set signature live in one
/// <see cref="Group" /> whose columns keep LOCKSTEP dense order — the alignment
/// invariant behind the span queries. Adding or removing any component migrates the
/// entity between groups (its values are copied across). The per-entity surface
/// (<see cref="Get{T}" /> and friends) routes through the group maps with O(1) array
/// reads — no hashing anywhere on the hot path.
/// </summary>
public sealed class World
{
    private static int s_nextWorldId;

    // per-entity maps: _groupOf[id] = the group holding the entity, _row[id] = its
    // dense row + 1 (0 = absent). Array reads only — the O(1) hot path.
    private readonly int _worldId = Interlocked.Increment(ref s_nextWorldId);
    private Group?[] _groupOf = new Group?[64];
    private int[] _row = new int[64];
    private bool[] _alive = new bool[64];
    private int _nextEntityId = 1;

    // every signature that exists, in creation order; the empty signature group
    // holds fresh entities until their first component arrives.
    private readonly List<Group> _groups = new();
    private readonly Group _empty;

    /// <summary>Largest component-type key seen + 1 — sizes group column maps.</summary>
    private int _keyCap = 16;

    // SoA configurations indexed by component-type key (null = plain AoS column).
    private object?[] _soaConfigs = new object?[16];

    public World()
    {
        _empty = new Group([], _keyCap);
        _groups.Add(_empty);
    }

    public Entity Create()
    {
        var id = _nextEntityId++;
        if (id >= _alive.Length)
        {
            Array.Resize(ref _alive, _alive.Length * 2);
            Array.Resize(ref _groupOf, _groupOf.Length * 2);
            Array.Resize(ref _row, _row.Length * 2);
        }

        _alive[id] = true;
        _groupOf[id] = _empty;
        _row[id] = _empty.AddRow(new Entity(id, _worldId)) + 1;
        return new Entity(id, _worldId);
    }

    /// <summary>Returns the world-owned handle for a live entity id.</summary>
    public Entity GetEntity(int id)
    {
        if (id <= 0 || id >= _nextEntityId || !_alive[id])
            throw new InvalidOperationException($"Entity {id} is not alive in this world.");
        return new Entity(id, _worldId);
    }

    /// <summary>Destroys the entity and removes all of its components. Idempotent.</summary>
    public void Destroy(Entity entity)
    {
        if (!IsAlive(entity))
            return;

        var row = _row[entity.Id] - 1;
        var group = _groupOf[entity.Id];
        if (group is not null)
        {
            var moved = group.SwapRemove(row);
            if (moved.Id > 0)
                _row[moved.Id] = row + 1;
        }

        _groupOf[entity.Id] = null;
        _row[entity.Id] = 0;
        _alive[entity.Id] = false;
    }

    public bool IsAlive(Entity entity) =>
        entity.WorldId == _worldId && entity.Id > 0 && entity.Id < _nextEntityId && _alive[entity.Id];

    public void Add<T>(Entity entity, T value) where T : struct
    {
        RequireAlive(entity);
        var key = KeyOf<T>();
        var group = GroupOf(entity.Id);
        var row = _row[entity.Id] - 1;

        if (group.Columns[key] is GroupColumn<T> column)
        {
            column.Items[row] = value; // Set semantics: overwrite in place
            return;
        }

        if (group.Columns[key] is SoaColumn<T> soaOverwrite)
        {
            soaOverwrite.Scatter(row, value); // Set semantics on split storage
            return;
        }

        // signature grows: migrate the row into the wider group
        var target = FindOrCreateGroup(group, key, add: true);
        EnsureColumn<T>(target, key); // before AddRow: the row machinery clears/ensures it
        var newRow = target.AddRow(entity);
        CopyRow(group, row, target, newRow, skipKey: -1);
        if (target.Columns[key] is SoaColumn<T> soa)
            soa.Scatter(newRow, value);
        else
            ((GroupColumn<T>)target.Columns[key]!).Items[newRow] = value;
        FinishMigration(entity.Id, group, row, target, newRow);
    }

    /// <summary>Ref to the live component. Throws if the entity lacks the component.</summary>
    /// <summary>
    /// Ref to the live component. Throws if the entity lacks the component. For
    /// SoA-split components (<see cref="UseSoa{T}"/>) a live ref does not exist —
    /// split storage keeps X/Y in separate arrays, so there are no contiguous bytes
    /// to reference; use <see cref="TryGet{T}"/> (maps through) or the spans from
    /// <see cref="QuerySoa{T1, T2}"/>.
    /// </summary>
    public ref T Get<T>(Entity entity) where T : struct
    {
        RequireAlive(entity);
        var group = GroupOf(entity.Id);
        var key = KeyOf<T>();
        if (group.Columns[key] is SoaColumn<T>)
            throw new InvalidOperationException(
                $"{typeof(T).Name} is SoA-split — no single ref exists; use TryGet (maps through) or QuerySoa<T1,T2> spans.");
        if (group.Columns[key] is not GroupColumn<T> column)
            throw new InvalidOperationException("Entity does not have this component.");
        return ref column.Items[_row[entity.Id] - 1];
    }

    public bool TryGet<T>(Entity entity, out T value) where T : struct
    {
        value = default;
        if (!IsAlive(entity))
            return false;
        if (GroupOf(entity.Id).Columns[KeyOf<T>()] is GroupColumn<T> column)
        {
            value = column.Items[_row[entity.Id] - 1];
            return true;
        }

        if (GroupOf(entity.Id).Columns[KeyOf<T>()] is SoaColumn<T> soa)
        {
            value = soa.Materialize(_row[entity.Id] - 1); // maps through the accessors
            return true;
        }

        return false;
    }

    /// <summary>Adds the component, or overwrites it if present.</summary>
    public void Set<T>(Entity entity, T value) where T : struct => Add(entity, value);

    public bool Has<T>(Entity entity) where T : struct
        => IsAlive(entity) && GroupOf(entity.Id).HasKey(KeyOf<T>());

    public void Remove<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity))
            return;

        var key = KeyOf<T>();
        var group = GroupOf(entity.Id);
        if (!group.HasKey(key))
            return;

        var row = _row[entity.Id] - 1;
        var target = FindOrCreateGroup(group, key, add: false);
        var newRow = target.AddRow(entity);
        CopyRow(group, row, target, newRow, skipKey: key);
        FinishMigration(entity.Id, group, row, target, newRow);
    }

    /// <summary>
    /// Fills <paramref name="results" /> with entities that have component T (in
    /// unspecified order), at most results.Length of them, and reports how many were
    /// written via <paramref name="count" />. Span-based so queries never allocate.
    /// </summary>
    public void Query<T>(Span<Entity> results, out int count) where T : struct
    {
        var key = KeyOf<T>();
        count = 0;
        for (var g = 0; g < _groups.Count && count < results.Length; g++)
        {
            var group = _groups[g];
            if (!group.HasKey(key))
                continue;
            var n = group.Count;
            for (var row = 0; row < n && count < results.Length; row++)
                results[count++] = group.Entities[row];
        }
    }

    /// <summary>
    /// Splits component <typeparamref name="T"/> into field-level SoA storage (X[] and
    /// Y[] in separate contiguous arrays — SIMD-ready). Call ONCE per type, before the
    /// first component of that type is added. The accessors compile per type at the
    /// call site (zero reflection, zero boxing, NativeAOT-safe):
    /// <code>
    /// world.UseSoa&lt;Position&gt;(p =&gt; p.X, p =&gt; p.Y, (x, y) =&gt; new Position { X = x, Y = y });
    /// </code>
    /// Reads and writes map through (<see cref="TryGet{T}"/>/<see cref="Set{T}"/>);
    /// <see cref="Get{T}"/> refuses (a ref needs the value's contiguous bytes — split
    /// storage has none); hot loops use <see cref="QuerySoa{T1, T2}"/>.
    /// </summary>
    public void UseSoa<T>(Func<T, float> getX, Func<T, float> getY, Func<float, float, T> make)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(getX);
        ArgumentNullException.ThrowIfNull(getY);
        ArgumentNullException.ThrowIfNull(make);
        var key = KeyOf<T>();
        if (_soaConfigs[key] is not null)
            throw new InvalidOperationException($"SoA accessors for {typeof(T).Name} are already configured.");
        for (var g = 0; g < _groups.Count; g++)
        {
            if (_groups[g].HasKey(key))
                throw new InvalidOperationException(
                    $"UseSoa must run before any component of {typeof(T).Name} exists.");
        }

        _soaConfigs[key] = new SoaConfig<T>(getX, getY, make);
    }

    /// <summary>
    /// Pair query: every entity holding BOTH <typeparamref name="T1"/> and
    /// <typeparamref name="T2"/>, as live component pairs. Zero allocation. Within
    /// each group the two columns are row-aligned by construction (lockstep dense
    /// order), so pairs can never be mis-paired — see <see cref="QueryPairs{T1, T2}" />.
    /// <code>
    /// foreach (var pair in world.Query&lt;Position, Velocity&gt;())
    ///     pair.First.X += pair.Second.X * dt;
    /// </code>
    /// </summary>
    public QueryPairs<T1, T2> Query<T1, T2>()
        where T1 : struct
        where T2 : struct
    {
        var key1 = KeyOf<T1>();
        var key2 = KeyOf<T2>();
        if (_soaConfigs[key1] is not null || _soaConfigs[key2] is not null)
            throw new InvalidOperationException(
                $"Query<T1,T2> cannot pair SoA-split components — use QuerySoa<T1,T2>() for field spans.");
        return new QueryPairs<T1, T2>(this, key1, key2);
    }

    /// <summary>
    /// SoA span query: the deepest DOD hot loop — per-FIELD contiguous arrays
    /// (X[] and Y[] separately, SIMD-friendly) for every group holding both
    /// components. Both types must be split first via <see cref="UseSoa{T}"/>.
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
    public SoaQuery<T1, T2> QuerySoa<T1, T2>()
        where T1 : struct
        where T2 : struct
    {
        var key1 = KeyOf<T1>();
        var key2 = KeyOf<T2>();
        if (_soaConfigs[key1] is null || _soaConfigs[key2] is null)
            throw new InvalidOperationException(
                $"QuerySoa<T1,T2> needs both components SoA-split first — call UseSoa<T>(...) for each.");
        return new SoaQuery<T1, T2>(this, key1, key2);
    }

    /// <summary>
    /// Span query: the hot-loop shape — every group holding BOTH components, as
    /// aligned row pairs of contiguous arrays. One linear sweep per group, no
    /// per-entity lookups.
    /// <code>
    /// foreach (var spans in world.QuerySpans&lt;Position, Velocity&gt;())
    /// {
    ///     var pos = spans.First;
    ///     var vel = spans.Second;
    ///     for (var i = 0; i &lt; pos.Length; i++)
    ///         pos[i].X += vel[i].X * dt;
    /// }
    /// </code>
    /// The spans borrow world memory: do NOT add/remove components during the loop
    /// (re-query afterwards instead). Row pairing stays correct even then, but the
    /// visited set may wobble.
    /// </summary>
    public QuerySpans<T1, T2> QuerySpans<T1, T2>()
        where T1 : struct
        where T2 : struct
    {
        var key1 = KeyOf<T1>();
        var key2 = KeyOf<T2>();
        if (_soaConfigs[key1] is not null || _soaConfigs[key2] is not null)
            throw new InvalidOperationException(
                "QuerySpans cannot iterate SoA-split components — use QuerySoa<T1,T2>() for field spans.");
        return new QuerySpans<T1, T2>(this, key1, key2);
    }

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
        for (var i = 0; i < entities.Length; i++)
            Add(entities[i], i < values.Length ? values[i] : default);
    }

    // ---- internals for the query enumerators (QueryPairs.cs / QuerySpans.cs) ----

    /// <summary>The group registry, in creation order (never shrinks).</summary>
    internal List<Group> Groups => _groups;

    /// <summary>Both keys must be members of the group's signature.</summary>
    internal static bool ContainsBoth(Group group, int key1, int key2)
        => group.HasKey(key1) && group.HasKey(key2);

    // ---- routing helpers ----

    private int KeyOf<T>() where T : struct
    {
        var key = ComponentTypeId<T>.Id;
        if (key >= _keyCap)
            EnsureKeyCapacity(key);
        return key;
    }

    /// <summary>
    /// Component-type ids are process-global and grow past the initial 16 slots.
    /// Grow this world's SoA config and every existing group's column map before
    /// any direct key-indexed access.
    /// </summary>
    private void EnsureKeyCapacity(int key)
    {
        _keyCap = key + 1;
        if (_soaConfigs.Length < _keyCap)
            Array.Resize(ref _soaConfigs, Math.Max(_keyCap, _soaConfigs.Length * 2));
        for (var g = 0; g < _groups.Count; g++)
            _groups[g].EnsureColumnCapacity(_keyCap);
    }

    private Group GroupOf(int entityId) => _groupOf[entityId]!;

    private void EnsureColumn<T>(Group group, int key) where T : struct
    {
        if (group.Columns[key] is not null)
            return;
        group.Columns[key] = _soaConfigs[key] is SoaConfig<T> soa
            ? new SoaColumn<T>(soa)
            : new GroupColumn<T>();
    }

    /// <summary>
    /// Finds (or creates) the group whose signature is the old one with
    /// <paramref name="key"/> added or removed. Column slots are cloned empty from
    /// the source group so migration has somewhere to copy into.
    /// </summary>
    private Group FindOrCreateGroup(Group source, int key, bool add)
    {
        var signature = new int[source.Keys.Length + (add ? 1 : -1)];
        var at = 0;
        for (var i = 0; i < source.Keys.Length; i++)
        {
            if (!add && source.Keys[i] == key)
                continue;
            signature[at++] = source.Keys[i];
        }

        if (add)
        {
            // insert sorted to keep signatures canonical
            var insert = 0;
            while (insert < at && signature[insert] < key)
                insert++;
            for (var j = at; j > insert; j--)
                signature[j] = signature[j - 1];
            signature[insert] = key;
            at++;
        }

        for (var g = 0; g < _groups.Count; g++)
        {
            if (_groups[g].Matches(signature))
                return _groups[g];
        }

        var created = new Group(signature, Math.Max(_keyCap, key + 1));
        for (var i = 0; i < source.Columns.Length; i++)
        {
            if (source.Columns[i] is { } column && Array.IndexOf(signature, i) >= 0)
                created.Columns[i] = column.CloneEmpty();
        }

        // note: a key being ADDED has no source column to clone — the generic caller
        // (World.Add<T>) creates it via EnsureColumn<T> before the first row lands.
        _groups.Add(created);
        return created;
    }

    private static void CopyRow(Group source, int sourceRow, Group target, int targetRow, int skipKey)
    {
        for (var k = 0; k < source.Columns.Length; k++)
        {
            if (k == skipKey || source.Columns[k] is not { } column)
                continue;
            target.Columns[k]?.CopyFrom(column, sourceRow, targetRow);
        }
    }

    private void FinishMigration(int entityId, Group source, int row, Group target, int newRow)
    {
        var moved = source.SwapRemove(row);
        if (moved.Id > 0)
            _row[moved.Id] = row + 1;
        _groupOf[entityId] = target;
        _row[entityId] = newRow + 1;
    }

    private void RequireAlive(Entity entity)
    {
        if (!IsAlive(entity))
            throw new InvalidOperationException($"Entity {entity.Id} is not alive in this world.");
    }
}

/// <summary>
/// Reflection-free component type key: one static generic field per component type,
/// so groups can be keyed without typeof/GetTypes/Activator (NativeAOT-safe).
/// </summary>
internal static class ComponentTypeId<T> where T : struct
{
    internal static readonly int Id = ComponentTypeIdCounter.Next();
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
