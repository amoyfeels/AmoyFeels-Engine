
using AmoyFeels;
namespace AmoyFeels;

/// <summary>How a texture is sampled. See <see cref="Renderer.SetFilter"/>.</summary>
public enum TextureFilter
{
    /// <summary>Blocky nearest-neighbor sampling — crisp pixel art.</summary>
    Nearest,

    /// <summary>Smooth bilinear sampling — painted/high-resolution art. Default for new textures.</summary>
    Linear,
}

/// <summary>
/// How a sprite's colours combine with what is already on screen. Each mode is its own
/// Vulkan pipeline state — runs of sprites batch only within one mode (see the batcher docs).
/// <see cref="Alpha"/> is the default and the historical behaviour.
/// </summary>
public enum BlendMode
{
    /// <summary>Straight alpha: src·α + dst·(1−α), Porter-Duff alpha channel. The default.</summary>
    Alpha,

    /// <summary>Additive glow: src·α + dst. Fire, light, sparkles over dark backgrounds.</summary>
    Additive,

    /// <summary>Multiply: src·dst + dst·(1−α). Shadows, tinting, darkening what is below.</summary>
    Multiply,

    /// <summary>Premultiplied alpha: src + dst·(1−α). Avoids dark fringes on bilinear/render-target compositing.</summary>
    PremultipliedAlpha,

    /// <summary>Erase (DestinationOut): dst·(1−src.α). Punches holes in darkness/fog-of-war render targets.</summary>
    Erase,
}

/// <summary>
/// One 2D sprite, drawn through <see cref="Renderer.DrawSprite"/> between
/// <see cref="Renderer.Begin2D"/> and <see cref="Renderer.End2D"/>.
///
/// World convention is Y-UP (Box2D-friendly); the renderer converts to screen space
/// internally. <see cref="Origin"/> is a normalised pivot inside the sprite rectangle:
/// (0,0) = top-left, (1,1) = bottom-right — the point that <see cref="Position"/> places.
/// <see cref="Rotation"/> is in radians, clockwise on screen, around <see cref="Origin"/>.
///
/// Defaults are a zeroed struct: set <see cref="Size"/>, <see cref="Color"/> (white =
/// (1,1,1,1)) and either <see cref="UvMax"/> = (1,1) or both UVs equal —
/// <see cref="UvMin"/> == <see cref="UvMax"/> means "sample the whole texture".
/// </summary>
public struct Sprite2D
{
    /// <summary>World position (Y-up) of the sprite's <see cref="Origin"/> point.</summary>
    public float2 Position;

    /// <summary>World-space size of the sprite rectangle.</summary>
    public float2 Size;

    /// <summary>Per-sprite tint multiplied with the sampled texel (straight alpha).</summary>
    public float4 Color;

    /// <summary>Top-left UV of the sampled region.</summary>
    public float2 UvMin;

    /// <summary>Bottom-right UV of the sampled region. Equal to <see cref="UvMin"/> = whole texture.</summary>
    public float2 UvMax;

    /// <summary>Normalised pivot: (0,0) top-left … (1,1) bottom-right. (0.5,0.5) = centre.</summary>
    public float2 Origin;

    /// <summary>Rotation in radians around <see cref="Origin"/>, clockwise on screen.</summary>
    public float Rotation;

    /// <summary>Draw layer: sprites are drawn with ascending <see cref="Layer"/>, call order within a layer.</summary>
    public int Layer;

    /// <summary>Mirrors the sprite horizontally (swaps the U range).</summary>
    public bool FlipX;

    /// <summary>Mirrors the sprite vertically (swaps the V range).</summary>
    public bool FlipY;

    /// <summary>Blend mode for this sprite (default <see cref="BlendMode.Alpha"/>). Ignored when a <see cref="Material2D"/> is bound — the material carries its own blend mode.</summary>
    public BlendMode Blend;

    /// <summary>White-out effect amount, 0 (off, default) to 1 (fully white). Applied after tinting.</summary>
    public float Flash;

    /// <summary>Greyscale amount, 0 (off, default) to 1 (fully desaturated). Applied before <see cref="Flash"/>.</summary>
    public float Desaturate;
}
