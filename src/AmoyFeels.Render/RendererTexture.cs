using System.Runtime.InteropServices;
using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Textured materials: texture upload (RGBA8 → VMA image via staging buffer) and the
/// textured draw path. Part of <see cref="Renderer"/>.
///
/// Descriptors: set 0, binding 0 is one combined image sampler (see the textured shaders).
/// Each texture owns one descriptor set from the renderer's pool; textures are destroyed
/// with the renderer (see <see cref="Texture2D"/>).
///
/// COLOUR CONTRACT (identical on every conformant driver — KosmicKrisp and MoltenVK
/// verified byte-identical): CPU pixels are logical RGBA8 and land in R8G8B8A8_UNORM
/// images byte-for-byte, so an uploaded red draws red everywhere. Attachments use the
/// surface format (B8G8R8A8_UNORM preferred at init), and readback swizzles per the
/// target's actual format so captured bytes are always logical RGBA — "what the surface
/// stores" with the byte order swizzled away, as documented on
/// <see cref="Renderer.Readback"/>.
/// </summary>
public sealed partial class Renderer
{
    private const int SetsPerTexture = 7;

    private unsafe TextureDescriptorPool AcquireTexturePool()
    {
        foreach (var entry in _texturePools)
        {
            if (entry.FreeSets >= SetsPerTexture)
                return entry;
        }

        var capacity = MaxTextures * SetsPerTexture;
        Span<VkDescriptorPoolSize> poolSizes =
        [
            new VkDescriptorPoolSize
            {
                Type = VkDescriptorType.CombinedImageSampler,
                DescriptorCount = capacity,
            },
        ];
        var poolInfo = new DescriptorPoolEx.CreateInfo
        {
            MaxSets = capacity,
            Flags = VkDescriptorPoolCreateFlags.FreeDescriptorSetBit,
            PoolSizes = poolSizes,
        };
        var created = new TextureDescriptorPool(_device.CreateDescriptorPool(poolInfo, null), capacity);
        _texturePools.Add(created);
        return created;
    }

