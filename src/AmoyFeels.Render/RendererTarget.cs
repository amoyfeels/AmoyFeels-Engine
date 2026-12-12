using System.Runtime.InteropServices;
using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using AmoyFeels;

using Brutal.ShaderCApi;   // ENGINE SEAM (ShaderKind)

namespace AmoyFeels;

/// <summary>
/// Offscreen rendering (partial part of <see cref="Renderer"/>): render targets,
/// BeginTarget/EndTarget recording, pixel readback and the fullscreen-pass seams the
/// post-FX chain (<see cref="PostFx"/>) draws through.
///
/// BLOCK MODEL — dynamic rendering blocks never nest. A frame's main block (the
/// swapchain) opens at BeginFrame and closes at EndFrame; <see cref="BeginTarget"/>
/// closes it and opens the target's block instead, and <see cref="EndTarget"/> closes
/// the target block and reopens the main one with LoadOp = Load (nothing already drawn
/// to the frame is lost). Draw/DrawSprite/DrawTextured between BeginTarget/EndTarget
/// therefore land in the target transparently.
///
/// DEPTH — every block (target or main) carries a depth attachment, so every pipeline
/// (which declares both formats) binds anywhere. Depth is per-block scratch: it resets
/// at each BeginTarget/EndTarget boundary. Draw depth-tested 3D content inside one block,
/// never across a target round-trip.
///
/// LAYOUT — a target's colour image is kept in <see cref="VkImageLayout.ShaderReadOnlyOptimal"/>
/// outside blocks (so it samples anywhere), moved to ColorAttachmentOptimal inside
/// BeginTarget/EndTarget and to TransferSrcOptimal around <see cref="Readback"/>.
/// </summary>
public sealed partial class Renderer
{
    private RenderTarget2D? _targetOpen;
    private RenderTarget2D? _defaultTarget;
    private bool _mainBlockOpen;
    private int _renderWidth;
    private int _renderHeight;
    private VkBuffer _readbackBuffer;
    private VmaAllocation _readbackAllocation = default!;
    private unsafe byte* _readbackPtr;
    private int _readbackCapacity;

    /// <summary>
    /// True between BeginTarget/EndTarget (the current draw block is a render target, not
    /// the window). Post-FX's Apply refuses to run in that state — see <see cref="PostFx.Apply(PostFxEffect[], RenderTarget2D?)"/>.
    /// </summary>
    internal bool TargetIsOpen => _targetOpen is not null;

    /// <summary>
    /// Creates an offscreen render target of <paramref name="width"/> × <paramref name="height"/>
    /// texels (colour format = the swapchain's). Owned by this renderer: call before
    /// <c>Dispose</c>, not after. Not thread-safe; call outside an open frame.
    /// </summary>
    public unsafe RenderTarget2D CreateRenderTarget(int width, int height)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("CreateRenderTarget must be called outside BeginFrame/EndFrame.");
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Render target dimensions must be positive.");

        var target = new RenderTarget2D(width, height, _colorFormat);

