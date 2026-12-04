using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal;
using Brutal.GlfwApi;
using Brutal.Numerics;
using Brutal.ShaderCApi;
using Brutal.Strings;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;

namespace Anvil.Render;

/// <summary>
/// Anvil v1 renderer on Vulkan 1.3 (via BRUTAL): dynamic rendering, VMA buffers,
/// shaders compiled at runtime with ShaderC, one graphics pipeline, depth buffer on,
/// one frame in flight. v1 constraints (accepted by the engine contract): fixed-size
/// window (no swapchain rebuilds), per-draw data through push constants (no UBOs),
/// unlit-ish shading with a fixed directional lambert term.
///
/// AOT NOTE — explicit vertex input on purpose. This renderer builds
/// VkVertexInputBindingDescription / VkVertexInputAttributeDescription arrays BY HAND
/// and never calls Brutal.Vulkan.Abstractions' VertexInput reflection helper
/// (AddBindingWithAttributes&lt;T&gt; / GetFieldLayout): under NativeAOT the trimmer
/// deletes the reflected field metadata (trim warning IL2070 at VertexInput.cs:631),
/// the resulting EMPTY vertex layout produces a garbage pipeline and vkCmdBindPipeline
/// segfaults inside MoltenVK. That bug was reproduced on macOS arm64 with the BRUTAL
/// samples (DemoVulkan under -p:PublishAot=true); this package is reflection-free so
/// it survives `dotnet publish -p:PublishAot=true`.
/// </summary>
public sealed class Renderer : IDisposable
{
    /// <summary>float3 position + float3 normal + float4 color, tightly packed.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GpuVertex
    {
        public float3 Position;
        public float3 Normal;
        public float4 Color;
    }

    /// <summary>Per-draw push constants: 64 + 48 + 16 = 128 bytes (the Vulkan guaranteed minimum).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DrawPush
    {
        public float4x4 Mvp;
        public float4 NormalR0;
        public float4 NormalR1;
        public float4 NormalR2;
        public float4 Tint;
    }

    private sealed class GpuMesh
    {
        public VkBuffer VertexBuffer;
        public VmaAllocation VertexAllocation;
        public VkBuffer IndexBuffer;
        public VmaAllocation IndexAllocation;
        public int IndexCount;
    }

    private const int VertexStride = 40;
    private const int PositionOffset = 0;
    private const int NormalOffset = 12;
    private const int ColorOffset = 24;
    private const int MaxPushConstantBytes = 128;

    private readonly GlfwWindow _window;
    private readonly Instance _instance;
    private readonly VkSurfaceKHR _surface;
    private readonly PhysicalDevice _physicalDevice;
    private readonly int _queueFamily;
    private readonly DeviceEx _device;
    private readonly Queue _queue;
    private readonly VmaAllocator _allocator;

    private readonly VkFormat _colorFormat;
    private readonly VkExtent2D _extent;
    private readonly VkImage[] _swapchainImages;
    private readonly VkImageView[] _swapchainViews;
    private readonly VkSwapchainKHR _swapchain;
    private readonly VkImage _depthImage;
    private readonly VmaAllocation _depthAllocation;
    private readonly VkImageView _depthView;

    private readonly VkPipelineLayout _pipelineLayout;
    private readonly VkPipeline _pipeline;

    private readonly VkCommandPool _commandPool;
    private readonly CommandBuffer _commandBuffer;
    private readonly VkSemaphore _imageAvailable;
    private readonly VkSemaphore[] _renderFinished;
    private readonly VkFence _frameFence;

    private readonly Dictionary<Mesh, GpuMesh> _gpuMeshes = new();

    private float4x4 _viewProj;
    private int _imageIndex;
    private bool _frameOpen;
    private bool _disposed;

    /// <summary>Optional Dear ImGui debug overlay, recorded inside EndFrame's second rendering block.</summary>
    public DebugOverlay? Overlay { get; set; }

    /// <summary>Vulkan objects the overlay's ImGui backend needs.</summary>
    internal DeviceEx Device => _device;

    internal Queue GraphicsQueue => _queue;

    internal VkExtent2D Extent => _extent;

    internal VkFormat ColorFormat => _colorFormat;

