using AmoyFeels.Render;
using AmoyFeels.Text;
using AmoyFeels.Numerics;

namespace AmoyFeels.UI;

/// <summary>
/// The production <see cref="IUiDraw"/> backend: draws UI through
/// <see cref="AmoyFeels.Render.Renderer"/> 2D sprites. Requires an open 2D frame
/// (<c>renderer.BeginFrame(...)</c> … <c>renderer.Begin2D(camera)</c> … widgets …
/// <c>renderer.End2D()</c> / <c>renderer.EndFrame()</c>) — the caller owns the frame.
///
/// Creates two textures up front (a 1×1 white pixel for solid quads and the font atlas
/// for text) through the renderer, so the renderer owns their lifetime.
/// </summary>
public sealed class RendererUiDraw : IUiDraw
{
    readonly Renderer _renderer;
    readonly FontAtlas _font;
    readonly Texture2D _white;
    readonly Texture2D _fontTexture;

    public RendererUiDraw(Renderer renderer, FontAtlas font)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(font);
        _renderer = renderer;
        _font = font;
        _white = renderer.CreateTexture2D(1, 1, [255, 255, 255, 255]);
        _fontTexture = renderer.CreateTexture2D(font.Width, font.Height, font.Rgba);
        renderer.SetFilter(_fontTexture, TextureFilter.Linear);
    }

    /// <inheritdoc />
    public void Quad(float2 position, float2 size, float4 color) =>
        _renderer.DrawSprite(_white, new Sprite2D { Position = position, Size = size, Color = color });

    /// <inheritdoc />
    public void Text(string text, float2 topLeft, float maxWidth, float4 color)
    {
        var layout = TextLayout.Layout(_font, text, new float2(0, 0), maxWidth, color);
        foreach (var q in layout.Quads)
        {
            // TextLayout is +Y-DOWN (rows descend); the world is Y-UP — convert the anchor
            // only, leave the glyph UVs unflipped (same as the demo scenes).
            _renderer.DrawSprite(_fontTexture, new Sprite2D
            {
                Position = new float2(topLeft.X + q.Position.X, topLeft.Y - q.Position.Y),
                Size = q.Size,
                Color = q.Color,
                UvMin = q.UvMin,
                UvMax = q.UvMax,
            });
        }
    }

    /// <inheritdoc />
    public void Textured(Texture2D texture, float2 position, float2 size, float4 color, float2 uvMin, float2 uvMax) =>
        _renderer.DrawSprite(texture, new Sprite2D
        {
            Position = position,
            Size = size,
            Color = color,
            UvMin = uvMin,
            UvMax = uvMax,
        });

    /// <inheritdoc />
    public float2 MeasureText(string text, float maxWidth) =>
        TextLayout.Layout(_font, text, new float2(0, 0), maxWidth, new float4(1, 1, 1, 1)).Size;
}
