using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal;
using Brutal.GlfwApi;
using Brutal.ShaderCApi;
using Brutal.Strings;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// AmoyFeels v1 renderer on Vulkan 1.3 (via BRUTAL): dynamic rendering, VMA buffers,
/// shaders compiled at runtime with ShaderC, one graphics pipeline, depth buffer on,
/// one frame in flight. The window may be resized: the swapchain rebuilds when the
/// framebuffer size changes or the present mode is switched (vsync), per-draw data goes
/// through push constants (no UBOs), and the shader derives UVs from vertex data.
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
public sealed partial class Renderer : IDisposable
{
    /// <summary>float3 position + float3 normal + float4 color, tightly packed.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GpuVertex
    {
        public float3 Position;
        public float3 Normal;
        public float4 Color;
        public float2 Uv;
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

    private const int VertexStride = 48;
    private const int PositionOffset = 0;
    private const int NormalOffset = 12;
    private const int ColorOffset = 24;
    private const int UvOffset = 40;
    private const int MaxTextures = 64;
    private const int MaxPushConstantBytes = 128;

    /// <summary>Default frame clear colour (dark blue-grey). Used as the initial <see cref="ClearColor"/> and default render-target clear.</summary>
    public static readonly float4 FrameClearColor = new(0.08f, 0.09f, 0.11f, 1.0f);

    /// <summary>Per-frame swapchain clear colour used by <see cref="BeginFrame"/>. Defaults to <see cref="FrameClearColor"/>.</summary>
    public float4 ClearColor { get; set; } = FrameClearColor;

    private readonly GlfwWindow _window;
    private readonly Instance _instance;
    private readonly VkSurfaceKHR _surface;
    private readonly PhysicalDevice _physicalDevice;
    private readonly int _queueFamily;
    private readonly DeviceEx _device;
    private readonly Queue _queue;
    private readonly VmaAllocator _allocator;

    private readonly VkFormat _colorFormat;
    private readonly VkSurfaceFormatKHR _surfaceFormat;
    private VkExtent2D _extent;
    private VkImage[] _swapchainImages = [];
    private VkImageView[] _swapchainViews = [];
    private VkSwapchainKHR _swapchain;
    private VkImage _depthImage;
    private VmaAllocation _depthAllocation;
    private VkImageView _depthView;

    private readonly VkPipelineLayout _pipelineLayout;
    private readonly VkPipeline _pipeline;
    private readonly VkPipeline _texturedPipeline;
    private sealed class TextureDescriptorPool(DescriptorPoolEx pool, int capacity)
    {
        public readonly DescriptorPoolEx Pool = pool;
        public int FreeSets = capacity;
    }

    private readonly DescriptorSetLayoutEx _textureSetLayout;
    private readonly List<TextureDescriptorPool> _texturePools = [];
    private VkSampler _textureSampler;
    private readonly List<Texture2D> _textures = [];
    private VkSemaphore[] _renderFinished = [];
    private VkPresentModeKHR _presentMode = VkPresentModeKHR.FifoKHR;
    private bool _frameSkipped;
    private bool _swapchainDirty;

    private readonly VkCommandPool _commandPool;
    private readonly CommandBuffer _commandBuffer;
    private readonly VkSemaphore _imageAvailable;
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
    internal VkSampler ImGuiLinearSampler => _texture2DSamplers[0];
    internal VkSampler ImGuiNearestSampler => _texture2DSamplers[1];

    /// <summary>The swapchain surface format chosen at init (B8G8R8A8_UNORM is preferred —
    /// see the init notes). Capture/readback semantics depend on it (RendererCapture), and
    /// the smokes assert it so the preference cannot silently regress.</summary>
    /// <summary>The swapchain's pixel format (boundary vocabulary — the underlying
    /// Vulkan format is engine plumbing).</summary>
    public PixelFormat SurfaceFormat => _surfaceFormat.Format switch
    {
        VkFormat.R8G8B8A8UNorm => PixelFormat.Rgba8,
        VkFormat.R8G8B8A8SRGB => PixelFormat.Rgba8Srgb,
        VkFormat.B8G8R8A8SRGB => PixelFormat.Bgra8Srgb,
        _ => PixelFormat.Bgra8,
    };

    internal int SwapchainImageCount => _swapchainImages.Length;

    public Renderer(AppWindow window)
        : this(window.Native)
    {
    }

    internal unsafe Renderer(GlfwWindow window)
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

        // One queue draws and presents. Among capable devices prefer the CONFORMANT one: a
        // device advertising VK_KHR_portability_subset is a translation layer (MoltenVK-class),
        // and a conformant driver (KosmicKrisp) must outrank it — with both ICDs registered the
        // enumeration order must never decide. Ties break on discrete GPU, then order.
        PhysicalDevice? chosen = null;
        var family = -1;
        var bestScore = int.MinValue;
        foreach (var candidate in _instance.PhysicalDevices)
        {
            var families = new VkQueueFamilyProperties[candidate.GetQueueFamilyProperties_Count()];
            candidate.GetQueueFamilyProperties_Write(families);
            for (var i = 0; i < families.Length; i++)
            {
                if ((families[i].QueueFlags & VkQueueFlags.GraphicsBit) != 0 && candidate.GetSurfaceSupportKHR(i, _surface))
                {
                    var score = 0;
                    if (!candidate.SupportsExtension(VK.KHR_PORTABILITY_SUBSET_EXTENSION_NAME)) score += 2;
                    if (candidate.GetProperties().DeviceType == VkPhysicalDeviceType.DiscreteGpu) score += 1;
                    if (score > bestScore) (chosen, family, bestScore) = (candidate, i, score);
                    break; // first capable queue family per device
                }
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

        // Surface format is chosen once; swapchain rebuilds keep it. Prefer B8G8R8A8_UNORM
        // outright: an sRGB surface hardware-encodes every shader write, so exact-value
        // readback and capture semantics silently change per driver (KosmicKrisp lists _SRGB
        // first — the old blind formats[0] pick made captures R/B-swapped AND gamma-encoded).
        Span<VkSurfaceFormatKHR> surfaceFormats =
            stackalloc VkSurfaceFormatKHR[_physicalDevice.GetSurfaceFormatsKHR_Count(_surface)];
        _physicalDevice.GetSurfaceFormatsKHR_Write(_surface, surfaceFormats);
        _surfaceFormat = surfaceFormats[0];
        for (var i = 0; i < surfaceFormats.Length; i++)
        {
            if (surfaceFormats[i].Format == VkFormat.B8G8R8A8UNorm)
            {
                _surfaceFormat = surfaceFormats[i];
                break;
            }
        }
        _colorFormat = _surfaceFormat.Format;

        CreateSwapchainResources(VkPresentModeKHR.FifoKHR);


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

        // ShaderStages own the modules and destroy them on Dispose (safe once the pipelines exist).
        using var colorStages = new ShaderStages(
            _device,
            [
                Presets.ShaderStage.Vertex(CompileShader(Shaders.VertexGlsl, ShaderKind.VertexShader)),
                Presets.ShaderStage.Fragment(CompileShader(Shaders.FragmentGlsl, ShaderKind.FragmentShader)),
            ],
            null
        );
        using var texturedStages = new ShaderStages(
            _device,
            [
                Presets.ShaderStage.Vertex(CompileShader(Shaders.TexturedVertexGlsl, ShaderKind.VertexShader)),
                Presets.ShaderStage.Fragment(CompileShader(Shaders.TexturedFragmentGlsl, ShaderKind.FragmentShader)),
            ],
            null
        );

        // Texture set layout (set 0, binding 0: one combined image sampler). Both pipelines
        // share one layout; the unlit pipeline simply never touches the set.
        Span<VkDescriptorSetLayoutBinding> textureBindings =
        [
            new VkDescriptorSetLayoutBinding
            {
                Binding = 0,
                DescriptorType = VkDescriptorType.CombinedImageSampler,
                DescriptorCount = 1,
                StageFlags = VkShaderStageFlags.FragmentBit,
            },
        ];
        var textureLayoutInfo = new DescriptorSetLayoutEx.CreateInfo { Bindings = textureBindings };
        _textureSetLayout = _device.CreateDescriptorSetLayout(textureLayoutInfo, null);

        var pushRange = new VkPushConstantRange
        {
            StageFlags = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            Offset = new ByteSize32(0),
            Size = new ByteSize32(MaxPushConstantBytes),
        };
        _pipelineLayout = _device.CreatePipelineLayout([_textureSetLayout], [pushRange], null);

        InitTextureSupport();
        Init2DSupport();

        // AOT-SAFE vertex input — explicit binding and attribute descriptions (see class doc).
        // All pipeline state is built per call so both pipelines get their own fresh state.
        VkPipeline CreatePipeline(ShaderStages stages)
        {
            var vertexBinding = new VkVertexInputBindingDescription
            {
                Binding = 0,
                Stride = new ByteSize32(VertexStride),
                InputRate = VkVertexInputRate.Vertex,
            };
            var vertexAttributes = stackalloc VkVertexInputAttributeDescription[4];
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
            vertexAttributes[3] = new VkVertexInputAttributeDescription
            {
                Location = 3,
                Binding = 0,
                Format = VkFormat.R32G32SFloat,
                Offset = new ByteSize32(UvOffset),
            };
            var vertexInputState = new VkPipelineVertexInputStateCreateInfo
            {
                VertexBindingDescriptionCount = 1,
                VertexBindingDescriptions = &vertexBinding,
                VertexAttributeDescriptionCount = 4,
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

            // Viewport and scissor are DYNAMIC so the pipelines survive swapchain rebuilds.
            var viewportState = new VkPipelineViewportStateCreateInfo
            {
                ViewportCount = 1,
                ScissorCount = 1,
            };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamicState = new VkPipelineDynamicStateCreateInfo
            {
                DynamicStateCount = 2,
                DynamicStates = dynamicStates,
            };

            var colorFormat = _colorFormat;
            var rendering = new VkPipelineRenderingCreateInfo
            {
                ColorAttachmentCount = 1,
                ColorAttachmentFormats = &colorFormat,
                DepthAttachmentFormat = VkFormat.D32SFloat,
            };

            return _device.CreateGraphicsPipeline(
                VkPipelineCache.NullHandle,
                new VkGraphicsPipelineCreateInfo
                {
                    Next = &rendering,
                    StageCount = stages.Count,
                    Stages = stages,
                    VertexInputState = &vertexInputState,
                    InputAssemblyState = Presets.InputAssembly.TriangleList,
                    ViewportState = &viewportState,
                    RasterizationState = Presets.Rasterization.Fill.CullNone,
                    MultisampleState = Presets.Multisample.None,
                    ColorBlendState = Presets.BlendState.BlendNone,
                    DepthStencilState = &depthState,
                    DynamicState = &dynamicState,
                    Layout = _pipelineLayout,
                },
                null
            );
        }

        _pipeline = CreatePipeline(colorStages);
        _texturedPipeline = CreatePipeline(texturedStages);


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
        // Per-image _renderFinished semaphores are created with the swapchain (Swapchain.cs).
        _frameFence = _device.CreateFence(VkFenceCreateFlags.SignaledBit, null);
    }


    /// <summary>Begins a frame: waits for the previous one, acquires a swapchain image and starts recording.</summary>
    public unsafe void BeginFrame(float4x4 view, float4x4 proj)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("BeginFrame called while a frame is already open.");
        // Wait for the previous frame BEFORE marking this one open: with the GPU idle and
        // the frame closed, texture uploads are frame-law-legal here (the same safe point
        // as DestroyRetiredMaterials — just earlier, so SDF pages upload before acquire).
        _device.WaitForFence(_frameFence, -1);
        DestroyRetiredMaterials();
        foreach (var font in _textFonts)
            font.FlushDirtyPages();
        _frameOpen = true;
        _viewProj = view * proj;
        _stats = new RendererStats { Frames = _stats.Frames + 1 }; // per-frame counters reset; Frames is monotonic (RendererStats).

        // Minimized (or otherwise 0×0): skip the frame entirely — Draw and EndFrame no-op.
        var framebuffer = _window.FramebufferSize;
        if (framebuffer.X <= 0 || framebuffer.Y <= 0)
        {
            _frameSkipped = true;
            return;
        }
        _frameSkipped = false;

        // Resized (or vsync switched): rebuild the swapchain before acquiring.
        if (_swapchainDirty || framebuffer.X != _extent.Width || framebuffer.Y != _extent.Height)
            RecreateSwapchain();

        // The acquire semaphore is reused, so the previous submission's wait on it
        // must finish before another acquire can signal it. (The fence wait happened
        // at the top of this method — before the texture uploads.)
        try
        {
            try
            {
                if (_device.AcquireNextImageKHR(_swapchain, -1, _imageAvailable, VkFence.NullHandle, out _imageIndex)
                    == VkResult.SuboptimalKHR)
                    _swapchainDirty = true;
            }
            catch
            {
                // Out-of-date acquire: rebuild and retry once. Any second failure is
                // surfaced with _frameOpen restored, never converted into a fence deadlock.
                RecreateSwapchain();
                _device.AcquireNextImageKHR(_swapchain, -1, _imageAvailable, VkFence.NullHandle, out _imageIndex);
            }
        }
        catch
        {
            _frameOpen = false;
            throw;
        }

        _device.ResetFences([_frameFence]);
        ResetSpriteBatchFrame();

        _commandBuffer.Reset();
        _commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

        TransitionImage(
            _commandBuffer,
            _swapchainImages[_imageIndex],
            VkImageLayout.Undefined,
            VkImageLayout.ColorAttachmentOptimal,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkAccessFlags.None,
            VkAccessFlags.ColorAttachmentWriteBit
        );
        TransitionImage(
            _commandBuffer,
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
            ClearValue = new VkClearValue { Color = new VkClearColorValue { Float32 = ClearColor } },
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
        _commandBuffer.SetViewport(0, [new VkViewport { Width = _extent.Width, Height = _extent.Height, MaxDepth = 1 }]);
        _commandBuffer.SetScissor(0, [new VkRect2D(_extent)]);
        ResetScissorState();

        // The main (swapchain) rendering block is open from here to EndFrame unless a
        // BeginTarget/EndTarget pair temporarily takes over (RendererTarget.cs).
        _mainBlockOpen = true;
        _renderWidth = (int)_extent.Width;
        _renderHeight = (int)_extent.Height;

        Overlay?.BeginUiFrame();
    }

    /// <summary>Draws a mesh with a model transform and a tint colour through the single pipeline.</summary>
    public void Draw(Mesh mesh, float4x4 model, float4 color)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("Draw must be called between BeginFrame and EndFrame.");
        if (_frameSkipped)
            return;

        var gpu = GetOrCreateGpuMesh(mesh);
        _commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, _pipeline);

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
        _stats.DrawCalls++;
        _stats.Vertices += mesh.Positions.Length;
        _stats.Indices += mesh.Indices.Length;
    }

    /// <summary>Ends the frame: submits the recorded commands and presents the swapchain image.</summary>
    public unsafe void EndFrame()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("EndFrame called without BeginFrame.");
        if (_targetOpen is not null) throw new InvalidOperationException("EndFrame called while a render target is still open; call EndTarget first.");
        if (_defaultTarget is not null) throw new InvalidOperationException("EndFrame called while a default target is still open; call EndDefaultTarget first.");
        _frameOpen = false;
        if (_frameSkipped)
            return;

        _commandBuffer.EndRendering();
        _mainBlockOpen = false;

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
            _commandBuffer,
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
        try
        {
            if (_queue.PresentKHR(
                new VkPresentInfoKHR
                {
                    WaitSemaphoreCount = 1,
                    WaitSemaphores = &signalSemaphore,
                    SwapchainCount = 1,
                    Swapchains = &swapchain,
                    ImageIndices = &imageIndex,
                }
            ) == VkResult.SuboptimalKHR)
                _swapchainDirty = true;
        }
        catch
        {
            // Out-of-date at present: rebuild before the next acquire.
            _swapchainDirty = true;
        }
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
                Uv = i < mesh.Uvs.Length ? mesh.Uvs[i] : new float2(mesh.Positions[i].X, mesh.Positions[i].Z),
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
        CommandBuffer commandBuffer,
        VkImage image,
        VkImageLayout from,
        VkImageLayout to,
        VkPipelineStageFlags srcStage,
        VkPipelineStageFlags dstStage,
        VkAccessFlags srcAccess,
        VkAccessFlags dstAccess,
        int levelCount = 1
    )
    {
        var range = new VkImageSubresourceRange
        {
            AspectMask = to == VkImageLayout.DepthStencilAttachmentOptimal || from == VkImageLayout.DepthStencilAttachmentOptimal
                ? VkImageAspectFlags.DepthBit
                : VkImageAspectFlags.ColorBit,
            LevelCount = levelCount,
            LayerCount = 1,
        };
        commandBuffer.PipelineBarrier(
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

        foreach (var texture in _textures)
        {
            if (texture is RenderTarget2D target)
            {
                _allocator.DestroyImage(target.DepthImage, target.DepthAllocation);
                _device.DestroyImageView(target.DepthView, null);
            }
            _allocator.DestroyImage(texture.Image, texture.Allocation);
            _device.DestroyImageView(texture.View, null);
        }
        _textures.Clear();
        if (_readbackCapacity > 0)
            _allocator.DestroyBuffer(_readbackBuffer, _readbackAllocation);
        foreach (var pool in _texturePools)
            pool.Pool.Dispose();
        _texturePools.Clear();
        _textureSetLayout.Dispose();
        // vkDestroySampler with VK_NULL_HANDLE is a no-op, so no null check is needed.
        _device.DestroySampler(_textureSampler, null);

        Dispose2DSupport();

        _device.DestroyFence(_frameFence, null);
        _device.DestroySemaphore(_imageAvailable, null);
        _device.DestroyCommandPool(_commandPool, null);
        _device.DestroyPipeline(_pipeline, null);
        _device.DestroyPipeline(_texturedPipeline, null);
        _device.DestroyPipelineLayout(_pipelineLayout, null);

        DestroySwapchainResources();
        _instance.DestroySurfaceKHR(_surface, null);

        _device.DestroyVmaAllocator(_allocator);
        _device.Dispose();
        _instance.Dispose();
    }
}