    internal int SwapchainImageCount => _swapchainImages.Length;

    public unsafe Renderer(GlfwWindow window)
    {
        _window = window;

        if (Unsafe.SizeOf<GpuVertex>() != VertexStride)
            throw new InvalidOperationException("GpuVertex layout changed; update the explicit vertex input descriptions.");
        if (Unsafe.SizeOf<DrawPush>() > MaxPushConstantBytes)
            throw new InvalidOperationException("DrawPush exceeds the Vulkan guaranteed push constant minimum of 128 bytes.");

        // Touching Vulkan first loads BRUTAL's loader shim (libVulkanEx), which pulls in the
        // system libvulkan — otherwise GLFW's own dlopen may not find it (Apple silicon +
        // Homebrew) and GetRequiredInstanceExtensions returns nothing.
        _ = Vulkan.GetInstanceProcAddr;

        var instanceExtensions = new HashSet<string>();
        VulkanHelpers.AddPlatformRequiredExtensions(instanceExtensions);
        var glfwExtensions = Glfw.GetRequiredInstanceExtensions(out var glfwExtensionCount);
        for (var i = 0; i < glfwExtensionCount; i++)
            instanceExtensions.Add(Utf8.GetString(glfwExtensions[i]));

        _instance = Vulkan.CreateInstance(
            new Instance.CreateInfo
            {
                AppInfo = new VkApplicationInfo { ApiVersion = (int)VulkanHelpers.Api.VERSION_1_3 },
                Flags = VulkanHelpers.GetPlatformRequiredInstanceCreateFlags(),
                EnabledExtensions = instanceExtensions,
                EnabledLayers = [],
            }
        );

        if (Glfw.CreateWindowSurface(_instance.VkHandle, _window, out var surfaceHandle) != (int)VkResult.Success)
            throw new InvalidOperationException("Failed to create a Vulkan surface for the window");
        _surface = new VkSurfaceKHR((nint)surfaceHandle);

        // One queue draws and presents: pick the first device with a family that does both.
        PhysicalDevice? chosen = null;
        var family = -1;
        foreach (var candidate in _instance.PhysicalDevices)
        {
            var families = new VkQueueFamilyProperties[candidate.GetQueueFamilyProperties_Count()];
            candidate.GetQueueFamilyProperties_Write(families);
            for (var i = 0; i < families.Length && chosen is null; i++)
            {
                if ((families[i].QueueFlags & VkQueueFlags.GraphicsBit) != 0 && candidate.GetSurfaceSupportKHR(i, _surface))
                    (chosen, family) = (candidate, i);
            }
        }

        if (chosen is null)
            throw new InvalidOperationException("No Vulkan device has a queue family that can draw and present to the window");
        _physicalDevice = chosen;
        _queueFamily = family;

        var deviceExtensions = new HashSet<string>();
        VulkanHelpers.AddSwapchainExtensions(deviceExtensions);
        VulkanHelpers.AddMandatoryIfSupportedDeviceExtensions(deviceExtensions, _physicalDevice);

        var priority = 1.0f;
        var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true };
        _device = _physicalDevice.CreateDevice(
            new DeviceEx.CreateInfo
            {
                Extensions = deviceExtensions,
                QueueCreateInfos =
                [
                    new VkDeviceQueueCreateInfo
                    {
                        QueueFamilyIndex = _queueFamily,
                        QueueCount = 1,
                        QueuePriorities = &priority,
                    },
                ],
                Next = &vulkan13Features,
            }
        );
        _queue = _device.GetQueue(_queueFamily, 0);

        _allocator = _device.CreateVmaAllocator(
            new VmaAllocatorCreateInfo
            {
                Instance = _instance,
                PhysicalDevice = _physicalDevice,
                Device = _device,
                VulkanApiVersion = (uint)VulkanHelpers.Api.VERSION_1_3,
            }
        );

        // Swapchain. The window is fixed-size (v1 contract), so it is never rebuilt.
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

        Span<VkSurfaceFormatKHR> surfaceFormats =
            stackalloc VkSurfaceFormatKHR[_physicalDevice.GetSurfaceFormatsKHR_Count(_surface)];
        _physicalDevice.GetSurfaceFormatsKHR_Write(_surface, surfaceFormats);
        _colorFormat = surfaceFormats[0].Format;
        var colorFormat = _colorFormat;

