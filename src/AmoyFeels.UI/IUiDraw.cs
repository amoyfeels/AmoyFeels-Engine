using AmoyFeels.Render;
using Brutal.Numerics;

namespace AmoyFeels.UI;

/// <summary>
/// Drawing seam for <see cref="UiContext"/>. Widgets never touch the GPU directly — they
/// emit quads, text and textured quads through this interface, so menus can be driven and
/// unit-tested headlessly with a fake backend (see <c>engine/smoke/UISmoke.cs</c>).
///
/// The production implementation is <see cref="RendererUiDraw"/> (batched sprites on the
/// AmoyFeels.Render 2D path). Implement it yourself to draw UI into a different surface
/// or to count draws in tests.
///
/// Conventions (matching the 2D renderer): world units, Y-UP; <c>position</c> anchors are
/// the TOP-LEFT of the quad/text block; text grows downward and to the right from its
/// anchor. All colours are straight-alpha RGBA (0..1).
/// </summary>
public interface IUiDraw
{
    /// <summary>Draws a solid rectangle whose top-left corner is at <paramref name="position"/>.</summary>
    void Quad(float2 position, float2 size, float4 color);

    /// <summary>
    /// Draws text with its top-left at <paramref name="topLeft"/>, word-wrapped to
    /// <paramref name="maxWidth"/> (0 or less = no wrap). Returns nothing — use
    /// <see cref="MeasureText"/> when a layout size is needed.
    /// </summary>
    void Text(string text, float2 topLeft, float maxWidth, float4 color);

    /// <summary>
    /// Draws a textured rectangle. UV semantics match <see cref="Sprite2D"/>:
    /// <paramref name="uvMin"/> == <paramref name="uvMax"/> samples the whole texture.
    /// </summary>
    void Textured(Texture2D texture, float2 position, float2 size, float4 color, float2 uvMin, float2 uvMax);

    /// <summary>Measures <see cref="Text"/> with the same wrapping rules; returns the block size.</summary>
    float2 MeasureText(string text, float maxWidth);
}
