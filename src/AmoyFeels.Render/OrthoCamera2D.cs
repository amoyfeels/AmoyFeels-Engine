using Brutal.Numerics;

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
}