        _swapchain = _device.CreateSwapchainKHR(
            new VkSwapchainCreateInfoKHR
            {
                Surface = _surface,
                MinImageCount = imageCount,
                ImageFormat = colorFormat,
                ImageColorSpace = surfaceFormats[0].ColorSpace,
                ImageExtent = extent,
                ImageArrayLayers = 1,
                ImageUsage = VkImageUsageFlags.ColorAttachmentBit,
                ImageSharingMode = VkSharingMode.Exclusive,
                PreTransform = capabilities.CurrentTransform,
                CompositeAlpha = compositeAlpha,
                PresentMode = VkPresentModeKHR.FifoKHR,
                Clipped = true,
            },
            null
        );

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
                    Format = colorFormat,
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

        // Shaders: embedded GLSL compiled to SPIR-V at startup.
        using var compiler = ShaderC.CreateCompiler();
        using var options = ShaderC.CreateCompilerOptions();

        VkShaderModule CompileShader(ReadOnlySpan<byte> glsl, ShaderKind kind)
        {
            using var spirv = compiler.Compile(glsl, kind, "shader"u8, "main"u8, options);
            return ShaderModuleExtensions.FromSpirv(
                _device,
                new ReadOnlySpan<byte>(spirv.GetBytes(), (int)spirv.GetLength()),
                null
            );
        }

        // ShaderStages owns the modules and destroys them on Dispose (safe once the pipeline exists).
        using var shaderStages = new ShaderStages(
            _device,
            [
                Presets.ShaderStage.Vertex(CompileShader(Shaders.VertexGlsl, ShaderKind.VertexShader)),
                Presets.ShaderStage.Fragment(CompileShader(Shaders.FragmentGlsl, ShaderKind.FragmentShader)),
            ],
            null
        );

        // AOT-SAFE vertex input — explicit binding and attribute descriptions.
        // Do NOT replace with Brutal.Vulkan.Abstractions' VertexInput reflection helper
        // (AddBindingWithAttributes<T> / GetFieldLayout): it is trimmed away under
        // NativeAOT (IL2070, VertexInput.cs:631) and the empty layout it produces
        // segfaults in vkCmdBindPipeline. See the class doc for the full story.
        var vertexBinding = new VkVertexInputBindingDescription
        {
            Binding = 0,
            Stride = new ByteSize32(VertexStride),
            InputRate = VkVertexInputRate.Vertex,
        };
        var vertexAttributes = stackalloc VkVertexInputAttributeDescription[3];
        vertexAttributes[0] = new VkVertexInputAttributeDescription
        {
            Location = 0,
            Binding = 0,
            Format = VkFormat.R32G32B32SFloat,
            Offset = new ByteSize32(PositionOffset),
        };
        vertexAttributes[1] = new VkVertexInputAttributeDescription
        {
            Location = 1,
            Binding = 0,
            Format = VkFormat.R32G32B32SFloat,
            Offset = new ByteSize32(NormalOffset),
        };
        vertexAttributes[2] = new VkVertexInputAttributeDescription
        {
            Location = 2,
            Binding = 0,
            Format = VkFormat.R32G32B32A32SFloat,
            Offset = new ByteSize32(ColorOffset),
        };
        var vertexInputState = new VkPipelineVertexInputStateCreateInfo
        {
            VertexBindingDescriptionCount = 1,
            VertexBindingDescriptions = &vertexBinding,
            VertexAttributeDescriptionCount = 3,
            VertexAttributeDescriptions = vertexAttributes,
        };

        var depthState = new VkPipelineDepthStencilStateCreateInfo
        {
            DepthTestEnable = true,
            DepthWriteEnable = true,
            DepthCompareOp = VkCompareOp.LessOrEqual,
            DepthBoundsTestEnable = false,
            StencilTestEnable = false,
            MinDepthBounds = 0f,
            MaxDepthBounds = 1f,
        };

        var viewport = new VkViewport
        {
            Width = _extent.Width,
            Height = _extent.Height,
            MaxDepth = 1,
        };
        var scissor = new VkRect2D(_extent);
        var viewportState = new VkPipelineViewportStateCreateInfo
        {
            ViewportCount = 1,
            Viewports = &viewport,
            ScissorCount = 1,
            Scissors = &scissor,
        };

