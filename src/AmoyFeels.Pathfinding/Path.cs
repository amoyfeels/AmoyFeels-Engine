using AmoyFeels.Numerics;

namespace AmoyFeels.Pathfinding;

/// <summary>Outcome of a <see cref="Pathfinder.FindPath"/> query.</summary>
public enum PathStatus
{
    /// <summary>A path from start to goal was found and written into the result buffer.</summary>
    Found,

    /// <summary>Goal is reachable in principle but not from the start (open set exhausted).</summary>
    NoPath,

    /// <summary>Start cell is outside the grid or not walkable.</summary>
    InvalidStart,

    /// <summary>Goal cell is outside the grid or not walkable.</summary>
    InvalidGoal,

    /// <summary>The expansion budget ran out before the goal was reached — retry with a larger
    /// <see cref="Pathfinder.MaxExpansions"/> or a coarser grid.</summary>
    BudgetExceeded,
}

/// <summary>
/// Reusable path buffer: the grid cells of an A* path plus the world-space waypoints a
/// smoother produces. One instance is meant to be kept alive across queries — it grows its
/// internal arrays to the longest path seen and then allocates nothing further
/// (the documented zero-alloc-after-warmup contract, see <see cref="Pathfinder"/>).
///
/// <para><b>Cells vs waypoints:</b> <see cref="Cells"/> are grid coordinates (x right,
/// y = 0 = TOP row, matching <see cref="Tilemaps.TileMap"/>) from start to goal inclusive;
/// <see cref="Waypoints"/> are world positions (Y-UP) — raw paths fill them with cell
/// centres, <see cref="PathSmoother"/> replaces them with the string-pulled polyline.
/// <see cref="WorldLength"/> measures whichever polyline is current.</para>
///
/// <para>Deterministic: same query → same cells, waypoints and <see cref="Cost"/>.</para>
/// </summary>
public sealed class Path
{
    int2[] _cells = new int2[16];
    float2[] _waypoints = new float2[16];
    int _count;
    int _waypointCount;

    /// <summary>How the last query ended. Set by <see cref="Pathfinder.FindPath"/>.</summary>
    public PathStatus Status { get; internal set; } = PathStatus.NoPath;

    /// <summary>Number of A* node expansions the last query performed (evidence for budget tuning).</summary>
    public int Expansions { get; internal set; }

    /// <summary>Raw path cost in WORLD units (cardinal step = CellSize, diagonal = √2·CellSize).</summary>
    public float Cost { get; internal set; }

    /// <summary>Grid the path was found on (set by <see cref="Pathfinder"/>; used by <see cref="PathSmoother"/>).</summary>
    public NavGrid? Grid { get; internal set; }

    /// <summary>Number of cells in the path (0 when not <see cref="PathStatus.Found"/>).</summary>
    public int Count => _count;

    /// <summary>Number of waypoints (equals <see cref="Count"/> for a raw path; fewer after smoothing).</summary>
    public int WaypointCount => _waypointCount;

    /// <summary>Path cells, start first. Empty span when not found.</summary>
    public ReadOnlySpan<int2> Cells => _cells.AsSpan(0, _count);

    /// <summary>World-space polyline (Y-UP). Empty span when not found.</summary>
    public ReadOnlySpan<float2> Waypoints => _waypoints.AsSpan(0, _waypointCount);

    /// <summary>Cell at <paramref name="index"/> (0 = start). Throws when out of range.</summary>
    public int2 CellAt(int index)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"index must be in [0, {_count}).");
        return _cells[index];
    }

    /// <summary>Waypoint at <paramref name="index"/>. Throws when out of range.</summary>
    public float2 WaypointAt(int index)
    {
        if ((uint)index >= (uint)_waypointCount)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"index must be in [0, {_waypointCount}).");
        return _waypoints[index];
    }

    /// <summary>
    /// Polyline length of the CURRENT waypoints in world units (raw cell centres or the
    /// smoothed polyline). String-pulling never grows this — see <see cref="PathSmoother"/>.
    /// </summary>
    public float WorldLength()
    {
        var length = 0f;
        for (var i = 1; i < _waypointCount; i++)
        {
            var dx = _waypoints[i].X - _waypoints[i - 1].X;
            var dy = _waypoints[i].Y - _waypoints[i - 1].Y;
            length += MathF.Sqrt(dx * dx + dy * dy);
        }
        return length;
    }

    /// <summary>Empties the path but keeps the allocated buffers (reuse across queries).</summary>
    public void Reset()
    {
        _count = 0;
        _waypointCount = 0;
        Status = PathStatus.NoPath;
        Expansions = 0;
        Cost = 0f;
    }

    internal void AddCell(int2 cell, float2 worldCentre)
    {
        if (_count == _cells.Length)
        {
            Array.Resize(ref _cells, _count * 2);
            Array.Resize(ref _waypoints, _count * 2);
        }
        _cells[_count] = cell;
        _waypoints[_count] = worldCentre;
        _count++;
        _waypointCount = _count;
    }

    /// <summary>Writable waypoint buffer for <see cref="PathSmoother"/> (in-place string-pulling).</summary>
    internal Span<float2> WaypointWrite => _waypoints.AsSpan();

    /// <summary>Commits the first <paramref name="count"/> waypoints written into <see cref="WaypointWrite"/>.</summary>
    internal void CommitWaypoints(int count)
    {
        if ((uint)count > (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(count), count, $"count must be in [0, {_count}].");
        _waypointCount = count;
    }
}
