using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;

namespace AmoyFeels;

/// <summary>
/// Swapchain lifecycle: creation, rebuild on resize / present-mode change, and vsync
/// (present-mode) control. Part of <see cref="Renderer"/>.
///
/// Rebuild policy: BeginFrame compares the window's framebuffer size against the swapchain
/// extent and rebuilds when they differ (or when a suboptimal/out-of-date acquire or present
/// marked the swapchain dirty). Viewport and scissor are dynamic state, so the pipelines
/// survive rebuilds untouched; the ImGui overlay's resources are extent-independent too
/// (its backend sets its own viewport and reads window size per frame).
///
/// Minimized windows (0×0 framebuffer) skip frames entirely instead of rebuilding.
/// </summary>
public sealed partial class Renderer
{
    private bool _swapchainCaptureSupported;

    /// <summary>True when the surface supports reading swapchain images. When false,
    /// capture through a <see cref="RenderTarget2D"/> and <see cref="Readback"/> instead.</summary>
    public bool CanCaptureFrame => _swapchainCaptureSupported;

    private void CreateSwapchainResources(VkPresentModeKHR presentMode)
    {
        unsafe
        {
            var capabilities = _physicalDevice.GetSurfaceCapabilitiesKHR(_surface);
            var extent = capabilities.CurrentExtent;
            if (extent.Width == -1 && extent.Height == -1)
                extent = new VkExtent2D(
                    Math.Clamp(_window.FramebufferSize.X, capabilities.MinImageExtent.Width, capabilities.MaxImageExtent.Width),
                    Math.Clamp(_window.FramebufferSize.Y, capabilities.MinImageExtent.Height, capabilities.MaxImageExtent.Height)
                );
            _extent = extent;

            var imageCount = Math.Max(capabilities.MinImageCount, 2);
            if (capabilities.MaxImageCount > 0)
                imageCount = Math.Min(imageCount, capabilities.MaxImageCount);

            VkCompositeAlphaFlagsKHR[] alphaModes =
            [
                VkCompositeAlphaFlagsKHR.OpaqueBitKHR,
                VkCompositeAlphaFlagsKHR.PreMultipliedBitKHR,
                VkCompositeAlphaFlagsKHR.PostMultipliedBitKHR,
                VkCompositeAlphaFlagsKHR.InheritBitKHR,
            ];
            var compositeAlpha = alphaModes.First(mode => (capabilities.SupportedCompositeAlpha & mode) != 0);

            var captureUsage = (capabilities.SupportedUsageFlags & VkImageUsageFlags.TransferSrcBit) != 0
                ? VkImageUsageFlags.TransferSrcBit
                : VkImageUsageFlags.None;
            _swapchainCaptureSupported = captureUsage != 0;
            _swapchain = _device.CreateSwapchainKHR(
                new VkSwapchainCreateInfoKHR
                {
                    Surface = _surface,
                    MinImageCount = imageCount,
                    ImageFormat = _surfaceFormat.Format,
                    ImageColorSpace = _surfaceFormat.ColorSpace,
                    ImageExtent = extent,
                    ImageArrayLayers = 1,
                    ImageUsage = VkImageUsageFlags.ColorAttachmentBit | captureUsage,
                    ImageSharingMode = VkSharingMode.Exclusive,
                    PreTransform = capabilities.CurrentTransform,
                    CompositeAlpha = compositeAlpha,
                    PresentMode = presentMode,
                    Clipped = true,
                },
                null
            );
            _presentMode = presentMode;

            _swapchainImages = new VkImage[_device.GetSwapchainImagesKHR_Count(_swapchain)];
            _device.GetSwapchainImagesKHR_Write(_swapchain, _swapchainImages);

            var colorRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.ColorBit,
                LevelCount = 1,
                LayerCount = 1,
            };
            _swapchainViews = new VkImageView[_swapchainImages.Length];
            for (var i = 0; i < _swapchainImages.Length; i++)
            {
                _swapchainViews[i] = _device.CreateImageView(
                    new VkImageViewCreateInfo
                    {
                        Image = _swapchainImages[i],
                        ViewType = VkImageViewType._2D,
                        Format = _surfaceFormat.Format,
                        SubresourceRange = colorRange,
                    },
                    null
                );
            }

            // Depth buffer (contract: depth on). D32 is universally supported as a depth attachment.
            const VkFormat depthFormat = VkFormat.D32SFloat;
            var depthRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.DepthBit,
                LevelCount = 1,
                LayerCount = 1,
            };

