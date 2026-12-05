using System.Runtime.InteropServices;
using Brutal;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;

namespace AmoyFeels.Render;

/// <summary>
/// Textured materials: texture upload (RGBA8 → VMA image via staging buffer) and the
/// textured draw path. Part of <see cref="Renderer"/>.
///
/// Descriptors: set 0, binding 0 is one combined image sampler (see the textured shaders).
/// Each texture owns one descriptor set from the renderer's pool; textures are destroyed
/// with the renderer (see <see cref="Texture2D"/>).
/// </summary>
public sealed partial class Renderer
{
    private void InitTextureSupport()
    {
        unsafe
        {
            Span<VkDescriptorPoolSize> poolSizes =
            [
                new VkDescriptorPoolSize
                {
                    Type = VkDescriptorType.CombinedImageSampler,
                    DescriptorCount = MaxTextures * 3,
                },
            ];
            var poolInfo = new DescriptorPoolEx.CreateInfo
            {
                MaxSets = MaxTextures * 3,
                Flags = VkDescriptorPoolCreateFlags.FreeDescriptorSetBit,
                PoolSizes = poolSizes,
            };
            _texturePool = _device.CreateDescriptorPool(poolInfo, null);

            _textureSampler = _device.CreateSampler(
                new VkSamplerCreateInfo
                {
                    MagFilter = VkFilter.Linear,
                    MinFilter = VkFilter.Linear,
                    MipmapMode = VkSamplerMipmapMode.Linear,
                    AddressModeU = VkSamplerAddressMode.Repeat,
                    AddressModeV = VkSamplerAddressMode.Repeat,
                    AddressModeW = VkSamplerAddressMode.Repeat,
                    MinLod = 0f,
                    MaxLod = 0f,
                },
                null
            );
        }
    }

    /// <summary>
    /// Uploads RGBA8 pixel data (<paramref name="rgba"/>, tightly packed, row-major) as a
    /// sampled texture and returns its handle. Owned by this renderer: call before
    /// <c>Dispose</c>, not after. Not thread-safe; call outside an open frame.
    /// </summary>
    public unsafe Texture2D CreateTexture2D(int width, int height, byte[] rgba)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("CreateTexture2D must be called outside BeginFrame/EndFrame.");
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Texture dimensions must be positive.");
        if (rgba.Length < width * height * 4)
            throw new ArgumentException("RGBA8 data is smaller than width * height * 4.", nameof(rgba));

        var texture = new Texture2D(width, height);

