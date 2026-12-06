using AmoyFeels.Numerics;
using AmoyFeels.Physics2D;

namespace AmoyFeels.Tilemaps;

/// <summary>
/// Turns solid tiles into static physics boxes with GREEDY RUN MERGING: each row is
/// scanned left→right and every maximal horizontal run of solid tiles becomes ONE
/// static box (fewer bodies, faster broadphase). Boxes are centred consistently with
/// the draw convention (Y-UP, row 0 = TOP): a run x0..x1 of row y sits at world
/// centre ((x0+x1+1)/2·ts, (H−y−0.5)·ts) with half extents (runLen/2·ts, ts/2).
///
/// v1 limitation: <see cref="PhysicsWorld2D"/> has no per-body removal, so
/// <see cref="Clear"/> only drops this object's bookkeeping — the static bodies
/// REMAIN in the physics world until it is disposed. Rebuild changed maps into a
/// fresh <see cref="PhysicsWorld2D"/> (documented in ARCHITECTURE.md).
/// </summary>
public sealed class TileMapCollision
{
    readonly PhysicsWorld2D _physics;
    readonly TileMap _map;
    readonly Func<int, bool> _isSolidTile;
    readonly List<Body2DHandle> _bodies = [];

    /// <summary>
    /// <paramref name="isSolidTile"/> is called with a tile INDEX (≥ 0) and returns
    /// whether it blocks movement; empty cells (-1) never reach it and never collide.
    /// </summary>
    public TileMapCollision(PhysicsWorld2D physics, TileMap map, Func<int, bool> isSolidTile)
    {
        _physics = physics ?? throw new ArgumentNullException(nameof(physics));
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _isSolidTile = isSolidTile ?? throw new ArgumentNullException(nameof(isSolidTile));
    }

    /// <summary>Static bodies created so far.</summary>
    public int BodyCount => _bodies.Count;

    /// <summary>The static bodies created by <see cref="BuildStatic"/>, in creation order.</summary>
    public IReadOnlyList<Body2DHandle> Bodies => _bodies;

    /// <summary>
    /// Builds static boxes for every solid run on <paramref name="layer"/> and returns
    /// the body count created by THIS call (runs already built are not deduplicated —
    /// call once per layer, then <see cref="Clear"/> + rebuild on map changes).
    /// </summary>
    public int BuildStatic(int layer)
    {
        if (layer < 0 || layer >= _map.LayerCount)
            throw new ArgumentOutOfRangeException(nameof(layer), layer, $"Layer must be in [0, {_map.LayerCount}).");

        var ts = _map.TileSizePx;
        var created = 0;

        for (var y = 0; y < _map.Height; y++)
        {
            var x = 0;
            while (x < _map.Width)
            {
                var tile = _map.GetTile(layer, x, y);
                if (tile < 0 || !_isSolidTile(tile))
                {
                    x++;
                    continue;
                }

                // Grow the run: contiguous solid tiles on the same row.
                var x0 = x;
                while (x < _map.Width)
                {
                    var t = _map.GetTile(layer, x, y);
                    if (t < 0 || !_isSolidTile(t))
                        break;
                    x++;
                }
                var x1 = x - 1;

                var runLength = x1 - x0 + 1;
                var centre = new float2((x0 + x1 + 1) * 0.5f * ts, (_map.Height - y - 0.5f) * ts);
                var half = new float2(runLength * 0.5f * ts, ts * 0.5f);
                _bodies.Add(_physics.AddStaticBox(centre, half));
                created++;
            }
        }

        return created;
    }

    /// <summary>
    /// Drops this object's bookkeeping. The static bodies themselves persist in the
    /// <see cref="PhysicsWorld2D"/> (v1 has no per-body removal) — see the class docs.
    /// </summary>
    public void Clear() => _bodies.Clear();
}
