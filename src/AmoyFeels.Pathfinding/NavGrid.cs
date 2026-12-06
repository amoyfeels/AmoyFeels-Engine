using AmoyFeels.Numerics;
using AmoyFeels.Tilemaps;

namespace AmoyFeels.Pathfinding;

/// <summary>
/// An occupancy navgrid: the walkable-cell mask every pathfinding query runs on.
///
/// <para><b>Coordinates.</b> Cells use the <see cref="TileMap"/> convention: x grows right,
/// y = 0 is the TOP row (increasing y walks down the map). World positions are Y-UP like the
/// sprite world, so <see cref="CellToWorld"/> and <see cref="WorldToCell"/> perform the flip.
/// A point on a cell boundary belongs to the cell BELOW/RIGHT of it (floor convention).</para>
///
/// <para><b>Agent-radius erosion.</b> <see cref="Eroded"/> shrinks the walkable area so a
/// disc of the given radius fits between path cells and walls; results are cached per radius
/// (quantised to whole erosion cells — radii with the same quantisation share one grid).
/// The erosion is conservative: a radius of any fraction over a whole number of cells erodes
/// a full extra ring (ceil semantics).</para>
///
/// <para><b>Line of sight</b> (<see cref="HasLineOfSight(int2, int2)"/>) is a supercover walk:
/// every cell the segment touches must be walkable, and an exact corner crossing additionally
/// requires both flanking cells — so a straight line can never cut a blocked corner.
/// Deterministic: same inputs → same answers; no allocation ever.</para>
/// </summary>
public sealed class NavGrid
{
    /// <summary>Grid width in cells.</summary>
    public int Width { get; }

    /// <summary>Grid height in cells.</summary>
    public int Height { get; }

    /// <summary>World units per cell (cell centres are 1·<see cref="CellSize"/> apart).</summary>
    public float CellSize { get; }

    readonly bool[] _walkable;
    readonly Dictionary<int, NavGrid> _erosionCache = [];

    NavGrid(int width, int height, float cellSize, bool[] walkable)
    {
        Width = width;
        Height = height;
        CellSize = cellSize;
        _walkable = walkable;
    }

    /// <summary>
    /// Builds a grid from a <c>bool[x, y]</c> mask indexed like tiles (x right, y = 0 = top).
    /// The array's first dimension is width, the second height.
    /// </summary>
    public static NavGrid FromBoolGrid(bool[,] walkable, float cellSize = 1f)
    {
        ArgumentNullException.ThrowIfNull(walkable);
        if (cellSize <= 0f)
            throw new ArgumentOutOfRangeException(nameof(cellSize), cellSize, "Cell size must be positive.");

        var width = walkable.GetLength(0);
        var height = walkable.GetLength(1);
        if (width <= 0 || height <= 0)
            throw new ArgumentException("Grid dimensions must be positive.", nameof(walkable));

        var flat = new bool[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                flat[y * width + x] = walkable[x, y];
        return new NavGrid(width, height, cellSize, flat);
    }

    /// <summary>
    /// Builds a grid from one <see cref="TileMap"/> layer treated as a WALKABLE layer:
    /// a painted tile (index ≥ 0) marks a walkable cell, an empty cell (-1) does not.
    /// Pass <paramref name="isWalkableTile"/> to interpret tile indices differently (it only
    /// receives painted indices; empty cells are always unwalkable). Cell size defaults to
    /// the map's tile size (1 tile = TileSizePx world units, matching the draw convention).
    /// </summary>
    public static NavGrid FromTilemap(TileMap map, int layer, Func<int, bool>? isWalkableTile = null, float cellSize = 0f)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (layer < 0 || layer >= map.LayerCount)
            throw new ArgumentOutOfRangeException(nameof(layer), layer, $"Layer must be in [0, {map.LayerCount}).");
        if (cellSize <= 0f)
            cellSize = map.TileSizePx;

        var flat = new bool[map.Width * map.Height];
        for (var y = 0; y < map.Height; y++)
        {
            for (var x = 0; x < map.Width; x++)
            {
                var tile = map.GetTile(layer, x, y);
                flat[y * map.Width + x] = tile >= 0 && (isWalkableTile?.Invoke(tile) ?? true);
            }
        }
        return new NavGrid(map.Width, map.Height, cellSize, flat);
    }

    /// <summary>True when the cell lies inside the grid (walkability not checked).</summary>
    public bool InBounds(int2 cell) => (uint)cell.X < (uint)Width && (uint)cell.Y < (uint)Height;

    /// <summary>True when the cell is inside the grid and walkable. Out-of-grid is never walkable.</summary>
    public bool IsWalkable(int2 cell) => InBounds(cell) && _walkable[cell.Y * Width + cell.X];

    /// <summary>Cell containing a Y-UP world position. Boundary points belong to the lower/right cell.</summary>
    public int2 WorldToCell(float2 world) =>
        new((int)MathF.Floor(world.X / CellSize),
            (int)MathF.Floor(Height - world.Y / CellSize));