            var depthResult = _allocator.CreateImage(
                new VkImageCreateInfo
                {
                    ImageType = VkImageType._2D,
                    Format = depthFormat,
                    Extent = new VkExtent3D(_extent.Width, _extent.Height, 1),
                    MipLevels = 1,
                    ArrayLayers = 1,
                    Samples = VkSampleCountFlags._1Bit,
                    Tiling = VkImageTiling.Optimal,
                    Usage = VkImageUsageFlags.DepthStencilAttachmentBit,
                    SharingMode = VkSharingMode.Exclusive,
                    InitialLayout = VkImageLayout.Undefined,
                },
                new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto },
                out var depthImage,
                out var depthAllocation,
                out _
            );
            if (depthResult != VkResult.Success)
                throw new InvalidOperationException($"VMA failed to create the depth image: {depthResult}");
            _depthImage = depthImage;
            _depthAllocation = depthAllocation;
            _depthView = _device.CreateImageView(
                new VkImageViewCreateInfo
                {
                    Image = _depthImage,
                    ViewType = VkImageViewType._2D,
                    Format = depthFormat,
                    SubresourceRange = depthRange,
                },
                null
            );

            // One render-finished semaphore per swapchain image (image count can change on rebuild).
            _renderFinished = new VkSemaphore[_swapchainImages.Length];
            for (var i = 0; i < _renderFinished.Length; i++)
                _renderFinished[i] = _device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
        }
    }

    private void DestroySwapchainResources()
    {
        foreach (var semaphore in _renderFinished)
            _device.DestroySemaphore(semaphore, null);
        _renderFinished = [];

        _allocator.DestroyImage(_depthImage, _depthAllocation);
        _device.DestroyImageView(_depthView, null);

        foreach (var view in _swapchainViews)
            _device.DestroyImageView(view, null);
        _swapchainViews = [];
        _device.DestroySwapchainKHR(_swapchain, null);
        _swapchain = VkSwapchainKHR.NullHandle;
    }

    /// <summary>Waits for the GPU, then rebuilds the swapchain at the current window size.</summary>
    private void RecreateSwapchain()
    {
        _device.WaitIdle();
        DestroySwapchainResources();
        CreateSwapchainResources(_presentMode);
        _swapchainDirty = false;
    }

    /// <summary>The present mode currently in use.</summary>
    internal VkPresentModeKHR PresentMode => _presentMode;

    /// <summary>True when the presentation engine is FIFO (classic vsync).</summary>
    public bool VsyncEnabled => _presentMode == VkPresentModeKHR.FifoKHR;

    /// <summary>Human-readable present mode for HUDs.</summary>
    public string PresentModeName => _presentMode switch
    {
        VkPresentModeKHR.FifoKHR => "FIFO (vsync)",
        VkPresentModeKHR.MailboxKHR => "MAILBOX (uncapped, no tearing)",
        VkPresentModeKHR.ImmediateKHR => "IMMEDIATE (uncapped, tearing)",
        _ => _presentMode.ToString(),
    };

    /// <summary>
    /// Turns vsync on (FIFO) or off (MAILBOX when available — uncapped without tearing —
    /// else IMMEDIATE with tearing). Returns false and leaves the mode unchanged when the
    /// requested mode is not supported (e.g. vsync cannot be disabled on a surface that
    /// only offers FIFO). Rebuilds the swapchain when the mode actually changes.
    /// </summary>
    public bool SetVsync(bool enabled)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));

        VkPresentModeKHR target;
        if (enabled)
        {
            target = VkPresentModeKHR.FifoKHR;
        }
        else if (SupportsPresentMode(VkPresentModeKHR.MailboxKHR))
        {
            target = VkPresentModeKHR.MailboxKHR;
        }
        else if (SupportsPresentMode(VkPresentModeKHR.ImmediateKHR))
        {
            target = VkPresentModeKHR.ImmediateKHR;
        }
        else
        {
            return false;
        }

        if (target == _presentMode)
            return true;

        _presentMode = target;
        RecreateSwapchain();
        return true;
    }

    private bool SupportsPresentMode(VkPresentModeKHR mode)
    {
        var modes = new VkPresentModeKHR[_physicalDevice.GetSurfacePresentModesKHR_Count(_surface)];
        _physicalDevice.GetSurfacePresentModesKHR_Write(_surface, modes);
        foreach (var supported in modes)
        {
            if (supported == mode)
                return true;
        }
        return false;
    }
}
