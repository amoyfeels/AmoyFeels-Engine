using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;

namespace AmoyFeels.Render;

/// <summary>
/// A GPU render target: an offscreen colour image that samples like any
/// <see cref="Texture2D"/> (it IS one), plus a private depth buffer, drawn into through
/// <see cref="Renderer.BeginTarget"/>/<see cref="Renderer.EndTarget"/> and read back
/// through <see cref="Renderer.Readback"/>.
///
/// Ownership: render targets are created through <see cref="Renderer.CreateRenderTarget"/>
/// and are destroyed by the owning <see cref="Renderer"/> at its disposal (or earlier via
/// the post-FX chain's resize) — a target must not outlive its renderer.
///
/// Format: the colour image uses the swapchain's format, so every pipeline the renderer
/// owns binds inside a target block exactly as it does on screen. <see cref="Renderer.Readback"/>
/// returns pixels as logically-ordered RGBA8 regardless of that underlying format.
///
/// Layout bookkeeping: <see cref="CurrentLayout"/> tracks the colour image across the
/// BeginTarget/EndTarget/Readback round-trips so every barrier transition is exact.
/// </summary>
public sealed class RenderTarget2D : Texture2D
{
    /// <summary>Depth attachment (D32SFloat) — private scratch, reset on every BeginTarget.</summary>
    internal VkImage DepthImage;

    internal VmaAllocation DepthAllocation = default!;
    internal VkImageView DepthView;

    /// <summary>The colour image's current layout (Undefined until the first BeginTarget).</summary>
    internal VkImageLayout CurrentLayout = VkImageLayout.Undefined;

    /// <summary>Colour format — matches the swapchain; Readback swizzles BGRA to RGBA.</summary>
    internal VkFormat Format;

    internal RenderTarget2D(int width, int height, VkFormat format)
        : base(width, height)
    {
        Format = format;
    }
}
