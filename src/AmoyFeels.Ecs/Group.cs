namespace AmoyFeels;

/// <summary>
/// One aligned column inside a <see cref="Group" />. Every column of a group shares
/// the same dense row order — that IS the alignment invariant: row <c>i</c> of every
/// column belongs to one entity, always. Swap-removal moves the last row in lockstep
/// across every column (see <see cref="Group.SwapRemove" />), so the invariant
/// survives any add/remove, and span pairs built from two columns can never
/// mis-pair. Same component type = same column type (keys come from
/// <see cref="ComponentTypeId{T}" />), so the casts below are sound.
/// </summary>
internal interface IGroupColumn
{
    /// <summary>Grows the backing array to at least <paramref name="needed"/> slots.</summary>
    void EnsureCapacity(int needed);

    /// <summary>Writes default(T) into <paramref name="row"/> (a fresh row starts clean).</summary>
    void ClearRow(int row);

    /// <summary>Copies a value from another column of the SAME component type.</summary>
    void CopyFrom(IGroupColumn source, int sourceRow, int destRow);

    /// <summary>Moves the last row's value into <paramref name="row"/> (swap-remove).</summary>
    void SwapRemove(int row, int lastRow);

    /// <summary>A new empty column of the same component type (group creation/migration).</summary>
    IGroupColumn CloneEmpty();
}

/// <summary>
/// The dense component column: one contiguous <typeparamref name="T"/> array per
/// group per component type. This is what the hot loop sweeps with
/// <see cref="World.QuerySpans{T1, T2}" /> — linear memory, no lookups.
/// </summary>
internal sealed class GroupColumn<T> : IGroupColumn
    where T : struct
{
    internal T[] Items = new T[16];

    public void EnsureCapacity(int needed)
    {
        if (needed <= Items.Length)
            return;

        var capacity = Items.Length * 2;
        while (needed > capacity)
            capacity = checked(capacity * 2);
        Array.Resize(ref Items, capacity);
    }

    public void ClearRow(int row) => Items[row] = default;

    public void CopyFrom(IGroupColumn source, int sourceRow, int destRow)
        => Items[destRow] = ((GroupColumn<T>)source).Items[sourceRow];

    public void SwapRemove(int row, int lastRow) => Items[row] = Items[lastRow];

    public IGroupColumn CloneEmpty() => new GroupColumn<T>();
}

/// <summary>
/// A group of entities sharing one component-set signature, kept in lockstep dense
/// order across their columns (the archetype model, kept internal — the surface
/// vocabulary never grows). Entities live in exactly one group; adding or removing
/// ANY component migrates the entity to another group (its values are copied across),
/// and removal from a group is a single swap-remove applied to every column at once.
/// </summary>
internal sealed class Group
{
    /// <summary>Sorted component-type keys: the group's signature.</summary>
    internal readonly int[] Keys;

    /// <summary>Columns indexed by component-type key (sparse; null where not a member).</summary>
    internal IGroupColumn?[] Columns;

    /// <summary>The dense entity rows — Entities[row] owns the values at that row in every column.</summary>
    internal Entity[] Entities = new Entity[16];

    internal int Count;

    internal Group(int[] keys, int columnsLength)
    {
        Keys = keys;
        Columns = new IGroupColumn?[columnsLength];
    }

    /// <summary>Grows the key-indexed column map when a new component-type id appears.</summary>
    internal void EnsureColumnCapacity(int capacity)
    {
        if (capacity <= Columns.Length)
            return;
        Array.Resize(ref Columns, capacity);
    }

    internal bool HasKey(int key) => (uint)key < (uint)Columns.Length && Columns[key] is not null;

    internal bool Matches(int[] signature)
    {
        if (signature.Length != Keys.Length)
            return false;
        for (var i = 0; i < Keys.Length; i++)
        {
            if (Keys[i] != signature[i])
                return false;
        }

        return true;
    }

    /// <summary>Appends one row (cleared to defaults) and returns its index.</summary>
    internal int AddRow(Entity entity)
    {
        var row = Count;
        if (row == Entities.Length)
            Array.Resize(ref Entities, Entities.Length * 2);
        Entities[row] = entity;
        for (var i = 0; i < Columns.Length; i++)
        {
            var column = Columns[i];
            if (column is null)
                continue;
            column.EnsureCapacity(row + 1);
            column.ClearRow(row);
        }

        Count++;
        return row;
    }

    /// <summary>
    /// Swap-removes a row from every column at once (the lockstep invariant) and
    /// returns the entity that moved into the hole — the caller updates its row map.
    /// Returns an invalid Entity when nothing moved (row was the last).
    /// </summary>
    internal Entity SwapRemove(int row)
    {
        var last = Count - 1;
        var moved = new Entity(0);
        if (row != last)
        {
            moved = Entities[last];
            Entities[row] = moved;
            for (var i = 0; i < Columns.Length; i++)
                Columns[i]?.SwapRemove(row, last);
        }

        Count--;
        return moved;
    }
}
