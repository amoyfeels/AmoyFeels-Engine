using AmoyFeels.Numerics;

namespace AmoyFeels.Pathfinding;

/// <summary>
/// String-pulling (line-of-sight) path smoothing: replaces a raw A* cell path's waypoints
/// with the shortest polyline whose every segment has supercover line of sight on the grid
/// (see <see cref="NavGrid.HasLineOfSight(int2, int2)"/> — corners cannot be cut).
///
/// <para><b>Guarantees:</b> (1) every resulting segment is fully walkable; (2) the smoothed
/// polyline is never LONGER than the raw one — each shortcut is a straight-line triangle
/// inequality collapse; (3) deterministic — same path in, same polyline out.</para>
///
/// <para><b>Zero allocation:</b> writes into the <see cref="Path"/>'s own waypoint buffer
/// in place (output index never exceeds input index), so smoothing allocates nothing.</para>
/// </summary>
public static class PathSmoother
{
    /// <summary>
    /// Smooths <paramref name="path"/> in place using the grid the path was found on
    /// (recorded by <see cref="Pathfinder.FindPath"/>). No-op when the path has no cells.
    /// </summary>
    /// <exception cref="InvalidOperationException">The path was never filled by a pathfinder query.</exception>
    public static void Smooth(Path path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var grid = path.Grid ?? throw new InvalidOperationException(
            "Path has no grid — it was not produced by Pathfinder.FindPath; use Smooth(grid, path).");
        Smooth(grid, path);
    }

    /// <summary>Smooths <paramref name="path"/> against an explicit <paramref name="grid"/>.</summary>
    public static void Smooth(NavGrid grid, Path path)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count == 0)
            return;

        var cells = path.Cells;
        var write = path.WaypointWrite;
        var written = 0;
        var anchor = 0;

        write[written++] = grid.CellToWorld(cells[0]);
        while (anchor < path.Count - 1)
        {
            // Farthest cell visible from the anchor (greedy string-pull).
            var farthest = anchor + 1;
            for (var j = path.Count - 1; j > anchor + 1; j--)
            {
                if (grid.HasLineOfSight(cells[anchor], cells[j]))
                {
                    farthest = j;
                    break;
                }
            }

            write[written++] = grid.CellToWorld(cells[farthest]);
            anchor = farthest;
        }

        path.CommitWaypoints(written);
    }
}