    /// <summary>World centre (Y-UP) of a cell. No bounds check — the value is meaningful anyway.</summary>
    public float2 CellToWorld(int2 cell) =>
        new((cell.X + 0.5f) * CellSize, (Height - cell.Y - 0.5f) * CellSize);

    /// <summary>
    /// The grid shrunk by <paramref name="agentRadius"/> (world units): a cell survives only
    /// if every cell within Chebyshev distance n = ceil(radius / CellSize) is walkable, so any
    /// surviving cell centre keeps a full radius of clearance from unwalkable cells.
    /// Results are cached per radius; radius ≤ 0 returns this grid. The cache entry itself is
    /// allocated on first request (warmup), never per query.
    /// </summary>
    public NavGrid Eroded(float agentRadius)
    {
        if (agentRadius <= 0f)
            return this;

        var ring = (int)MathF.Ceiling(agentRadius / CellSize);
        var key = ring; // erosion depends only on the ring width, so radii sharing one share the cache
        if (_erosionCache.TryGetValue(key, out var cached))
            return cached;

        var flat = new bool[Width * Height];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var keep = true;
                for (var dy = -ring; dy <= ring && keep; dy++)
                {
                    for (var dx = -ring; dx <= ring; dx++)
                    {
                        if (!IsWalkable(new int2(x + dx, y + dy)))
                        {
                            keep = false;
                            break;
                        }
                    }
                }
                flat[y * Width + x] = keep;
            }
        }

        var eroded = new NavGrid(Width, Height, CellSize, flat);
        _erosionCache[key] = eroded;
        return eroded;
    }

    /// <summary>
    /// Supercover line of sight between two CELL CENTRES: true iff every cell the straight
    /// segment touches is walkable (exact corner crossings also require both flanking cells,
    /// so diagonals cannot squeeze through blocked corners).
    /// </summary>
    public bool HasLineOfSight(int2 a, int2 b) => LineOfSightCore(a.X + 0.5, a.Y + 0.5, b.X + 0.5, b.Y + 0.5);

    /// <summary>
    /// Supercover line of sight between two Y-UP WORLD positions (used by crowd obstacle
    /// lookahead). Same rules as the cell-centre variant.
    /// </summary>
    public bool HasLineOfSight(float2 from, float2 to) =>
        LineOfSightCore(from.X / CellSize, Height - from.Y / CellSize,
                        to.X / CellSize, Height - to.Y / CellSize);

    // DDA cell walk in cell-fraction space (x right, y down). Deterministic; exact float
    // equality decides corner crossings, so identical inputs always take the same walk.
    bool LineOfSightCore(double u0, double v0, double u1, double v1)
    {
        var cx = (int)Math.Floor(u0);
        var cy = (int)Math.Floor(v0);
        if (!IsWalkable(new int2(cx, cy)))
            return false;

        var cxEnd = (int)Math.Floor(u1);
        var cyEnd = (int)Math.Floor(v1);
        if (!IsWalkable(new int2(cxEnd, cyEnd)))
            return false;
        if (cx == cxEnd && cy == cyEnd)
            return true;

        var du = u1 - u0;
        var dv = v1 - v0;
        var stepX = du > 0 ? 1 : du < 0 ? -1 : 0;
        var stepY = dv > 0 ? 1 : dv < 0 ? -1 : 0;
        var tDeltaX = stepX != 0 ? 1.0 / Math.Abs(du) : double.PositiveInfinity;
        var tDeltaY = stepY != 0 ? 1.0 / Math.Abs(dv) : double.PositiveInfinity;
        var tMaxX = stepX != 0
            ? ((stepX > 0 ? Math.Floor(u0) + 1 : Math.Floor(u0)) - u0) / du
            : double.PositiveInfinity;
        var tMaxY = stepY != 0
            ? ((stepY > 0 ? Math.Floor(v0) + 1 : Math.Floor(v0)) - v0) / dv
            : double.PositiveInfinity;

        while (cx != cxEnd || cy != cyEnd)
        {
            if (tMaxX < tMaxY)
            {
                cx += stepX;
                tMaxX += tDeltaX;
            }
            else if (tMaxY < tMaxX)
            {
                cy += stepY;
                tMaxY += tDeltaY;
            }
            else
            {
                // Exact corner crossing: the segment passes through a grid corner — both
                // flanking cells are touched and must be walkable too (no corner cutting).
                if (!IsWalkable(new int2(cx + stepX, cy)) || !IsWalkable(new int2(cx, cy + stepY)))
                    return false;
                cx += stepX;
                cy += stepY;
                tMaxX += tDeltaX;
                tMaxY += tDeltaY;
            }

            if (!IsWalkable(new int2(cx, cy)))
                return false;
        }

        return true;
    }
}
