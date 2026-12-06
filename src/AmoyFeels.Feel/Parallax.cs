using AmoyFeels.Render;
using AmoyFeels.Numerics;

namespace AmoyFeels.Feel;

/// <summary>
/// One parallax background layer: a texture that scrolls at a fraction of camera speed.
/// Position it with <see cref="Offset"/> and draw it with <see cref="Parallax.DrawLayer"/>.
/// </summary>
public sealed class ParallaxLayer
{
    /// <summary>Layer texture (ownership stays with the <see cref="Renderer"/> that created it).</summary>
    public required Texture2D Texture;

    /// <summary>
    /// How much the layer follows the camera, per axis: 0 = fixed on screen (backgrounds),
    /// 1 = moves exactly with the camera (behaves like world geometry). Values between give
    /// the classic depth effect. Units are ratios of camera translation.
    /// </summary>
    public float2 ScrollFactor;

    /// <summary>World-space offset of the layer's anchor (applied after the scroll factor).</summary>
    public float2 Offset;

    /// <summary>Tint multiplied with the texture. Default white.</summary>
    public float4 Tint = new(1, 1, 1, 1);

    /// <summary>Sprite draw layer (ascending order, per <see cref="Sprite2D.Layer"/>).</summary>
    public int DrawLayer;

    /// <summary>Repeat the texture horizontally to cover the view as the camera moves.</summary>
    public bool RepeatX;
}

/// <summary>
/// Draws <see cref="ParallaxLayer"/>s through the 2D sprite path.
///
/// Placement math (world Y-up): a tile's world centre is
/// <c>camera.Position × (1 − ScrollFactor) + Offset + (tileIndex × tileWidth, 0)</c>.
/// With ScrollFactor = 0 that keeps a constant offset from the camera (screen-fixed);
/// with ScrollFactor = 1 the centre is just <c>Offset</c> (world-fixed). Vertical placement
/// uses the same formula without tiling.
///
/// Sizing: with <see cref="ParallaxLayer.RepeatX"/> each tile covers the view height and
/// keeps the texture's aspect (tileWidth = viewHeight × width/height), and the tiles
/// covering the current view window are drawn with whole-texture UVs each. Without it a
/// single sprite covers the whole view (stretched — fine for skies and gradients).
/// </summary>
public static class Parallax
{
    /// <summary>Draws one layer for the current camera. Call inside Begin2D…End2D.</summary>
    /// <param name="renderer">The 2D renderer.</param>
    /// <param name="camera">Camera providing position, zoom and pixel-perfect snapping.</param>
    /// <param name="layer">The layer to draw.</param>
    /// <param name="viewSizeWorld">Visible world area (typically OrthoCamera2D.ViewSize / Zoom).</param>
    public static void DrawLayer(Renderer renderer, OrthoCamera2D camera, ParallaxLayer layer, float2 viewSizeWorld)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(layer);
        if (viewSizeWorld.X <= 0 || viewSizeWorld.Y <= 0)
            throw new ArgumentException("viewSizeWorld must be positive.", nameof(viewSizeWorld));

        if (!layer.RepeatX)
        {
            renderer.DrawSprite(layer.Texture, new Sprite2D
            {
                Position = ComputeTileCenter(camera, layer.ScrollFactor, layer.Offset, 0, 0),
                Size = viewSizeWorld,
                Color = layer.Tint,
                Origin = new float2(0.5f, 0.5f),
                Layer = layer.DrawLayer,
            });
            return;
        }

        var tileHeight = viewSizeWorld.Y;
        var aspect = layer.Texture.Height > 0 ? layer.Texture.Width / (float)layer.Texture.Height : 1f;
        var tileWidth = tileHeight * aspect;

        ComputeTileRange(camera, layer.ScrollFactor, layer.Offset, tileWidth, out var first, out var last);
        for (var k = first; k <= last; k++)
        {
            renderer.DrawSprite(layer.Texture, new Sprite2D
            {
                Position = ComputeTileCenter(camera, layer.ScrollFactor, layer.Offset, k, tileWidth),
                Size = new float2(tileWidth, tileHeight),
                Color = layer.Tint,
                Origin = new float2(0.5f, 0.5f),
                Layer = layer.DrawLayer,
            });
        }
    }

    /// <summary>
    /// World centre of tile <paramref name="tileIndex"/> (the testable placement seam;
    /// index 0 = the anchor tile, negative and positive indices tile left/right).
    /// </summary>
    public static float2 ComputeTileCenter(
        OrthoCamera2D camera, float2 scrollFactor, float2 offset, int tileIndex, float tileWidth) =>
        new(
            camera.Position.X * (1f - scrollFactor.X) + offset.X + tileIndex * tileWidth,
            camera.Position.Y * (1f - scrollFactor.Y) + offset.Y);

    /// <summary>
    /// The inclusive tile index range whose tiles intersect the current view window
    /// horizontally (the testable coverage seam). With tileWidth ≤ 0 the range is 0..0.
    /// </summary>
    public static void ComputeTileRange(
        OrthoCamera2D camera, float2 scrollFactor, float2 offset, float tileWidth, out int first, out int last)
    {
        if (tileWidth <= 0)
        {
            first = 0;
            last = 0;
            return;
        }

        var zoom = camera.PixelPerfect ? MathF.Max(1, MathF.Round(camera.Zoom)) : camera.Zoom;
        if (zoom <= 0)
            throw new ArgumentException("Camera Zoom must be positive.", nameof(camera));

        var halfView = camera.ViewSize.X / zoom * 0.5f;
        var viewLeft = camera.Position.X - halfView;
        var viewRight = camera.Position.X + halfView;
        var baseX = camera.Position.X * (1f - scrollFactor.X) + offset.X;

        // Tile k spans centre ± tileWidth/2; solve for the first/last intersecting k.
        first = (int)MathF.Ceiling((viewLeft - baseX) / tileWidth - 0.5f);
        last = (int)MathF.Floor((viewRight - baseX) / tileWidth + 0.5f);
    }
}
