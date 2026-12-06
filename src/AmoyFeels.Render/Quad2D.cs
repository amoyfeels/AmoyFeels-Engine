using AmoyFeels.Numerics;

namespace AmoyFeels.Render;

/// <summary>
/// One arbitrary world-space quad (four corners, Y-up), drawn through
/// <see cref="Renderer.DrawQuad"/> between <see cref="Renderer.Begin2D"/> and
/// <see cref="Renderer.End2D"/> — the free-form companion to <see cref="Sprite2D"/>'s
/// position/size/rotation rectangle.
///
/// Corners are given in perimeter order around the convex quad, matching
/// <see cref="Sprite2D"/>'s rectangle: <see cref="TopLeft"/>, <see cref="TopRight"/>,
/// <see cref="BottomRight"/>, <see cref="BottomLeft"/> (Y-up, so TopLeft has the larger Y).
/// The quad is drawn as the triangle pair (TopLeft, TopRight, BottomLeft) and
/// (BottomLeft, TopRight, BottomRight), so a TRIANGLE is a quad with
/// <see cref="BottomRight"/> == <see cref="BottomLeft"/> (the second triangle then has zero
/// area), which is how <see cref="ShapeBatch"/> fans circles and polygons without alpha
/// overlaps.
///
/// The whole of the bound texture is sampled (shapes bind a 1×1 white texel and paint
/// with <see cref="Color"/>). Quads share the sprite batch: same layer sorting, same
/// per-<see cref="BlendMode"/> batching.
/// </summary>
public struct Quad2D
{
    /// <summary>World-space top-left corner (Y-up).</summary>
    public float2 TopLeft;

    /// <summary>World-space top-right corner (Y-up).</summary>
    public float2 TopRight;

    /// <summary>World-space bottom-right corner (Y-up).</summary>
    public float2 BottomRight;

    /// <summary>World-space bottom-left corner (Y-up).</summary>
    public float2 BottomLeft;

    /// <summary>Per-quad tint multiplied with the sampled texel (straight alpha).</summary>
    public float4 Color;

    /// <summary>Draw layer: quads draw with ascending <see cref="Layer"/>, call order within a layer.</summary>
    public int Layer;

    /// <summary>Blend mode (default <see cref="BlendMode.Alpha"/>).</summary>
    public BlendMode Blend;
}
