using AmoyFeels.Numerics;

namespace AmoyFeels.Pathfinding;

/// <summary>
/// A* on a <see cref="NavGrid"/> (8-connected, cardinal cost 1·CellSize, diagonal √2·CellSize,
/// and diagonals may NOT cut blocked corners: both flanking cells must be walkable).
/// Octile-distance heuristic — admissible and consistent, so every cell is expanded once.
///
/// <para><b>Determinism contract:</b> the same (grid, start, goal) always yields the same
/// path, cost and expansion count. The open set is a binary heap whose total order is
/// documented and strict: primary key F = g + h ascending, ties broken by lower H, then
/// lower cell Y, then lower cell X (comparisons use exact IEEE float equality for F and H,
/// so the order is total for distinct cells). Neighbours are relaxed in a fixed order
/// (W, E, N, S, SW, SE, NW, NE in cell coordinates). No randomness, no dictionaries,
/// no wall-clock.</para>
///
/// <para><b>Zero allocation after warmup:</b> all working arrays (g, h, parent, state, heap,
/// reconstruction scratch) are sized to Width·Height and allocated in the constructor; a
/// query allocates nothing as long as the caller reuses its <see cref="Path"/> buffer
/// (which grows to its longest path once and then stops allocating). Never hangs: expansion
/// stops at <see cref="MaxExpansions"/> with <see cref="PathStatus.BudgetExceeded"/>.</para>
/// </summary>
public sealed class Pathfinder
{
    // Fixed relaxation order (determinism contract). Cell-space directions, y grows down.
    static readonly int2[] Neighbours =
    [
        new(-1, 0), new(1, 0), new(0, -1), new(0, 1),
        new(-1, -1), new(-1, 1), new(1, -1), new(1, 1),
    ];

    const float Sqrt2 = 1.4142135623730951f;

    /// <summary>The grid queries run on.</summary>
    public NavGrid Grid { get; }

    /// <summary>Hard cap on node expansions per query (0 in the constructor = Width·Height).</summary>
    public int MaxExpansions { get; set; }

    readonly float[] _g;
    readonly float[] _h;
    readonly float[] _f;
    readonly int[] _parent;
    readonly byte[] _state;      // 0 = unseen, 1 = open, 2 = closed
    readonly int[] _heap;        // binary heap of cell indices, ordered by Compare
    readonly int[] _scratch;     // reconstruction (goal → start), read backwards
    int _heapCount;

    /// <summary>Creates a pathfinder for <paramref name="grid"/>; working arrays are allocated here.</summary>
    public Pathfinder(NavGrid grid, int maxExpansions = 0)
    {
        Grid = grid ?? throw new ArgumentNullException(nameof(grid));
        MaxExpansions = maxExpansions > 0 ? maxExpansions : grid.Width * grid.Height;

        var cells = grid.Width * grid.Height;
        _g = new float[cells];
        _h = new float[cells];
        _f = new float[cells];
        _parent = new int[cells];
        _state = new byte[cells];
        _heap = new int[cells];
        _scratch = new int[cells];
    }

