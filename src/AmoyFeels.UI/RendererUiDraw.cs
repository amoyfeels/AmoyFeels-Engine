namespace AmoyFeels.UI;

/// <summary>
/// The production <see cref="IUiDraw"/> backend: draws UI through
/// <see cref="AmoyFeels.Renderer"/> 2D sprites. Requires an open 2D frame
/// (<c>renderer.BeginFrame(...)</c> … <c>renderer.Begin2D(camera)</c> … widgets …
/// <c>renderer.End2D()</c> / <c>renderer.EndFrame()</c>) — the caller owns the frame.
///
/// Text renders through <see cref="SdfFont"/>: signed-distance-field glyphs (crisp at any
/// zoom) with a color-emoji fallback chain. New glyphs bake on demand and upload at the
/// renderer's next BeginFrame.
/// </summary>
public sealed class RendererUiDraw : IUiDraw
{
    readonly Renderer _renderer;
    readonly SdfFont _font;
    readonly Texture2D _white;

    public RendererUiDraw(Renderer renderer, SdfFont font)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(font);
        _renderer = renderer;
        _font = font;
        _white = renderer.CreateTexture2D(1, 1, [255, 255, 255, 255]);
    }

    /// <inheritdoc />
    public void Quad(float2 position, float2 size, float4 color) =>
        _renderer.DrawSprite(_white, new Sprite2D { Position = position, Size = size, Color = color });

    /// <inheritdoc />
    public void Text(string text, float2 topLeft, float maxWidth, float4 color) =>
        _font.DrawText(text, topLeft, maxWidth, color);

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
    public float2 MeasureText(string text, float maxWidth) => _font.MeasureText(text, maxWidth);
}
