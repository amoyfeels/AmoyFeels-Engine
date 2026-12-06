using AmoyFeels.Numerics;

namespace AmoyFeels.Animate;

/// <summary>
/// One frame of a flipbook: the UV region to sample and how long it is shown.
///
/// UV convention matches the renderer's <c>Sprite2D</c> pass-through exactly
/// (verified against Renderer2D.Draw.cs: uv0 = UvMin goes to the sprite's TOP-LEFT
/// vertex, uv1 = UvMax to the bottom-right): <see cref="UvMin"/> is the frame's
/// top-left corner in normalised texture coordinates, so v = 0 is the TOP of the
/// texture image — row 0 of a <see cref="SpriteSheet"/> — and v grows downward.
/// </summary>
public struct AnimationFrame
{
    /// <summary>Top-left UV of the frame region (v = 0 = top of the texture).</summary>
    public float2 UvMin;

    /// <summary>Bottom-right UV of the frame region.</summary>
    public float2 UvMax;

    /// <summary>
    /// How long this frame is shown, in seconds. Must be positive inside an
    /// <see cref="AnimationClip"/>; a zero duration is filled with the clip's
    /// default frame duration (see the AnimationClip constructor).
    /// </summary>
    public float Duration;
}