    /// <summary>
    /// Finds a path from <paramref name="start"/> to <paramref name="goal"/> into the reusable
    /// <paramref name="result"/> buffer (cells + raw waypoints = cell centres). Inspect
    /// <see cref="Path.Status"/> — invalid endpoints return <see cref="PathStatus.InvalidStart"/> /
    /// <see cref="PathStatus.InvalidGoal"/> without searching. start == goal yields a
    /// one-cell path. Returns the same <paramref name="result"/> instance.
    /// </summary>
    public Path FindPath(int2 start, int2 goal, Path result)
    {
        ArgumentNullException.ThrowIfNull(result);
        result.Reset();
        result.Grid = Grid;

        if (!Grid.IsWalkable(start))
        {
            result.Status = PathStatus.InvalidStart;
            return result;
        }
        if (!Grid.IsWalkable(goal))
        {
            result.Status = PathStatus.InvalidGoal;
            return result;
        }

        var width = Grid.Width;
        var startIdx = start.Y * width + start.X;
        var goalIdx = goal.Y * width + goal.X;

        if (startIdx == goalIdx)
        {
            result.Status = PathStatus.Found;
            result.AddCell(start, Grid.CellToWorld(start));
            return result;
        }

        Array.Clear(_state);
        Array.Clear(_parent, 0, _parent.Length);
        _heapCount = 0;

        _g[startIdx] = 0f;
        _h[startIdx] = Octile(start, goal) * Grid.CellSize;
        _f[startIdx] = _h[startIdx];
        _parent[startIdx] = -1;
        PushOpen(startIdx);
        result.Status = PathStatus.NoPath;

        var expansions = 0;
        while (_heapCount > 0)
        {
            var current = PopOpen();
            if (current == goalIdx)
            {
                result.Status = PathStatus.Found;
                result.Expansions = expansions;
                result.Cost = _g[goalIdx];
                Reconstruct(result, startIdx, goalIdx);
                return result;
            }

            _state[current] = 2; // closed
            expansions++;
            if (expansions > MaxExpansions)
            {
                result.Status = PathStatus.BudgetExceeded;
                result.Expansions = expansions;
                return result;
            }

            var cx = current % width;
            var cy = current / width;
            for (var n = 0; n < Neighbours.Length; n++)
            {
                var dir = Neighbours[n];
                var nx = cx + dir.X;
                var ny = cy + dir.Y;
                if ((uint)nx >= (uint)width || (uint)ny >= (uint)Grid.Height)
                    continue;

                var diagonal = dir.X != 0 && dir.Y != 0;
                if (diagonal &&
                    (!Grid.IsWalkable(new int2(cx + dir.X, cy)) || !Grid.IsWalkable(new int2(cx, cy + dir.Y))))
                    continue; // no corner cutting

                var neighbourIdx = ny * width + nx;
                if (_state[neighbourIdx] == 2 || !Grid.IsWalkable(new int2(nx, ny)))
                    continue;

                var step = diagonal ? Sqrt2 * Grid.CellSize : Grid.CellSize;
                var tentative = _g[current] + step;
                if (_state[neighbourIdx] == 1 && tentative >= _g[neighbourIdx])
                    continue;

                _parent[neighbourIdx] = current;
                _g[neighbourIdx] = tentative;
                _h[neighbourIdx] = Octile(new int2(nx, ny), goal) * Grid.CellSize;
                _f[neighbourIdx] = tentative + _h[neighbourIdx];
                if (_state[neighbourIdx] == 1)
                    SiftUp(FindInHeap(neighbourIdx));
                else
                    PushOpen(neighbourIdx);
            }
        }

        result.Expansions = expansions;
        return result;
    }

    static float Octile(int2 a, int2 b)
    {
        var dx = Math.Abs(a.X - b.X);
        var dy = Math.Abs(a.Y - b.Y);
        var min = Math.Min(dx, dy);
        var max = Math.Max(dx, dy);
        return (max - min) + min * Sqrt2;
    }

    void Reconstruct(Path result, int startIdx, int goalIdx)
    {
        // Walk goal → start into scratch, then emit start → goal with world centres.
        var width = Grid.Width;
        var count = 0;
        var idx = goalIdx;
        while (idx != -1)
        {
            _scratch[count++] = idx;
            if (idx == startIdx)
                break;
            idx = _parent[idx];
        }

        for (var i = count - 1; i >= 0; i--)
        {
            var cellIdx = _scratch[i];
            var cell = new int2(cellIdx % width, cellIdx / width);
            result.AddCell(cell, Grid.CellToWorld(cell));
        }
    }

    // ---- binary heap over cell indices, strict order (F asc, H asc, Y asc, X asc) --------

    int Compare(int a, int b)
    {
        var fa = _f[a];
        var fb = _f[b];
        if (fa < fb) return -1;
        if (fa > fb) return 1;

        var ha = _h[a];
        var hb = _h[b];
        if (ha < hb) return -1;
        if (ha > hb) return 1;

        var ya = a / Grid.Width;
        var yb = b / Grid.Width;
        if (ya < yb) return -1;
        if (ya > yb) return 1;

        var xa = a % Grid.Width;
        var xb = b % Grid.Width;
        if (xa < xb) return -1;
        if (xa > xb) return 1;
        return 0;
    }

    void PushOpen(int cellIdx)
    {
        _state[cellIdx] = 1;
        _heap[_heapCount++] = cellIdx;
        SiftUp(_heapCount - 1);
    }

    int PopOpen()
    {
        var top = _heap[0];
        _heapCount--;
        if (_heapCount > 0)
        {
            _heap[0] = _heap[_heapCount];
            SiftDown(0);
        }
        return top;
    }

    int FindInHeap(int cellIdx)
    {
        for (var i = 0; i < _heapCount; i++)
        {
            if (_heap[i] == cellIdx)
                return i;
        }
        return -1;
    }

    void SiftUp(int i)
    {
        while (i > 0)
        {
            var parent = (i - 1) / 2;
            if (Compare(_heap[i], _heap[parent]) >= 0)
                break;
            (_heap[i], _heap[parent]) = (_heap[parent], _heap[i]);
            i = parent;
        }
    }

    void SiftDown(int i)
    {
        while (true)
        {
            var left = 2 * i + 1;
            var right = left + 1;
            var best = i;
            if (left < _heapCount && Compare(_heap[left], _heap[best]) < 0)
                best = left;
            if (right < _heapCount && Compare(_heap[right], _heap[best]) < 0)
                best = right;
            if (best == i)
                break;
            (_heap[i], _heap[best]) = (_heap[best], _heap[i]);
            i = best;
        }
    }
}