        // Dynamic rendering: no render pass objects, just the attachment formats.
        var rendering = new VkPipelineRenderingCreateInfo
        {
            ColorAttachmentCount = 1,
            ColorAttachmentFormats = &colorFormat,
            DepthAttachmentFormat = depthFormat,
        };

        var pushRange = new VkPushConstantRange
        {
            StageFlags = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            Offset = new ByteSize32(0),
            Size = new ByteSize32(MaxPushConstantBytes),
        };
        _pipelineLayout = _device.CreatePipelineLayout([], [pushRange], null);

        _pipeline = _device.CreateGraphicsPipeline(
            VkPipelineCache.NullHandle,
            new VkGraphicsPipelineCreateInfo
            {
                Next = &rendering,
                StageCount = shaderStages.Count,
                Stages = shaderStages,
                VertexInputState = &vertexInputState,
                InputAssemblyState = Presets.InputAssembly.TriangleList,
                ViewportState = &viewportState,
                RasterizationState = Presets.Rasterization.Fill.CullNone,
                MultisampleState = Presets.Multisample.None,
                ColorBlendState = Presets.BlendState.BlendNone,
                DepthStencilState = &depthState,
                Layout = _pipelineLayout,
            },
            null
        );

        // Commands and synchronisation: one frame in flight (v1).
        _commandPool = _device.CreateCommandPool(
            new VkCommandPoolCreateInfo
            {
                QueueFamilyIndex = _queueFamily,
                Flags = VkCommandPoolCreateFlags.ResetCommandBufferBit,
            },
            null
        );
        _commandBuffer = _device.AllocateCommandBuffer(
            new VkCommandBufferAllocateInfo { CommandPool = _commandPool, Level = VkCommandBufferLevel.Primary }
        );