        var imageResult = _allocator.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = _colorFormat,
                Extent = new VkExtent3D(width, height, 1),
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.ColorAttachmentBit | VkImageUsageFlags.SampledBit
                    | VkImageUsageFlags.TransferSrcBit | VkImageUsageFlags.TransferDstBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            },
            new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto },
            out var image,
            out var allocation,
            out _
        );
        if (imageResult != VkResult.Success)
            throw new InvalidOperationException($"VMA failed to create the render target image: {imageResult}");
        target.Image = image;
        target.Allocation = allocation;
        target.View = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = _colorFormat,
                SubresourceRange = new VkImageSubresourceRange
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    LevelCount = 1,
                    LayerCount = 1,
                },
            },
            null
        );

        // Depth: the same D32SFloat the frame uses, so pipelines match in every block.
        var depthResult = _allocator.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = VkFormat.D32SFloat,
                Extent = new VkExtent3D(width, height, 1),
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
        {
            _allocator.DestroyImage(image, allocation);
            _device.DestroyImageView(target.View, null);
            throw new InvalidOperationException($"VMA failed to create the render target depth image: {depthResult}");
        }
        target.DepthImage = depthImage;
        target.DepthAllocation = depthAllocation;
        target.DepthView = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = depthImage,
                ViewType = VkImageViewType._2D,
                Format = VkFormat.D32SFloat,
                SubresourceRange = new VkImageSubresourceRange
                {
                    AspectMask = VkImageAspectFlags.DepthBit,
                    LevelCount = 1,
                    LayerCount = 1,
                },
            },
            null
        );

        // Sampling sets: the 3D path set plus every (filter, wrap) 2D set — a target samples
        // like any texture (the post-FX chain reads through these). If allocation fails partway,
        // release both the sets already allocated and the images created above.
        var poolEntry = AcquireTexturePool();
        target.DescriptorPool = poolEntry.Pool;
        try
        {
            target.Set = AllocateTextureSet(poolEntry.Pool, target, _textureSampler);
            poolEntry.FreeSets--;
            for (var i = 0; i < target.Sets2D.Length; i++)
            {
                target.Sets2D[i] = AllocateTextureSet(poolEntry.Pool, target, _texture2DSamplers[i]);
                poolEntry.FreeSets--;
            }
        }
        catch
        {
            FreeTextureDescriptors(target);
            _allocator.DestroyImage(target.DepthImage, target.DepthAllocation);
            _device.DestroyImageView(target.DepthView, null);
            _allocator.DestroyImage(target.Image, target.Allocation);
            _device.DestroyImageView(target.View, null);
            throw;
        }

        _textures.Add(target);
        return target;
    }

    /// <summary>Destroys one render target early (the post-FX chain does this on resize). Outside
    /// an open frame only; the renderer's own disposal covers whatever is left.
    /// </summary>
    public void DestroyRenderTarget(RenderTarget2D target)
    {
        if (_frameOpen) throw new InvalidOperationException("DestroyRenderTarget must be called outside BeginFrame/EndFrame.");
        ArgumentNullException.ThrowIfNull(target);
        if (!_textures.Remove(target))
            return;

        // Recorded work may still reference both the sets and their images.
        _device.WaitIdle();
        FreeTextureDescriptors(target);
        _allocator.DestroyImage(target.DepthImage, target.DepthAllocation);
        _device.DestroyImageView(target.DepthView, null);
        _allocator.DestroyImage(target.Image, target.Allocation);
        _device.DestroyImageView(target.View, null);
    }

    private void FreeTextureDescriptors(Texture2D texture)
    {
        var pool = texture.DescriptorPool;
        if (pool is null)
            return;
        var entry = _texturePools.Find(p => ReferenceEquals(p.Pool, pool));
        if (!texture.Set.IsNull())
        {
            _device.FreeDescriptorSet(pool, texture.Set);
            texture.Set = default;
            if (entry is not null) entry.FreeSets++;
        }

        for (var i = 0; i < texture.Sets2D.Length; i++)
        {
            if (texture.Sets2D[i].IsNull())
                continue;
            _device.FreeDescriptorSet(pool, texture.Sets2D[i]);
            texture.Sets2D[i] = default;
            if (entry is not null) entry.FreeSets++;
        }
        texture.DescriptorPool = null;
    }

    /// <summary>
    /// Begins an offscreen rendering block on <paramref name="target"/> (inside an open
    /// frame): closes the frame's current block, opens the target's. Draws between here
    /// and <see cref="EndTarget"/> land in the target — including the whole 2D batch,
    /// whose projection maps to the TARGET's pixel size, so cameras with
    /// ViewSize = (width, height) behave exactly like on screen.
    ///
    /// Blocks never nest: BeginTarget inside Begin2D/End2D or inside another target throws.
    /// Depth is cleared every block; <paramref name="clearColor"/> (default
    /// <see cref="FrameClearColor"/>) clears colour when <paramref name="clear"/> is true,
    /// otherwise the target's previous contents are loaded.
    /// </summary>
    public unsafe void BeginTarget(RenderTarget2D target, bool clear = true, float4? clearColor = null)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("BeginTarget must be called between BeginFrame and EndFrame.");
        ArgumentNullException.ThrowIfNull(target);
        if (_targetOpen is not null) throw new InvalidOperationException("BeginTarget cannot nest; call EndTarget first.");
        if (_spriteActive) throw new InvalidOperationException("BeginTarget cannot be called between Begin2D and End2D.");
        if (_frameSkipped) return;

        // Close the block that is currently open (normally the main swapchain block).
        _commandBuffer.EndRendering();
        _mainBlockOpen = false;

        var fromUndefined = target.CurrentLayout == VkImageLayout.Undefined;
        TransitionImage(
            _commandBuffer,
            target.Image,
            target.CurrentLayout,
            VkImageLayout.ColorAttachmentOptimal,
            fromUndefined ? VkPipelineStageFlags.TopOfPipeBit : VkPipelineStageFlags.FragmentShaderBit,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            fromUndefined ? VkAccessFlags.None : VkAccessFlags.ShaderReadBit,
            VkAccessFlags.ColorAttachmentWriteBit
        );
        target.CurrentLayout = VkImageLayout.ColorAttachmentOptimal;

        var colorAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = target.View,
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = clear ? VkAttachmentLoadOp.Clear : VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
            ClearValue = new VkClearValue { Color = new VkClearColorValue { Float32 = clearColor ?? FrameClearColor } },
        };
        var depthAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = target.DepthView,
            ImageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.DontCare,
            ClearValue = new VkClearValue { DepthStencil = new VkClearDepthStencilValue { Depth = 1.0f, Stencil = 0 } },
        };
        var extent = new VkExtent2D(target.Width, target.Height);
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
        _commandBuffer.SetViewport(0, [new VkViewport { Width = target.Width, Height = target.Height, MaxDepth = 1 }]);
        _commandBuffer.SetScissor(0, [new VkRect2D(extent)]);
        ResetScissorState();

        _targetOpen = target;
        _renderWidth = target.Width;
        _renderHeight = target.Height;
    }

    /// <summary>
    /// Ends the offscreen block opened by <see cref="BeginTarget"/>: the target becomes
    /// sampleable (ShaderReadOnlyOptimal) and the frame's main block reopens with
    /// LoadOp = Load — everything drawn before BeginTarget is preserved.
    /// </summary>
    public unsafe void EndTarget()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("EndTarget must be called between BeginFrame and EndFrame.");
        if (_targetOpen is not { } target) throw new InvalidOperationException("EndTarget called without BeginTarget.");
        _targetOpen = null;
        if (_frameSkipped) return;

        _commandBuffer.EndRendering();
        TransitionImage(
            _commandBuffer,
            target.Image,
            VkImageLayout.ColorAttachmentOptimal,
            VkImageLayout.ShaderReadOnlyOptimal,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkPipelineStageFlags.FragmentShaderBit,
            VkAccessFlags.ColorAttachmentWriteBit,
            VkAccessFlags.ShaderReadBit
        );
        target.CurrentLayout = VkImageLayout.ShaderReadOnlyOptimal;

        // Reopen the main block. Colour loads (nothing already drawn is lost); depth is
        // per-block scratch and resets (see the partial's doc).
        ReopenMainBlock();
    }

    /// <summary>
    /// Redirects the frame's main rendering block to <paramref name="target"/> until
    /// <see cref="EndDefaultTarget"/> is called. Unlike <see cref="BeginTarget"/>, this
    /// keeps <see cref="TargetIsOpen"/> false so nested offscreen passes (such as
    /// <see cref="PostFx.Apply(PostFxEffect[], RenderTarget2D?)"/>) return cleanly into
    /// <paramref name="target"/> instead of the swapchain. Used by hosted editors to render
    /// an entire game frame straight into a zero-copy viewport texture.
    /// </summary>
    public unsafe void BeginDefaultTarget(RenderTarget2D target, bool clear = true, float4? clearColor = null)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("BeginDefaultTarget must be called between BeginFrame and EndFrame.");
        ArgumentNullException.ThrowIfNull(target);
        if (_defaultTarget is not null) throw new InvalidOperationException("BeginDefaultTarget cannot nest; call EndDefaultTarget first.");
        if (_targetOpen is not null) throw new InvalidOperationException("BeginDefaultTarget cannot be called inside BeginTarget/EndTarget.");
        if (_spriteActive) throw new InvalidOperationException("BeginDefaultTarget cannot be called between Begin2D and End2D.");
        if (_frameSkipped) return;

        _commandBuffer.EndRendering();
        _mainBlockOpen = false;

        var fromUndefined = target.CurrentLayout == VkImageLayout.Undefined;
        TransitionImage(
            _commandBuffer,
            target.Image,
            target.CurrentLayout,
            VkImageLayout.ColorAttachmentOptimal,
            fromUndefined ? VkPipelineStageFlags.TopOfPipeBit : VkPipelineStageFlags.FragmentShaderBit,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            fromUndefined ? VkAccessFlags.None : VkAccessFlags.ShaderReadBit,
            VkAccessFlags.ColorAttachmentWriteBit
        );
        target.CurrentLayout = VkImageLayout.ColorAttachmentOptimal;

        var colorAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = target.View,
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = clear ? VkAttachmentLoadOp.Clear : VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
            ClearValue = new VkClearValue { Color = new VkClearColorValue { Float32 = clearColor ?? FrameClearColor } },
        };
        var depthAttachment = new VkRenderingAttachmentInfo
        {
            ImageView = target.DepthView,
            ImageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.DontCare,
            ClearValue = new VkClearValue { DepthStencil = new VkClearDepthStencilValue { Depth = 1.0f, Stencil = 0 } },
        };
        var extent = new VkExtent2D(target.Width, target.Height);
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
        _commandBuffer.SetViewport(0, [new VkViewport { Width = target.Width, Height = target.Height, MaxDepth = 1 }]);
        _commandBuffer.SetScissor(0, [new VkRect2D(extent)]);
        ResetScissorState();

        _defaultTarget = target;
        _mainBlockOpen = true;
        _renderWidth = target.Width;
        _renderHeight = target.Height;
    }

    /// <summary>
    /// Ends the default-target override opened by <see cref="BeginDefaultTarget"/>,
    /// transitions the target to <see cref="VkImageLayout.ShaderReadOnlyOptimal"/> so it can
    /// be sampled immediately (e.g. by ImGui), and reopens the swapchain main block.
    /// </summary>
    public unsafe void EndDefaultTarget()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("EndDefaultTarget must be called between BeginFrame and EndFrame.");
        if (_targetOpen is not null) throw new InvalidOperationException("EndDefaultTarget called while BeginTarget is still open; call EndTarget first.");
        if (_defaultTarget is not { } target) throw new InvalidOperationException("EndDefaultTarget called without BeginDefaultTarget.");
        _defaultTarget = null;
        if (_frameSkipped) return;

        _commandBuffer.EndRendering();
        _mainBlockOpen = false;
        TransitionImage(
            _commandBuffer,
            target.Image,
            VkImageLayout.ColorAttachmentOptimal,
            VkImageLayout.ShaderReadOnlyOptimal,
            VkPipelineStageFlags.ColorAttachmentOutputBit,
            VkPipelineStageFlags.FragmentShaderBit,
            VkAccessFlags.ColorAttachmentWriteBit,
            VkAccessFlags.ShaderReadBit
        );
        target.CurrentLayout = VkImageLayout.ShaderReadOnlyOptimal;
        ReopenMainBlock();
    }

    /// <summary>
    /// Copies a render target's colour image to the CPU and returns it as tightly packed
    /// RGBA8 (width × height × 4 bytes, row-major, row 0 = top). The underlying format's
    /// byte order is swizzled away — BGRA surfaces come back logically RGBA. Rows are
    /// copied tightly packed (BufferRowLength = 0), so no padding is involved.
    ///
    /// Outside an open frame only (it submits and waits). The copy buffer is pooled on
    /// the renderer and grows on demand. This is also the Panel frame-capture primitive.
    /// </summary>
    public unsafe byte[] Readback(RenderTarget2D target)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("Readback must be called outside BeginFrame/EndFrame.");
        ArgumentNullException.ThrowIfNull(target);

        var byteCount = target.Width * target.Height * 4;
        EnsureReadbackCapacity(byteCount);

        var commandBuffer = _device.AllocateCommandBuffer(
            new VkCommandBufferAllocateInfo { CommandPool = _commandPool, Level = VkCommandBufferLevel.Primary }
        );
        try
        {
            commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

            var fromUndefined = target.CurrentLayout == VkImageLayout.Undefined;
            TransitionImage(
                commandBuffer,
                target.Image,
                target.CurrentLayout,
                VkImageLayout.TransferSrcOptimal,
                fromUndefined ? VkPipelineStageFlags.TopOfPipeBit : VkPipelineStageFlags.FragmentShaderBit,
                VkPipelineStageFlags.TransferBit,
                fromUndefined ? VkAccessFlags.None : VkAccessFlags.ShaderReadBit,
                VkAccessFlags.TransferReadBit
            );
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    MipLevel = 0,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
                ImageExtent = new VkExtent3D(target.Width, target.Height, 1),
            };
            commandBuffer.CopyImageToBuffer(target.Image, VkImageLayout.TransferSrcOptimal, _readbackBuffer, [region]);
            TransitionImage(
                commandBuffer,
                target.Image,
                VkImageLayout.TransferSrcOptimal,
                VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags.TransferBit,
                VkPipelineStageFlags.FragmentShaderBit,
                VkAccessFlags.TransferReadBit,
                VkAccessFlags.ShaderReadBit
            );
            commandBuffer.End();
            _queue.Submit([], [], [commandBuffer], [], VkFence.NullHandle);
            _device.WaitIdle();
            target.CurrentLayout = VkImageLayout.ShaderReadOnlyOptimal;
        }
        finally
        {
            _device.FreeCommandBuffers(_commandPool, [commandBuffer]);
        }

        // Logically-ordered RGBA8: swizzle when the surface format stores B first.
        return SwizzleReadback(target.Format, byteCount);
    }

    /// <summary>
    /// Creates one post-FX pipeline: a fullscreen triangle with NO vertex input (positions
    /// come from gl_VertexIndex), opaque colour, no depth, against the shared pipeline
    /// layout (set 0 = source sampler; 32-byte push = <c>vec4 a, vec4 b</c> at offset 0).
    /// AOT-safe: vertex input built explicitly empty, no reflection.
    /// </summary>
    internal unsafe VkPipeline CreatePostFxPipeline(ReadOnlySpan<byte> fragmentGlsl)
    {
        using var stages = new ShaderStages(
            _device,
            [
                Presets.ShaderStage.Vertex(CompileGlsl(ShadersPostFx.FullscreenVertexGlsl, ShaderKind.VertexShader)),
                Presets.ShaderStage.Fragment(CompileGlsl(fragmentGlsl, ShaderKind.FragmentShader)),
            ],
            null
        );

        var vertexInputState = new VkPipelineVertexInputStateCreateInfo
        {
            VertexBindingDescriptionCount = 0,
            VertexAttributeDescriptionCount = 0,
        };

        var depthState = new VkPipelineDepthStencilStateCreateInfo
        {
            DepthTestEnable = false,
            DepthWriteEnable = false,
            DepthCompareOp = VkCompareOp.Always,
            DepthBoundsTestEnable = false,
            StencilTestEnable = false,
            MinDepthBounds = 0f,
            MaxDepthBounds = 1f,
        };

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

    /// <summary>
    /// Records one fullscreen pass into the CURRENT block: samples <paramref name="source"/>
    /// through <paramref name="pipeline"/> and pushes <paramref name="pushBytes"/>
    /// (one <c>PostFxPush</c>: vec4 a, vec4 b). Internal seam for <see cref="PostFx"/>;
    /// no-ops on a skipped frame.
    /// </summary>
    internal void DrawPostFxPass(VkPipeline pipeline, Texture2D source, ReadOnlySpan<byte> pushBytes)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("Post-FX passes must run between BeginFrame and EndFrame.");
        if (_frameSkipped) return;

        var set = GetSet2D(source);
        _commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, pipeline);
        _commandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics, _pipelineLayout, 0, [set], []);
        _commandBuffer.PushConstants(
            _pipelineLayout,
            VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            0,
            pushBytes
        );
        _commandBuffer.Draw(3, 1, 0, 0);
        _stats.DrawCalls++;
        _stats.Vertices += 3;
    }
}
