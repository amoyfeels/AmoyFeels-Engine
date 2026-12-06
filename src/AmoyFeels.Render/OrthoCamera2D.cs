using AmoyFeels.Numerics;

namespace AmoyFeels.Render;

/// <summary>
/// 2D camera for the sprite path (<see cref="Renderer.Begin2D"/>). The world is Y-UP;
/// sprites are placed in world units and the camera decides the visible window.
///
/// The visible world area is <see cref="ViewSize"/> divided by <see cref="Zoom"/>, centred
/// on <see cref="Position"/>, mapped onto the whole window — keep <see cref="ViewSize"/>'s
/// aspect equal to the window's aspect to avoid stretching. Common setups:
/// pixel art with a virtual resolution (ViewSize = (480, 270), PixelPerfect = true) or a
/// resolution-independent scene (ViewSize = (16, 9), PixelPerfect = false).
/// </summary>
public sealed class OrthoCamera2D
{
    /// <summary>World-space centre of the view (Y-up).</summary>
    public float2 Position;

    /// <summary>Zoom factor: 1 shows the whole <see cref="ViewSize"/>; 2 shows half of it (2× magnification).</summary>
    public float Zoom = 1;

    /// <summary>
    /// Pixel-perfect mode for crisp pixel art. Exact rule: <see cref="Zoom"/> is rounded to
    /// the nearest integer (minimum 1) before computing the world-to-screen scale, and each
    /// sprite's screen-space origin (its <see cref="Sprite2D.Position"/>) is rounded to the
    /// nearest whole screen pixel. Sprite sizes stay fractional so nothing jitters while moving.
    /// </summary>
    public bool PixelPerfect;

    /// <summary>The world area (Y-up, world units) visible at <see cref="Zoom"/> = 1.</summary>
    public float2 ViewSize = new(16, 9);

    /// <summary>
    /// The zoom the renderer actually draws with: <see cref="PixelPerfect"/> rounds
    /// <see cref="Zoom"/> to the nearest whole number (minimum 1) first.
    /// <see cref="WorldToScreen"/> and <see cref="ScreenToWorld"/> use it too, so they match
    /// the drawn image exactly.
    /// </summary>
    public float EffectiveZoom => PixelPerfect ? MathF.Max(1, MathF.Round(Zoom)) : Zoom;

    /// <summary>
    /// Maps a world point (Y-up) to screen pixels (Y-down, y = 0 at the top of the render
    /// area). <paramref name="windowSize"/> is the render area in pixels: the window normally,
    /// the render target between <see cref="Renderer.BeginTarget"/> and
    /// <see cref="Renderer.EndTarget"/>. Exact inverse of <see cref="ScreenToWorld"/>.
    ///
    /// Pixel-perfect drawing snaps each sprite's anchor to whole screen pixels ON TOP of this
    /// mapping, so a drawn sprite can sit up to half a screen pixel off its world position.
    /// When picking pixel-perfect art, allow a tolerance of half a screen pixel
    /// (0.5 * ViewSize / (windowSize * EffectiveZoom) world units) — the transform itself
    /// never rounds.
    /// </summary>
    public float2 WorldToScreen(float2 world, float2 windowSize)
    {
        ValidateMapping(windowSize);
        var scaleX = windowSize.X * EffectiveZoom / ViewSize.X;
        var scaleY = windowSize.Y * EffectiveZoom / ViewSize.Y;
        return new float2(
            (world.X - Position.X) * scaleX + windowSize.X * 0.5f,
            windowSize.Y * 0.5f - (world.Y - Position.Y) * scaleY);
    }

    /// <summary>
    /// Maps a screen point (Y-down pixels of the render area) back to world space (Y-up).
    /// Exact inverse of <see cref="WorldToScreen"/> under the same
    /// <paramref name="windowSize"/> rules. Typical use: turn a mouse position into a world
    /// position for <see cref="Pick2D"/>.
    /// </summary>
    public float2 ScreenToWorld(float2 screen, float2 windowSize)
    {
        ValidateMapping(windowSize);
        var scaleX = windowSize.X * EffectiveZoom / ViewSize.X;
        var scaleY = windowSize.Y * EffectiveZoom / ViewSize.Y;
        return new float2(
            (screen.X - windowSize.X * 0.5f) / scaleX + Position.X,
            Position.Y + (windowSize.Y * 0.5f - screen.Y) / scaleY);
    }

    private void ValidateMapping(float2 windowSize)
    {
        if (windowSize.X <= 0 || windowSize.Y <= 0)
            throw new ArgumentException("windowSize must be positive.", nameof(windowSize));
        if (ViewSize.X <= 0 || ViewSize.Y <= 0)
            throw new InvalidOperationException("OrthoCamera2D.ViewSize must be positive.");
        if (EffectiveZoom <= 0)
            throw new InvalidOperationException("OrthoCamera2D.Zoom must be positive.");
    }
}
