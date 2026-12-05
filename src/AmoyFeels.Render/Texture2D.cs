using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;

namespace AmoyFeels.Render;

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
    internal VkDescriptorSet Set2DLinear;
    internal VkDescriptorSet Set2DNearest;

    /// <summary>Width in texels.</summary>
    public int Width { get; internal set; }

    /// <summary>Height in texels.</summary>
    public int Height { get; internal set; }

    /// <summary>Sampling filter for the 2D sprite path (<see cref="Renderer.SetFilter"/>). Default <see cref="TextureFilter.Linear"/>.</summary>
    public TextureFilter Filter { get; internal set; } = TextureFilter.Linear;

    internal Texture2D(int width, int height)
    {
        Width = width;
        Height = height;
    }
}
