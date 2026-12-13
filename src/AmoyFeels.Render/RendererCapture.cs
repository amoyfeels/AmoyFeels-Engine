using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// In-game screenshots (partial part of <see cref="Renderer"/>): capture the frame
/// backbuffer to RGBA8 pixels, save PNGs. This is the seam agents use to SEE the game.
///
/// TIMING — <see cref="CaptureFrame"/> is called between BeginFrame/EndFrame (after the
/// last draw) and records its copy into the frame's own command buffer — close block,
/// barrier, copy, barrier, reopen (the same juggling BeginTarget/EndTarget do; blocks
/// never nest). The copy is therefore ordered before the present inside one submission
/// and is perfectly legal; the pixels become valid once the frame is SUBMITTED, i.e.
/// after EndFrame. <see cref="FrameCapture.Pixels"/> waits for the GPU and refuses to
/// run while the frame is still open. One capture in flight at a time — the pooled
/// readback buffer is last-write-wins.
///
/// WHAT IS CAPTURED — everything drawn to the swapchain before the call: scene art and
/// game-world overlays. The ImGui debug HUD draws in EndFrame's own overlay pass and is
/// deliberately NOT part of the screenshot.
///
/// PNG ENCODING lives in AmoyFeels.Packs (<see cref="Png"/>): the renderer hands out
/// bytes, Packs turns them into files — hence the single project reference.
/// </summary>
public sealed partial class Renderer
{
    /// <summary>
    /// Captures the current frame's backbuffer. Call between BeginFrame/EndFrame after
    /// the last draw that should appear; read the pixels after EndFrame via the returned
    /// handle (<see cref="FrameCapture.Pixels"/> / <see cref="FrameCapture.SavePng"/>).
    /// Size = the framebuffer's pixel size (on HiDPI displays this exceeds the window's
    /// logical size).
    /// </summary>
    public FrameCapture CaptureFrame()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("CaptureFrame must be called between BeginFrame and EndFrame.");
        if (_targetOpen is not null) throw new InvalidOperationException("CaptureFrame cannot run inside BeginTarget/EndTarget; call EndTarget first.");
        if (_frameSkipped) throw new InvalidOperationException("CaptureFrame on a skipped frame (the window is minimized).");
        if (!_swapchainCaptureSupported)
        {
            throw new NotSupportedException(
                "This surface does not support transfer reads from swapchain images. " +
                "Render into a RenderTarget2D and use Readback or SaveTargetPng instead.");
        }

        // Close the swapchain block, copy the image out, reopen the block — EndFrame's
        // overlay pass and present transition then find it exactly as EndTarget leaves it.
        _commandBuffer.EndRendering();
        _mainBlockOpen = false;

        var image = _swapchainImages[_imageIndex];
        TransitionImage(
            _commandBuffer,
            image,
            VkImageLayout.ColorAttachmentOptimal,
            VkImageLayout.TransferSrcOptimal,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkPipelineStageFlags.TransferBit,
            VkAccessFlags.ColorAttachmentWriteBit,
            VkAccessFlags.TransferReadBit
        );

        var width = (int)_extent.Width;
        var height = (int)_extent.Height;
        EnsureReadbackCapacity(width * height * 4);
        var region = new VkBufferImageCopy
        {
            ImageSubresource = new VkImageSubresourceLayers
            {
                AspectMask = VkImageAspectFlags.ColorBit,
                MipLevel = 0,
                BaseArrayLayer = 0,
                LayerCount = 1,
            },
            ImageExtent = new VkExtent3D(width, height, 1),
        };
        _commandBuffer.CopyImageToBuffer(image, VkImageLayout.TransferSrcOptimal, _readbackBuffer, [region]);

        TransitionImage(
            _commandBuffer,
            image,
            VkImageLayout.TransferSrcOptimal,
            VkImageLayout.ColorAttachmentOptimal,
            VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkAccessFlags.TransferReadBit,
            VkAccessFlags.ColorAttachmentWriteBit
        );

