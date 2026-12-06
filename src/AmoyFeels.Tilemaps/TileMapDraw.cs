using AmoyFeels.Numerics;
using AmoyFeels.Render;

namespace AmoyFeels.Tilemaps;

/// <summary>
/// Draws a <see cref="TileMap"/> layer through the sprite batcher.
///
/// World convention (see <see cref="TileMap"/>): Y-UP, row 0 = TOP of the map —
/// tile (x, y) occupies world X ∈ [x·ts, (x+1)·ts] and Y ∈ [(H−1−y)·ts, (H−y)·ts],
/// drawn as a sprite whose top-left anchor sits at (x·ts, (H−y)·ts).
/// </summary>
public static class TileMapDraw
{
    /// <summary>
    /// Computes the inclusive tile range [x0..x1] × [y0..y1] that can touch the
    /// camera's visible world area, with a one-tile tolerance margin on every side
    /// (absorbs float rounding and the pixel-perfect zoom rounding the renderer does).
    /// Returns false and clamped-empty ranges (x1 &lt; x0) when nothing can be visible.
    /// Pure maths — no GPU — so tests can verify culling directly.
    /// </summary>
    public static bool VisibleRange(
        OrthoCamera2D camera, TileMap map, out int x0, out int y0, out int x1, out int y1)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(map);

        var zoom = camera.PixelPerfect ? MathF.Max(1, MathF.Round(camera.Zoom)) : camera.Zoom;
        if (zoom <= 0)
            throw new ArgumentException("Camera zoom must be positive.", nameof(camera));

        var halfW = camera.ViewSize.X / (2f * zoom);
        var halfH = camera.ViewSize.Y / (2f * zoom);
        var ts = map.TileSizePx;

        // Visible world bounds (Y-up).
        var minX = camera.Position.X - halfW;
        var maxX = camera.Position.X + halfW;
        var minY = camera.Position.Y - halfH;
        var maxY = camera.Position.Y + halfH;

        // Tiles: x runs left→right in world X; rows flip through the Y-up map height.
        var rawX0 = (int)MathF.Floor(minX / ts) - 1;
        var rawX1 = (int)MathF.Floor(maxX / ts) + 1;
        var rawY0 = (int)MathF.Floor((map.Height * ts - maxY) / ts) - 1;
        var rawY1 = (int)MathF.Floor((map.Height * ts - minY) / ts) + 1;

        // Fully off-map must report EMPTY *before* clamping (clamping two outside
        // ranges can collide inside the map and fake visibility).
        if (rawX1 < 0 || rawX0 > map.Width - 1 || rawY1 < 0 || rawY0 > map.Height - 1)
        {
            x0 = y0 = 0;
            x1 = y1 = -1;
            return false;
        }

        x0 = Math.Clamp(rawX0, 0, map.Width - 1);
        y0 = Math.Clamp(rawY0, 0, map.Height - 1);
        x1 = Math.Clamp(rawX1, 0, map.Width - 1);
        y1 = Math.Clamp(rawY1, 0, map.Height - 1);
        return x0 <= x1 && y0 <= y1;
    }

    /// <summary>
    /// Queues one sprite per non-empty tile of <paramref name="layer"/> that intersects
    /// the camera view (see <see cref="VisibleRange"/>). Call inside the renderer's
    /// Begin2D/End2D pass — the camera passed here is used for culling only, and should
    /// be the one the pass was opened with. Tile indices outside the set's
    /// <see cref="TileSet.TileCount"/> are skipped (drawn as empty).
    /// </summary>
    public static void Draw(
        Renderer renderer, TileMap map, TileSet set, OrthoCamera2D camera, int layer, int drawLayer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(camera);
        if (set.Texture is null)
            throw new ArgumentException("TileSet has no texture (headless size-only set) — cannot draw.", nameof(set));
        if (layer < 0 || layer >= map.LayerCount)
            throw new ArgumentOutOfRangeException(nameof(layer), layer, $"Layer must be in [0, {map.LayerCount}).");

        if (!VisibleRange(camera, map, out var x0, out var y0, out var x1, out var y1))
            return;

        var ts = map.TileSizePx;
        var size = new float2(ts, ts);
        var white = new float4(1, 1, 1, 1);

        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var tile = map.GetTile(layer, x, y);
                if (tile < 0 || tile >= set.TileCount)
                    continue;

                var (uvMin, uvMax) = set.UvFor(tile);
                renderer.DrawSprite(set.Texture, new Sprite2D
                {
                    Position = new float2(x * ts, (map.Height - y) * ts),
                    Size = size,
                    Color = white,
                    UvMin = uvMin,
                    UvMax = uvMax,
                    Origin = new float2(0, 0),
                    Layer = drawLayer,
                });
            }
        }
    }
}
