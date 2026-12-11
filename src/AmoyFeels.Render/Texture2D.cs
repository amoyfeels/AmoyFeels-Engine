using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// How the 2D sprite path addresses UVs outside 0..1 — the Vulkan sampler address modes.
/// </summary>
public enum TextureWrap
{
    /// <summary>Clamp to the edge texel — the atlas-safe default (a sub-rect never bleeds into the opposite edge).</summary>
    ClampToEdge,

    /// <summary>Tile the texture — scrolling backgrounds, procedural surfaces.</summary>
    Repeat,

    /// <summary>Tile mirrored at every edge seam.</summary>
    Mirror,
}

/// <summary>
/// A GPU texture (RGBA8, sampled through a combined image sampler at set 0, binding 0).
///
/// Ownership: textures are created through <see cref="Renderer.CreateTexture2D" /> and are
/// destroyed by the owning <see cref="Renderer"/> at its disposal — a texture must not
/// outlive its renderer. Creation uploads through a staging buffer and leaves the image in
/// <see cref="VkImageLayout.ShaderReadOnlyOptimal"/>.
///
/// Not sealed: <see cref="RenderTarget2D"/> extends this with an offscreen colour image
/// (same sampling path, plus a depth attachment and layout bookkeeping).
///
/// The textured pipeline derives UVs from the vertex data when the mesh has them, and falls
/// back to a planar XZ mapping of the local position otherwise (fine for ground planes;
/// give real UVs to meshes that need proper texturing).
/// </summary>
public class Texture2D
{
    internal VkImage Image;
    internal VmaAllocation Allocation = default!;
    internal VkImageView View;
    internal VkDescriptorSet Set;
    internal DescriptorPoolEx? DescriptorPool;

    /// <summary>
    /// 2D sprite-path descriptor sets — one per (filter, wrap) pair, all preallocated at
    /// creation so <see cref="Renderer.SetFilter"/>/<see cref="Renderer.SetWrap"/> are free
    /// state changes with zero draw-time allocation. Index: (int)Wrap * 2 + (Filter == Nearest ? 1 : 0).
    /// </summary>
    internal readonly VkDescriptorSet[] Sets2D = new VkDescriptorSet[6];

    /// <summary>Width in texels.</summary>
    public int Width { get; internal set; }

    /// <summary>Height in texels.</summary>
    public int Height { get; internal set; }

    /// <summary>Sampling filter for the 2D sprite path (<see cref="Renderer.SetFilter"/>). Default <see cref="TextureFilter.Linear"/>.</summary>
    public TextureFilter Filter { get; internal set; } = TextureFilter.Linear;

    /// <summary>Address mode for the 2D sprite path (<see cref="Renderer.SetWrap"/>). Default <see cref="TextureWrap.ClampToEdge"/> — atlas-safe.</summary>
    public TextureWrap Wrap { get; internal set; } = TextureWrap.ClampToEdge;

    /// <summary>
    /// True when the texture was created with a full mip chain (the <c>mipmaps</c> flag on
    /// <see cref="Renderer.CreateTexture2D"/>); the sampler then blends levels under
    /// minification. Default false keeps level-0-only sampling — byte-identical to a
    /// non-mipmapped texture, since the view exposes one level.
    /// </summary>
    public bool Mipmaps { get; internal set; }

    internal Texture2D(int width, int height)
    {
        Width = width;
        Height = height;
    }
}