        var imageResult = _allocator.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = VkFormat.R8G8B8A8UNorm,
                Extent = new VkExtent3D(width, height, 1),
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.SampledBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            },
            new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto },
            out var image,
            out var allocation,
            out _
        );
        if (imageResult != VkResult.Success)
            throw new InvalidOperationException($"VMA failed to create the texture image: {imageResult}");
        texture.Image = image;
        texture.Allocation = allocation;
        texture.View = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = VkFormat.R8G8B8A8UNorm,
                SubresourceRange = new VkImageSubresourceRange
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    LevelCount = 1,
                    LayerCount = 1,
                },
            },
            null
        );

        // Staging buffer → one-shot copy → shader-read layout.
        var byteCount = width * height * 4;
        _allocator.CreateBuffer(
            new VkBufferCreateInfo { Size = new ByteSize64((ulong)byteCount), Usage = VkBufferUsageFlags.TransferSrcBit },
            new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
            },
            out var stagingBuffer,
            out var stagingAllocation,
            out var stagingInfo
        );
        new ReadOnlySpan<byte>(rgba, 0, byteCount).CopyTo(new Span<byte>((void*)stagingInfo.PMappedData, byteCount));
        _allocator.FlushAllocation(stagingAllocation, ByteSize.Zero, new ByteSize64((ulong)byteCount));

        var commandBuffer = _device.AllocateCommandBuffer(
            new VkCommandBufferAllocateInfo { CommandPool = _commandPool, Level = VkCommandBufferLevel.Primary }
        );
        commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

        TransitionImage(
            commandBuffer,
            image,
            VkImageLayout.Undefined,
            VkImageLayout.TransferDstOptimal,
            VkPipelineStageFlags.TopOfPipeBit,
            VkPipelineStageFlags.TransferBit,
            VkAccessFlags.None,
            VkAccessFlags.TransferWriteBit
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
            ImageExtent = new VkExtent3D(width, height, 1),
        };
        commandBuffer.CopyBufferToImage(stagingBuffer, image, VkImageLayout.TransferDstOptimal, [region]);

        TransitionImage(
            commandBuffer,
            image,
            VkImageLayout.TransferDstOptimal,
            VkImageLayout.ShaderReadOnlyOptimal,
            VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.FragmentShaderBit,
            VkAccessFlags.TransferWriteBit,
            VkAccessFlags.ShaderReadBit
        );

        commandBuffer.End();
        _queue.Submit([], [], [commandBuffer], [], VkFence.NullHandle);
        _device.WaitIdle();

        _allocator.DestroyBuffer(stagingBuffer, stagingAllocation);

        // One descriptor set per texture from the shared pool.
        texture.Set = _device.AllocateDescriptorSet(_texturePool, _textureSetLayout);
        var imageInfo = new VkDescriptorImageInfo
        {
            Sampler = _textureSampler,
            ImageView = texture.View,
            ImageLayout = VkImageLayout.ShaderReadOnlyOptimal,
        };
        var write = new VkWriteDescriptorSet
        {
            DstSet = texture.Set,
            DstBinding = 0,
            DstArrayElement = 0,
            DescriptorCount = 1,
            DescriptorType = VkDescriptorType.CombinedImageSampler,
            ImageInfo = &imageInfo,
        };
        _device.UpdateDescriptorSets([write], []);

        // 2D sprite path: its own clamp-addressed sets (atlas-safe edges), one per filter.
        texture.Set2DLinear = AllocateTextureSet(texture, _texture2DLinearSampler);
        texture.Set2DNearest = AllocateTextureSet(texture, _texture2DNearestSampler);

        _textures.Add(texture);
        return texture;
    }

    /// <summary>
    /// Re-uploads RGBA8 pixel data (<paramref name="rgba"/>, tightly packed, row-major) into an
    /// existing texture — the whole image every call; partial-region updates are future work.
    /// The image handle and descriptor sets stay valid, so bound materials keep working. Like
    /// <see cref="CreateTexture2D"/>: not thread-safe, and must be called outside an open
    /// frame (it submits and waits). Render targets are refused: their layout is owned by
    /// <see cref="BeginTarget"/>/<see cref="EndTarget"/>, so a transfer round-trip would
    /// desync its bookkeeping.
    /// </summary>
    public unsafe void UpdateTexture2D(Texture2D texture, ReadOnlySpan<byte> rgba)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("UpdateTexture2D must be called outside BeginFrame/EndFrame.");
        ArgumentNullException.ThrowIfNull(texture);
        if (texture is RenderTarget2D)
            throw new ArgumentException("Render targets are written through BeginTarget/EndTarget, not uploads.", nameof(texture));

        var byteCount = texture.Width * texture.Height * 4;
        if (rgba.Length < byteCount)
            throw new ArgumentException("RGBA8 data is smaller than width * height * 4.", nameof(rgba));

        // Staging copy, then the ShaderReadOnly → TransferDst → ShaderReadOnly round-trip
        // (creation starts from Undefined instead of the first transition).
        _allocator.CreateBuffer(
            new VkBufferCreateInfo { Size = new ByteSize64((ulong)byteCount), Usage = VkBufferUsageFlags.TransferSrcBit },
            new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
            },
            out var stagingBuffer,
            out var stagingAllocation,
            out var stagingInfo
        );
        rgba.Slice(0, byteCount).CopyTo(new Span<byte>((void*)stagingInfo.PMappedData, byteCount));
        _allocator.FlushAllocation(stagingAllocation, ByteSize.Zero, new ByteSize64((ulong)byteCount));

        var commandBuffer = _device.AllocateCommandBuffer(
            new VkCommandBufferAllocateInfo { CommandPool = _commandPool, Level = VkCommandBufferLevel.Primary }
        );
        commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

        TransitionImage(
            commandBuffer,
            texture.Image,
            VkImageLayout.ShaderReadOnlyOptimal,
            VkImageLayout.TransferDstOptimal,
            VkPipelineStageFlags.FragmentShaderBit,
            VkPipelineStageFlags.TransferBit,
            VkAccessFlags.ShaderReadBit,
            VkAccessFlags.TransferWriteBit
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
            ImageExtent = new VkExtent3D(texture.Width, texture.Height, 1),
        };
        commandBuffer.CopyBufferToImage(stagingBuffer, texture.Image, VkImageLayout.TransferDstOptimal, [region]);

        TransitionImage(
            commandBuffer,
            texture.Image,
            VkImageLayout.TransferDstOptimal,
            VkImageLayout.ShaderReadOnlyOptimal,
            VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.FragmentShaderBit,
            VkAccessFlags.TransferWriteBit,
            VkAccessFlags.ShaderReadBit
        );

        commandBuffer.End();
        _queue.Submit([], [], [commandBuffer], [], VkFence.NullHandle);
        _device.WaitIdle();

        _allocator.DestroyBuffer(stagingBuffer, stagingAllocation);
    }


    /// <summary>
    /// Draws a mesh through the textured pipeline: samples <paramref name="texture"/> with
    /// the mesh's UVs (planar XZ mapping of local positions when the mesh has none) under
    /// the same lambert light as the unlit path. Tint is white.
    /// </summary>
    public void DrawTextured(Mesh mesh, float4x4 model, Texture2D texture)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("DrawTextured must be called between BeginFrame and EndFrame.");
        if (_frameSkipped)
            return;

        var gpu = GetOrCreateGpuMesh(mesh);
        _commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, _texturedPipeline);
        _commandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics, _pipelineLayout, 0, [texture.Set], []);
        _stats.TextureBinds++;

        var push = new DrawPush
        {
            Mvp = model * _viewProj,
            NormalR0 = model.X,
            NormalR1 = model.Y,
            NormalR2 = model.Z,
            Tint = new float4(1, 1, 1, 1),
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
}
