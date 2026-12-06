namespace AmoyFeels.Render;

/// <summary>
/// Pixel formats the engine exposes to customers (the boundary vocabulary —
/// the underlying Vulkan format is engine plumbing and never appears in a
/// public signature).
/// </summary>
public enum PixelFormat
{
    /// <summary>8-bit RGBA, straight (non-sRGB-encoded) values.</summary>
    Rgba8,

    /// <summary>8-bit BGRA in memory — read back as logical RGBA (the common macOS swapchain).</summary>
    Bgra8,

    /// <summary>8-bit RGBA with sRGB-encoded writes.</summary>
    Rgba8Srgb,

    /// <summary>8-bit BGRA with sRGB-encoded writes.</summary>
    Bgra8Srgb,
}