    private void InitTextureSupport()
    {
        unsafe
        {
            _ = AcquireTexturePool();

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
    /// <c>Dispose</c>, not after. Not thread-safe.
    /// <para>
    /// TIMING RULE: creation is ILLEGAL inside an open frame (between BeginFrame/EndFrame
    /// or BeginTarget/EndTarget) — the upload commands would interleave with the frame's
    /// own. Pre-warm every texture (font atlases, UI skins, placeholder art) BEFORE the
    /// first frame, or between frames; live updates of an existing texture use
    /// <c>UpdateTexture2D</c> instead. Calling this inside a frame throws
    /// <see cref="InvalidOperationException"/>.
    /// </para>
    /// </summary>
    public unsafe Texture2D CreateTexture2D(int width, int height, byte[] rgba, bool mipmaps = false)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("CreateTexture2D must be called outside BeginFrame/EndFrame.");
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Texture dimensions must be positive.");
        if (rgba.Length < width * height * 4)
            throw new ArgumentException("RGBA8 data is smaller than width * height * 4.", nameof(rgba));

        var texture = new Texture2D(width, height) { Mipmaps = mipmaps };

        // Mip chain (optional): the deterministic CPU box filter — level 0 is the caller's
        // pixels, each level below averages 2×2 blocks. GPU blits would do; the CPU chain is
        // identical on every implementation and runs once at load. Without mips the texture
        // keeps exactly one level and samples level 0, byte-identical to before.
        var levels = 1;
        var mipChain = mipmaps ? BuildMipChain(rgba, width, height, out levels) : null;
        ReadOnlySpan<byte> source = mipChain ?? rgba;

        var imageResult = _allocator.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = VkFormat.R8G8B8A8UNorm,
                Extent = new VkExtent3D(width, height, 1),
                MipLevels = levels,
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
                    LevelCount = levels,
                    LayerCount = 1,
                },
            },
            null
        );

        // Staging buffer → one-shot copy → shader-read layout.
        var byteCount = source.Length;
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
        source.Slice(0, byteCount).CopyTo(new Span<byte>((void*)stagingInfo.PMappedData, byteCount));
        _allocator.FlushAllocation(stagingAllocation, ByteSize.Zero, new ByteSize64((ulong)byteCount));

        var commandBuffer = _device.AllocateCommandBuffer(
            new VkCommandBufferAllocateInfo { CommandPool = _commandPool, Level = VkCommandBufferLevel.Primary }
        );
        try
        {
            commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

            TransitionImage(
                commandBuffer,
                image,
                VkImageLayout.Undefined,
                VkImageLayout.TransferDstOptimal,
                VkPipelineStageFlags.TopOfPipeBit,
                VkPipelineStageFlags.TransferBit,
                VkAccessFlags.None,
                VkAccessFlags.TransferWriteBit,
                levelCount: levels
            );

            var regions = BuildCopyRegions(width, height, levels);
            commandBuffer.CopyBufferToImage(stagingBuffer, image, VkImageLayout.TransferDstOptimal, regions);

            TransitionImage(
                commandBuffer,
                image,
                VkImageLayout.TransferDstOptimal,
                VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags.TransferBit,
                VkPipelineStageFlags.FragmentShaderBit,
                VkAccessFlags.TransferWriteBit,
                VkAccessFlags.ShaderReadBit,
                levelCount: levels
            );

            commandBuffer.End();
            _queue.Submit([], [], [commandBuffer], [], VkFence.NullHandle);
            _device.WaitIdle();
        }
        finally
        {
            _device.FreeCommandBuffers(_commandPool, [commandBuffer]);
            _allocator.DestroyBuffer(stagingBuffer, stagingAllocation);
        }

        // One descriptor set per texture + 6 2D (filter, wrap) sets from a growable pool.
        var poolEntry = AcquireTexturePool();
        texture.DescriptorPool = poolEntry.Pool;
        try
        {
            texture.Set = AllocateTextureSet(poolEntry.Pool, texture, _textureSampler);
            poolEntry.FreeSets--;
            for (var i = 0; i < texture.Sets2D.Length; i++)
            {
                texture.Sets2D[i] = AllocateTextureSet(poolEntry.Pool, texture, _texture2DSamplers[i]);
                poolEntry.FreeSets--;
            }
        }
        catch
        {
            FreeTextureDescriptors(texture);
            _allocator.DestroyImage(texture.Image, texture.Allocation);
            _device.DestroyImageView(texture.View, null);
            throw;
        }

        _textures.Add(texture);
        return texture;
    }

    /// <summary>
    /// Destroys a texture (or <see cref="RenderTarget2D"/>) early and returns its descriptor
    /// sets to the pool. Must be called outside BeginFrame/EndFrame. Safe to call twice.
    /// </summary>
    public void DestroyTexture2D(Texture2D texture)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (_frameOpen) throw new InvalidOperationException("DestroyTexture2D must be called outside BeginFrame/EndFrame.");
        ArgumentNullException.ThrowIfNull(texture);
        if (texture is RenderTarget2D target)
        {
            DestroyRenderTarget(target);
            return;
        }
        if (!_textures.Remove(texture))
            return;

        _device.WaitIdle();
        FreeTextureDescriptors(texture);
        _allocator.DestroyImage(texture.Image, texture.Allocation);
        _device.DestroyImageView(texture.View, null);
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

        if (rgba.Length < texture.Width * texture.Height * 4)
            throw new ArgumentException("RGBA8 data is smaller than width * height * 4.", nameof(rgba));

        // Mipmapped textures re-upload the WHOLE chain — level 0 from the caller, the rest
        // regenerated by the same deterministic box filter creation uses (an update that
        // touched only level 0 would leave the chain sampling stale pixels).
        var levels = 1;
        byte[]? mipChain = null;
        if (texture.Mipmaps)
            mipChain = BuildMipChain(rgba, texture.Width, texture.Height, out levels);
        ReadOnlySpan<byte> source = mipChain;
        if (mipChain is null)
            source = rgba.Slice(0, texture.Width * texture.Height * 4);
        var byteCount = source.Length;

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
        source.Slice(0, byteCount).CopyTo(new Span<byte>((void*)stagingInfo.PMappedData, byteCount));
        _allocator.FlushAllocation(stagingAllocation, ByteSize.Zero, new ByteSize64((ulong)byteCount));

        var commandBuffer = _device.AllocateCommandBuffer(
            new VkCommandBufferAllocateInfo { CommandPool = _commandPool, Level = VkCommandBufferLevel.Primary }
        );
        try
        {
            commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

            TransitionImage(
                commandBuffer,
                texture.Image,
                VkImageLayout.ShaderReadOnlyOptimal,
                VkImageLayout.TransferDstOptimal,
                VkPipelineStageFlags.FragmentShaderBit,
                VkPipelineStageFlags.TransferBit,
                VkAccessFlags.ShaderReadBit,
                VkAccessFlags.TransferWriteBit,
                levelCount: levels
            );

            var regions = BuildCopyRegions(texture.Width, texture.Height, levels);
            commandBuffer.CopyBufferToImage(stagingBuffer, texture.Image, VkImageLayout.TransferDstOptimal, regions);

            TransitionImage(
                commandBuffer,
                texture.Image,
                VkImageLayout.TransferDstOptimal,
                VkImageLayout.ShaderReadOnlyOptimal,
                VkPipelineStageFlags.TransferBit,
                VkPipelineStageFlags.FragmentShaderBit,
                VkAccessFlags.TransferWriteBit,
                VkAccessFlags.ShaderReadBit,
                levelCount: levels
            );

            commandBuffer.End();
            _queue.Submit([], [], [commandBuffer], [], VkFence.NullHandle);
            _device.WaitIdle();
        }
        finally
        {
            _device.FreeCommandBuffers(_commandPool, [commandBuffer]);
            _allocator.DestroyBuffer(stagingBuffer, stagingAllocation);
        }
    }


    /// <summary>
    /// Packs a mip chain (level 0 first, each level below the 2×2 box average of the one
    /// above) with the CPU — deterministic on every implementation, at load cost only.
    /// Odd sizes clamp at the edge, so every level is exactly ceil(w/2) × ceil(h/2)…
    /// actually max(1, ⌊/2⌋) per axis, matching the copy regions BuildCopyRegions emits.
    /// </summary>
    private static byte[] BuildMipChain(ReadOnlySpan<byte> rgba, int width, int height, out int levels)
    {
        levels = 1;
        long total = (long)width * height * 4;
        var w = width;
        var h = height;
        while (w > 1 || h > 1)
        {
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
            total += (long)w * h * 4;
            levels++;
        }

        var packed = new byte[(int)total];
        rgba.Slice(0, width * height * 4).CopyTo(packed);

        var srcOffset = 0;
        var dstOffset = width * height * 4;
        w = width;
        h = height;
        while (w > 1 || h > 1)
        {
            var nw = Math.Max(1, w / 2);
            var nh = Math.Max(1, h / 2);
            for (var y = 0; y < nh; y++)
            {
                for (var x = 0; x < nw; x++)
                {
                    var r = 0;
                    var g = 0;
                    var b = 0;
                    var a = 0;
                    for (var dy = 0; dy < 2; dy++)
                    {
                        for (var dx = 0; dx < 2; dx++)
                        {
                            var sx = Math.Min(x * 2 + dx, w - 1);
                            var sy = Math.Min(y * 2 + dy, h - 1);
                            var si = srcOffset + (sy * w + sx) * 4;
                            r += packed[si];
                            g += packed[si + 1];
                            b += packed[si + 2];
                            a += packed[si + 3];
                        }
                    }
                    var di = dstOffset + (y * nw + x) * 4;
                    packed[di] = (byte)((r + 2) / 4);
                    packed[di + 1] = (byte)((g + 2) / 4);
                    packed[di + 2] = (byte)((b + 2) / 4);
                    packed[di + 3] = (byte)((a + 2) / 4);
                }
            }
            srcOffset = dstOffset;
            dstOffset += nw * nh * 4;
            w = nw;
            h = nh;
        }
        return packed;
    }

    /// <summary>One tightly packed copy region per mip level, offsets following the packed chain.</summary>
    private static VkBufferImageCopy[] BuildCopyRegions(int width, int height, int levels)
    {
        var regions = new VkBufferImageCopy[levels];
        long offset = 0;
        var w = width;
        var h = height;
        for (var level = 0; level < levels; level++)
        {
            regions[level] = new VkBufferImageCopy
            {
                BufferOffset = new ByteSize64((ulong)offset),
                ImageSubresource = new VkImageSubresourceLayers
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    MipLevel = level,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
                ImageExtent = new VkExtent3D(w, h, 1),
            };
            offset += (long)w * h * 4;
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        return regions;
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