        ReopenMainBlock();
        return new FrameCapture(this, width, height);
    }

    /// <summary>Saves a render target's contents straight to a PNG — the offscreen
    /// counterpart of <see cref="FrameCapture.SavePng"/>, one call (Readback + Png glue).
    /// Outside an open frame only (Readback submits and waits).</summary>
    public void SaveTargetPng(RenderTarget2D target, string path)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Png.Save(Readback(target), target.Width, target.Height, path);
    }

    /// <summary>True while BeginFrame/EndFrame is open (the FrameCapture readiness guard).</summary>
    internal bool IsFrameOpen => _frameOpen;

    /// <summary>Waits for the GPU, then hands out the pooled readback bytes swizzled to
    /// logical RGBA8. Internal seam for <see cref="FrameCapture"/>.</summary>
    internal byte[] FinishCapture(int byteCount)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        _device.WaitIdle();
        var pixels = SwizzleReadback(_colorFormat, byteCount);
        // Swapchain alpha is undefined (compositors ignore it) — screenshots are opaque by
        // definition, so pin it to 255 or every viewer composites the image onto white.
        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return pixels;
    }

    /// <summary>Grows the pooled readback buffer to <paramref name="byteCount"/> bytes
    /// (host-mapped, kept on the renderer; shared by Readback and CaptureFrame).</summary>
    private unsafe void EnsureReadbackCapacity(int byteCount)
    {
        if (_readbackCapacity >= byteCount)
            return;

        if (_readbackCapacity > 0)
        {
            // A previous frame's capture may still be copying into the old buffer.
            // Never free it until that submission has completed.
            _device.WaitIdle();
            _allocator.DestroyBuffer(_readbackBuffer, _readbackAllocation);
        }
        _allocator.CreateBuffer(
            new VkBufferCreateInfo { Size = new ByteSize64((ulong)byteCount), Usage = VkBufferUsageFlags.TransferDstBit },
            new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            },
            out _readbackBuffer,
            out _readbackAllocation,
            out var info
        );
        _readbackPtr = (byte*)info.PMappedData;
        _readbackCapacity = byteCount;
    }

    /// <summary>Copies the pooled readback bytes out as logically-ordered RGBA8 — swizzled
    /// when the surface stores B first (BGRA surfaces read back RGBA, UNORM and sRGB alike).
    /// CONTRACT: the bytes are what the surface STORES. On a UNORM surface (preferred at init)
    /// that is exactly what the shaders wrote; on an sRGB fallback surface they are the
    /// sRGB-encoded display values (decoding them would make screenshots lie about what is on
    /// screen). Alpha of swapchain captures is pinned opaque by FinishCapture.</summary>
    private unsafe byte[] SwizzleReadback(VkFormat format, int byteCount)
    {
        var pixels = new byte[byteCount];
        var source = new ReadOnlySpan<byte>(_readbackPtr, byteCount);
        if (format == VkFormat.B8G8R8A8UNorm || format == VkFormat.B8G8R8A8SRGB)
        {
            for (var i = 0; i < byteCount; i += 4)
            {
                pixels[i] = source[i + 2];
                pixels[i + 1] = source[i + 1];
                pixels[i + 2] = source[i];
                pixels[i + 3] = source[i + 3];
            }
        }
        else
        {
            source.CopyTo(pixels);
        }

        return pixels;
    }

    /// <summary>Reopens the frame's main (swapchain) block with LoadOp = Load after a
    /// capture or render-target block — everything already drawn to the frame survives,
    /// depth is per-block scratch and resets (see RendererTarget's block model).</summary>
    private unsafe void ReopenMainBlock()
    {
        var hasDefault = _defaultTarget is not null;
        var extent = hasDefault ? new VkExtent2D(_defaultTarget!.Width, _defaultTarget.Height) : _extent;
        var colorView = hasDefault ? _defaultTarget!.View : _swapchainViews[_imageIndex];
        var depthView = hasDefault ? _defaultTarget!.DepthView : _depthView;

        var colorAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = colorView,
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var depthAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = depthView,
            ImageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.DontCare,
            ClearValue = new VkClearValue { DepthStencil = new VkClearDepthStencilValue { Depth = 1.0f, Stencil = 0 } },
        };
        _commandBuffer.BeginRendering(
            new VkRenderingInfo
            {
                RenderArea = new VkRect2D(extent),
                LayerCount = 1,
                ColorAttachmentCount = 1,
                ColorAttachments = &colorAttachment,
                DepthAttachment = &depthAttachment,
            }
        );
        _commandBuffer.SetViewport(0, [new VkViewport { Width = extent.Width, Height = extent.Height, MaxDepth = 1 }]);
        _commandBuffer.SetScissor(0, [new VkRect2D(extent)]);
        ResetScissorState();

        _mainBlockOpen = true;
        _renderWidth = (int)extent.Width;
        _renderHeight = (int)extent.Height;
    }
}

/// <summary>
/// A pending frame capture created by <see cref="Renderer.CaptureFrame"/>: the copy is
/// recorded with the frame, so the pixels are valid after EndFrame (and only then —
/// <see cref="Pixels"/> refuses to run while the frame is still open). Reading twice is
/// free (cached); the underlying bytes live in the renderer's pooled buffer, so start no
/// second capture before reading this one.
/// </summary>
public sealed class FrameCapture
{
    private readonly Renderer _renderer;
    private byte[]? _pixels;

    /// <summary>Captured width in framebuffer pixels.</summary>
    public int Width { get; }

    /// <summary>Captured height in framebuffer pixels.</summary>
    public int Height { get; }

    internal FrameCapture(Renderer renderer, int width, int height)
    {
        _renderer = renderer;
        Width = width;
        Height = height;
    }

    /// <summary>RGBA8 pixels (Width × Height × 4, row-major, row 0 = top, BGRA swizzled
    /// away). Waits for the GPU; call after EndFrame.</summary>
    public byte[] Pixels()
    {
        if (_pixels is not null)
            return _pixels;
        if (_renderer.IsFrameOpen)
            throw new InvalidOperationException("FrameCapture.Pixels must be called after EndFrame — the copy runs in the frame's submission.");
        _pixels = _renderer.FinishCapture(Width * Height * 4);
        return _pixels;
    }

    /// <summary>Saves the capture as a PNG (AmoyFeels.Png), overwriting the path.</summary>
    public void SavePng(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Png.Save(Pixels(), Width, Height, path);
    }
}