        _imageAvailable = _device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
        _renderFinished = _swapchainImages.Select(_ => _device.CreateSemaphore(new VkSemaphoreCreateInfo(), null)).ToArray();
        _frameFence = _device.CreateFence(VkFenceCreateFlags.SignaledBit, null);
    }


    /// <summary>Begins a frame: waits for the previous one, acquires a swapchain image and starts recording.</summary>
    public unsafe void BeginFrame(float4x4 view, float4x4 proj)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("BeginFrame called while a frame is already open.");
        _frameOpen = true;
        _viewProj = view * proj;

        _device.WaitForFence(_frameFence, -1);
        _device.ResetFences([_frameFence]);

        // Fixed-size window: ErrorOutOfDateKHR throws here and SuboptimalKHR is ignored
        // (a resizable window would recreate the swapchain on both).
        _device.AcquireNextImageKHR(_swapchain, -1, _imageAvailable, VkFence.NullHandle, out _imageIndex);

        _commandBuffer.Reset();
        _commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

        TransitionImage(
            _swapchainImages[_imageIndex],
            VkImageLayout.Undefined,
            VkImageLayout.ColorAttachmentOptimal,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkAccessFlags.None,
            VkAccessFlags.ColorAttachmentWriteBit
        );
        TransitionImage(
            _depthImage,
            VkImageLayout.Undefined,
            VkImageLayout.DepthStencilAttachmentOptimal,
            VkPipelineStageFlags.TopOfPipeBit,
            VkPipelineStageFlags.EarlyFragmentTestsBit,
            VkAccessFlags.None,
            VkAccessFlags.DepthStencilAttachmentWriteBit
        );

        var colorAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = _swapchainViews[_imageIndex],
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
            ClearValue = new VkClearValue { Color = new VkClearColorValue { Float32 = new float4(0.08f, 0.09f, 0.11f, 1.0f) } },
        };
        var depthAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = _depthView,
            ImageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.DontCare,
            ClearValue = new VkClearValue { DepthStencil = new VkClearDepthStencilValue { Depth = 1.0f, Stencil = 0 } },
        };

        _commandBuffer.BeginRendering(
            new VkRenderingInfo
            {
                RenderArea = new VkRect2D(_extent),
                LayerCount = 1,
                ColorAttachmentCount = 1,
                ColorAttachments = &colorAttachment,
                DepthAttachment = &depthAttachment,
            }
        );
        _commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, _pipeline);

        Overlay?.BeginUiFrame();
    }

    /// <summary>Draws a mesh with a model transform and a tint colour through the single pipeline.</summary>
    public void Draw(Mesh mesh, float4x4 model, float4 color)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("Draw must be called between BeginFrame and EndFrame.");

        var gpu = GetOrCreateGpuMesh(mesh);

        // Row-vector matrices: mvp = model * view * proj. The rows of the model matrix's
        // upper 3x3 double as the normal basis (the shader transposes them back).
        var push = new DrawPush
        {
            Mvp = model * _viewProj,
            NormalR0 = model.X,
            NormalR1 = model.Y,
            NormalR2 = model.Z,
            Tint = color,
        };
        _commandBuffer.PushConstants(
            _pipelineLayout,
            VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            0,
            MemoryMarshal.AsBytes(new ReadOnlySpan<DrawPush>(ref push))
        );

        _commandBuffer.BindVertexBuffers(0, [gpu.VertexBuffer], [new ByteSize64(0)]);
        _commandBuffer.BindIndexBuffer(gpu.IndexBuffer, new ByteSize64(0), VkIndexType.UInt32);
        _commandBuffer.DrawIndexed(gpu.IndexCount, 1, 0, 0, 0);
    }

    /// <summary>Ends the frame: submits the recorded commands and presents the swapchain image.</summary>
    public unsafe void EndFrame()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("EndFrame called without BeginFrame.");
        _frameOpen = false;

        _commandBuffer.EndRendering();

        // Overlay pass: a second dynamic-rendering block (color only, LoadOp = Load) so the
        // ImGui pipeline — created against a matching color-only render pass — binds inside
        // an exactly compatible pass. Depth is untouched and the 3D pixels are preserved.
        if (Overlay is { } overlay)
        {
            var overlayAttachment = new VkRenderingAttachmentInfo
            {
                ImageView = _swapchainViews[_imageIndex],
                ImageLayout = VkImageLayout.ColorAttachmentOptimal,
                LoadOp = VkAttachmentLoadOp.Load,
                StoreOp = VkAttachmentStoreOp.Store,
            };
            _commandBuffer.BeginRendering(
                new VkRenderingInfo
                {
                    RenderArea = new VkRect2D(_extent),
                    LayerCount = 1,
                    ColorAttachmentCount = 1,
                    ColorAttachments = &overlayAttachment,
                }
            );
            overlay.Record(_commandBuffer);
            _commandBuffer.EndRendering();
        }

        TransitionImage(
            _swapchainImages[_imageIndex],
            VkImageLayout.ColorAttachmentOptimal,
            VkImageLayout.PresentSrcKHR,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkPipelineStageFlags.BottomOfPipeBit,
            VkAccessFlags.ColorAttachmentWriteBit,
            VkAccessFlags.None
        );

        _commandBuffer.End();

        var swapchain = _swapchain;
        var imageIndex = _imageIndex;
        var signalSemaphore = _renderFinished[imageIndex];
        _queue.Submit(
            [_imageAvailable],
            [VkPipelineStageFlags.ColorAttachmentOutputBit],
            [_commandBuffer],
            [signalSemaphore],
            _frameFence
        );
        _queue.PresentKHR(
            new VkPresentInfoKHR
            {
                WaitSemaphoreCount = 1,
                WaitSemaphores = &signalSemaphore,
                SwapchainCount = 1,
                Swapchains = &swapchain,
                ImageIndices = &imageIndex,
            }
        );
    }

    /// <summary>Uploads a mesh's vertices and indices on first use and caches the GPU buffers.</summary>
    private unsafe GpuMesh GetOrCreateGpuMesh(Mesh mesh)
    {
        if (_gpuMeshes.TryGetValue(mesh, out var cached))
            return cached;

        var vertexCount = mesh.Positions.Length;
        if (vertexCount == 0)
            throw new ArgumentException("Mesh has no vertices.", nameof(mesh));

        var vertices = new GpuVertex[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            vertices[i] = new GpuVertex
            {
                Position = mesh.Positions[i],
                Normal = i < mesh.Normals.Length ? mesh.Normals[i] : new float3(0, 0, 1),
                Color = i < mesh.Colors.Length ? mesh.Colors[i] : new float4(1, 1, 1, 1),
            };
        }

        var indices = mesh.Indices;
        if (indices.Length == 0)
        {
            indices = new uint[vertexCount];
            for (var i = 0; i < vertexCount; i++)
                indices[i] = (uint)i;
        }

        _allocator.CreateBuffer(
            new VkBufferCreateInfo { Size = ByteSize.Of(vertices), Usage = VkBufferUsageFlags.VertexBufferBit },
            new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
            },
            out var vertexBuffer,
            out var vertexAllocation,
            out var vertexInfo
        );
        vertices.CopyTo(new Span<GpuVertex>((void*)vertexInfo.PMappedData, vertexCount));
        _allocator.FlushAllocation(vertexAllocation, ByteSize.Zero, ByteSize.Of(vertices));

        _allocator.CreateBuffer(
            new VkBufferCreateInfo { Size = ByteSize.Of(indices), Usage = VkBufferUsageFlags.IndexBufferBit },
            new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
            },
            out var indexBuffer,
            out var indexAllocation,
            out var indexInfo
        );
        indices.CopyTo(new Span<uint>((void*)indexInfo.PMappedData, indices.Length));
        _allocator.FlushAllocation(indexAllocation, ByteSize.Zero, ByteSize.Of(indices));

        var gpu = new GpuMesh
        {
            VertexBuffer = vertexBuffer,
            VertexAllocation = vertexAllocation,
            IndexBuffer = indexBuffer,
            IndexAllocation = indexAllocation,
            IndexCount = indices.Length,
        };
        _gpuMeshes[mesh] = gpu;
        return gpu;
    }

    private void TransitionImage(
        VkImage image,
        VkImageLayout from,
        VkImageLayout to,
        VkPipelineStageFlags srcStage,
        VkPipelineStageFlags dstStage,
        VkAccessFlags srcAccess,
        VkAccessFlags dstAccess
    )
    {
        var range = new VkImageSubresourceRange
        {
            AspectMask = to == VkImageLayout.DepthStencilAttachmentOptimal || from == VkImageLayout.DepthStencilAttachmentOptimal
                ? VkImageAspectFlags.DepthBit
                : VkImageAspectFlags.ColorBit,
            LevelCount = 1,
            LayerCount = 1,
        };
        _commandBuffer.PipelineBarrier(
            srcStage,
            dstStage,
            VkDependencyFlags.None,
            [],
            [],
            [
                new VkImageMemoryBarrier
                {
                    SrcAccessMask = srcAccess,
                    DstAccessMask = dstAccess,
                    OldLayout = from,
                    NewLayout = to,
                    SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    Image = image,
                    SubresourceRange = range,
                },
            ]
        );
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _frameOpen = false;

        // Handles aren't IDisposable: destroy them by hand once the GPU is idle, before
        // disposing the owning device and instance wrappers.
        _device.WaitIdle();

        Overlay?.Dispose();
        Overlay = null;

        foreach (var gpu in _gpuMeshes.Values)
        {
            _allocator.DestroyBuffer(gpu.VertexBuffer, gpu.VertexAllocation);
            _allocator.DestroyBuffer(gpu.IndexBuffer, gpu.IndexAllocation);
        }
        _gpuMeshes.Clear();

        _allocator.DestroyImage(_depthImage, _depthAllocation);
        _device.DestroyImageView(_depthView, null);

        _device.DestroyFence(_frameFence, null);
        _device.DestroySemaphore(_imageAvailable, null);
        foreach (var semaphore in _renderFinished)
            _device.DestroySemaphore(semaphore, null);
        _device.DestroyCommandPool(_commandPool, null);
        _device.DestroyPipeline(_pipeline, null);
        _device.DestroyPipelineLayout(_pipelineLayout, null);

        foreach (var view in _swapchainViews)
            _device.DestroyImageView(view, null);
        _device.DestroySwapchainKHR(_swapchain, null);
        _instance.DestroySurfaceKHR(_surface, null);

        _device.DestroyVmaAllocator(_allocator);
        _device.Dispose();
        _instance.Dispose();
    }
}
