using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal;
using Brutal.Memory;
using Brutal.ShaderCApi;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// The style-agnostic 2D sprite path of the renderer (partial part of <see cref="Renderer"/>).
///
/// Usage: inside an open frame, call <see cref="Begin2D"/>, any number of
/// <see cref="DrawSprite"/>, then <see cref="End2D"/> (before <c>EndFrame</c>). Sprites are
/// BATCHED — one dynamic vertex/index buffer per frame chunk — and drawn with ascending
/// <see cref="Sprite2D.Layer"/>, call order within a layer. Alpha is STRAIGHT
/// (SrcAlpha/OneMinusSrcAlpha). No depth: ordering is entirely by layer + call order.
///
/// Art-style agnostic by construction: sampling is per-texture (<see cref="SetFilter"/>) so
/// a Nearest-filtered pixel sprite and a Linear-filtered painted background coexist in one
/// frame, and <see cref="OrthoCamera2D.PixelPerfect"/> snaps sprite origins to whole screen
/// pixels for crisp pixel art while non-pixel-perfect cameras scale smoothly at any resolution.
///
/// World is Y-UP; vertices are generated in screen pixels and projected by an ortho matrix
/// built from the window size (Vulkan clip is y-down, which the screen-pixel mapping matches
/// directly). Rotation is clockwise on screen around <see cref="Sprite2D.Origin"/>.
///
/// AOT NOTE: the sprite vertex input is built explicitly (stride 40: pos/uv/color/effects) — the
/// reflection-free rule, see <see cref="Renderer"/>'s class doc.
/// </summary>
public sealed partial class Renderer
{
    /// <summary>vec2 position (screen px) + vec2 uv + vec4 color + vec2 effects (flash, desaturate).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SpriteVertex
    {
        public float2 Position;
        public float2 Uv;
        public float4 Color;
        public float2 Effects;
    }

    private struct SpriteQueued
    {
        public Texture2D Texture;
        public Texture2D? Texture2;
        public Material2D? Material;
        public Sprite2D Sprite;
        public int Sequence;
        public ScissorRect Scissor;
        public bool IsQuad;
        public float2 C0;
        public float2 C1;
        public float2 C2;
        public float2 C3;
    }

    private struct SpritePush
    {
        public float4x4 Proj;
    }

    private const int SpriteVertexStride = 40;
    private const int MaxSpritesPerFlush = 2048;

    private bool _sprite2DReady;
    private readonly VkSampler[] _texture2DSamplers = new VkSampler[6];
    private readonly VkPipeline[] _spritePipelines = new VkPipeline[5];
    private VkBuffer _spriteVertexBuffer;
    private VmaAllocation _spriteVertexAllocation;
    private VkBuffer _spriteIndexBuffer;
    private VmaAllocation _spriteIndexAllocation;
    private unsafe SpriteVertex* _spriteVertexPtr;
    private unsafe uint* _spriteIndexPtr;

    // Per-frame write cursor (quads): every flush claims its OWN region of the batch
    // buffers, because the GPU reads a recorded draw's vertex data at SUBMIT time — a
    // later flush overwriting an earlier region clobbers earlier draws (multi-block
    // frames and >MaxSpritesPerFlush batches both hit this). Reset each BeginFrame
    // after the frame fence wait; growth retires the old buffers (see
    // EnsureSpriteQuadCapacity) instead of rebinding recorded draws.
    private int _spriteQuadCursor;
    private int _spriteQuadCapacity;
    private readonly List<(VkBuffer VertexBuffer, VmaAllocation VertexAllocation, VkBuffer IndexBuffer, VmaAllocation IndexAllocation)> _retiredSpriteBuffers = [];

    private readonly List<SpriteQueued> _sprites = [];
    private bool _spriteActive;
    private bool _spriteSkip;
    private int _spriteSequence;
    private float _spriteCamX;
    private float _spriteCamY;
    private float _spriteScaleX;
    private float _spriteScaleY;
    private float _spriteHalfW;
    private float _spriteHalfH;
    private float _spriteCamRot;
    private float _spriteCamCos = 1f;
    private float _spriteCamSin;
    private bool _spritePixelPerfect;
    private float4x4 _spriteProj;

    /// <summary>
    /// Sets how <paramref name="texture"/> is sampled by the 2D sprite path. Default is
    /// <see cref="TextureFilter.Linear"/>. Immediate and free; call any time outside a draw.
    /// </summary>
    public void SetFilter(Texture2D texture, TextureFilter filter)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        ArgumentNullException.ThrowIfNull(texture);
        texture.Filter = filter;
    }

    /// <summary>
    /// Sets how <paramref name="texture"/> addresses UVs outside 0..1 in the 2D sprite path
    /// (default <see cref="TextureWrap.ClampToEdge"/> — keep it for atlas textures).
    /// Immediate and free; call any time outside a draw. Like <see cref="SetFilter"/>, this
    /// is state only — the matching sampler set was preallocated at texture creation.
    /// </summary>
    public void SetWrap(Texture2D texture, TextureWrap wrap)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        ArgumentNullException.ThrowIfNull(texture);
        texture.Wrap = wrap;
    }

    /// <summary>
    /// Begins a 2D sprite batch inside the open frame. Sprites queue until
    /// <see cref="End2D"/>, which sorts them (ascending <see cref="Sprite2D.Layer"/>, call
    /// order within a layer) and draws them in one or few batched draw calls.
    /// </summary>
    public void Begin2D(OrthoCamera2D camera)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_frameOpen) throw new InvalidOperationException("Begin2D must be called between BeginFrame and EndFrame.");
        ArgumentNullException.ThrowIfNull(camera);
        if (camera.ViewSize.X <= 0 || camera.ViewSize.Y <= 0)
            throw new ArgumentException("OrthoCamera2D.ViewSize must be positive.", nameof(camera));

        _spriteActive = true;
        _spriteSkip = _frameSkipped;
        _sprites.Clear();
        _spriteSequence = 0;
        if (_spriteSkip)
            return;

        // Visible world area = ViewSize / Zoom, mapped onto the whole render area: the
        // window normally, or the enclosing render target between BeginTarget/EndTarget.
        var zoom = camera.EffectiveZoom;
        if (zoom <= 0)
            throw new ArgumentException("OrthoCamera2D.Zoom must be positive.", nameof(camera));

        var width = _renderWidth;
        var height = _renderHeight;
        _spriteCamX = camera.Position.X;
        _spriteCamY = camera.Position.Y;
        _spriteScaleX = width * zoom / camera.ViewSize.X;
        _spriteScaleY = height * zoom / camera.ViewSize.Y;
        _spriteHalfW = width * 0.5f;
        _spriteHalfH = height * 0.5f;
        _spriteCamRot = camera.Rotation;
        if (_spriteCamRot != 0f)
        {
            _spriteCamCos = MathF.Cos(-_spriteCamRot);
            _spriteCamSin = MathF.Sin(-_spriteCamRot);
        }
        else
        {
            _spriteCamCos = 1f;
            _spriteCamSin = 0f;
        }
        _spritePixelPerfect = camera.PixelPerfect;

        // Screen px (y-down) → Vulkan clip: y=0 (top) → NDC −1 (Vulkan's top), y=H → +1.
        // CreateOrthographicOffCenter(left, right, bottom, top) maps bottom→−1, top→+1,
        // so bottom=0, top=height. Swapped args once — mirrored every scene; the
        // orientation guard below exists so that never returns silently.
        _spriteProj = BuildSpriteProjection(width, height);
    }

    private static float4x4 BuildSpriteProjection(int width, int height) =>
        float4x4.CreateOrthographicOffCenter(0, width, 0, height, 0, 1);

    /// <summary>
    /// Regression guard: throws unless y=0 (top) maps to NDC −1 and y=height to +1 in
    /// the 2D projection. Used by the demo selftest; cheap enough to call whenever.
    /// </summary>
    public void VerifySpriteProjectionOrientation(int width, int height)
    {
        var proj = BuildSpriteProjection(width, height);
        var top = float4.Transform(new float4(0, 0, 0, 1), proj);
        var bottom = float4.Transform(new float4(0, height, 0, 1), proj);
        if (top.Y >= 0 || bottom.Y <= 0)
            throw new InvalidOperationException(
                $"2D projection orientation broken: top maps to NDC y {top.Y}, bottom to {bottom.Y} (expected -1 / +1).");
    }

    /// <summary>Allocates one combined-image-sampler descriptor set for a texture + sampler pair.</summary>
    private VkDescriptorSet AllocateTextureSet(DescriptorPoolEx pool, Texture2D texture, VkSampler sampler)
    {
        unsafe
        {
            var set = _device.AllocateDescriptorSet(pool, _textureSetLayout);
            var imageInfo = new VkDescriptorImageInfo
            {
                Sampler = sampler,
                ImageView = texture.View,
                ImageLayout = VkImageLayout.ShaderReadOnlyOptimal,
            };
            var write = new VkWriteDescriptorSet
            {
                DstSet = set,
                DstBinding = 0,
                DstArrayElement = 0,
                DescriptorCount = 1,
                DescriptorType = VkDescriptorType.CombinedImageSampler,
                ImageInfo = &imageInfo,
            };
            _device.UpdateDescriptorSets([write], []);
            return set;
        }
    }

    /// <summary>Index of a texture's 2D descriptor set: (int)Wrap * 2 + (Filter == Nearest ? 1 : 0).</summary>
    internal static int TextureSetIndex(Texture2D texture) =>
        (int)texture.Wrap * 2 + (texture.Filter == TextureFilter.Nearest ? 1 : 0);

    /// <summary>The preallocated 2D descriptor set for the texture's current filter and wrap.</summary>
    internal VkDescriptorSet GetSet2D(Texture2D texture) => texture.Sets2D[TextureSetIndex(texture)];

    private VkSampler Create2DSampler(VkFilter filter, VkSamplerAddressMode address) =>
        _device.CreateSampler(
            new VkSamplerCreateInfo
            {
                MagFilter = filter,
                MinFilter = filter,
                MipmapMode = filter == VkFilter.Nearest ? VkSamplerMipmapMode.Nearest : VkSamplerMipmapMode.Linear,
                AddressModeU = address,
                AddressModeV = address,
                AddressModeW = address,
                MinLod = 0f,
                MaxLod = 16f,
            },
            null
        );

    /// <summary>Creates the 2D samplers, batch buffers and the sprite pipeline. Called from the ctor.</summary>
    private void Init2DSupport()
    {
        unsafe
        {
            // The 2D path samples through one sampler per (filter, wrap) pair: CLAMP is the
            // atlas-safe default (a sprite's sub-rect never wrap-bleeds into the opposite
            // edge), REPEAT/MIRROR serve tiling. MaxLod is open on every sampler — a
            // single-level view clamps sampling to level 0 exactly as before, while a
            // mipmapped texture's view exposes its chain (see Texture2D.Mipmaps).
            for (var wrap = 0; wrap < 3; wrap++)
            {
                var address = (TextureWrap)wrap switch
                {
                    TextureWrap.Repeat => VkSamplerAddressMode.Repeat,
                    TextureWrap.Mirror => VkSamplerAddressMode.MirroredRepeat,
                    _ => VkSamplerAddressMode.ClampToEdge,
                };
                _texture2DSamplers[wrap * 2 + 0] = Create2DSampler(VkFilter.Linear, address);
                _texture2DSamplers[wrap * 2 + 1] = Create2DSampler(VkFilter.Nearest, address);
            }

            // One batch chunk: MaxSpritesPerFlush quads (4 verts / 6 indices each), host-visible.
            var vertexBytes = MaxSpritesPerFlush * 4 * SpriteVertexStride;
            _allocator.CreateBuffer(
                new VkBufferCreateInfo { Size = new ByteSize64((ulong)vertexBytes), Usage = VkBufferUsageFlags.VertexBufferBit },
                new VmaAllocationCreateInfo
                {
                    Usage = VmaMemoryUsage.Auto,
                    Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
                },
                out _spriteVertexBuffer,
                out _spriteVertexAllocation,
                out var vertexInfo
            );
            _spriteVertexPtr = (SpriteVertex*)vertexInfo.PMappedData;

            var indexBytes = MaxSpritesPerFlush * 6 * sizeof(uint);
            _allocator.CreateBuffer(
                new VkBufferCreateInfo { Size = new ByteSize64((ulong)indexBytes), Usage = VkBufferUsageFlags.IndexBufferBit },
                new VmaAllocationCreateInfo
                {
                    Usage = VmaMemoryUsage.Auto,
                    Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
                },
                out _spriteIndexBuffer,
                out _spriteIndexAllocation,
                out var indexInfo
            );
            _spriteIndexPtr = (uint*)indexInfo.PMappedData;
            _spriteQuadCapacity = MaxSpritesPerFlush;

            if (Unsafe.SizeOf<SpriteVertex>() != SpriteVertexStride)
                throw new InvalidOperationException("SpriteVertex layout changed; update the explicit vertex input descriptions.");
            if (Unsafe.SizeOf<SpritePush>() > MaxPushConstantBytes)
                throw new InvalidOperationException("SpritePush exceeds the push constant range.");

            using var stages = new ShaderStages(
                _device,
                [
                    Presets.ShaderStage.Vertex(CompileGlsl(Shaders2D.SpriteVertexGlsl, ShaderKind.VertexShader)),
                    Presets.ShaderStage.Fragment(CompileGlsl(Shaders2D.SpriteFragmentGlsl, ShaderKind.FragmentShader)),
                ],
                null
            );

            // Blend state is PIPELINE state in Vulkan: one pipeline per mode, all sharing
            // the shaders and the explicit vertex input. Draw runs split on mode.
            _spritePipelines[(int)BlendMode.Alpha] = CreateSpritePipeline(stages, BlendMode.Alpha, _pipelineLayout);
            _spritePipelines[(int)BlendMode.Additive] = CreateSpritePipeline(stages, BlendMode.Additive, _pipelineLayout);
            _spritePipelines[(int)BlendMode.Multiply] = CreateSpritePipeline(stages, BlendMode.Multiply, _pipelineLayout);
            _spritePipelines[(int)BlendMode.PremultipliedAlpha] = CreateSpritePipeline(stages, BlendMode.PremultipliedAlpha, _pipelineLayout);
            _spritePipelines[(int)BlendMode.Erase] = CreateSpritePipeline(stages, BlendMode.Erase, _pipelineLayout);

            InitMaterialSupport();
            _sprite2DReady = true;
        }
    }

    /// <summary>
    /// Compiles GLSL to a shader module with a fresh ShaderC pass. Throws the
    /// ShaderException family (message = the compiler's own error text) on bad GLSL.
    /// </summary>
    private unsafe VkShaderModule CompileGlsl(ReadOnlySpan<byte> glsl, ShaderKind kind)
    {
        using var compiler = ShaderC.CreateCompiler();
        using var options = ShaderC.CreateCompilerOptions();
        using var spirv = compiler.Compile(glsl, kind, "shader"u8, "main"u8, options);
        return ShaderModuleExtensions.FromSpirv(
            _device,
            new ReadOnlySpan<byte>(spirv.GetBytes(), (int)spirv.GetLength()),
            null
        );
    }

    /// <summary>
    /// Builds one 2D sprite pipeline: AOT-safe explicit vertex input (stride 40: pos@0
    /// rg32f, uv@8 rg32f, color@16 rgba32f, effects@32 rg32f), no depth, dynamic
    /// viewport/scissor, and the blend state for <paramref name="blend"/>. All state is
    /// built per call so every pipeline owns fresh state (same pattern as the 3D path).
    /// Shared by the built-in blend pipelines and <see cref="Material2D"/> pipelines.
    /// </summary>
    private VkPipeline CreateSpritePipeline(ShaderStages stages, BlendMode blend, VkPipelineLayout layout)
    {
        unsafe
        {
            var vertexBinding = new VkVertexInputBindingDescription
            {
                Binding = 0,
                Stride = new ByteSize32(SpriteVertexStride),
                InputRate = VkVertexInputRate.Vertex,
            };
            var vertexAttributes = stackalloc VkVertexInputAttributeDescription[4];
            vertexAttributes[0] = new VkVertexInputAttributeDescription
            {
                Location = 0,
                Binding = 0,
                Format = VkFormat.R32G32SFloat,
                Offset = new ByteSize32(0),
            };
            vertexAttributes[1] = new VkVertexInputAttributeDescription
            {
                Location = 1,
                Binding = 0,
                Format = VkFormat.R32G32SFloat,
                Offset = new ByteSize32(8),
            };
            vertexAttributes[2] = new VkVertexInputAttributeDescription
            {
                Location = 2,
                Binding = 0,
                Format = VkFormat.R32G32B32A32SFloat,
                Offset = new ByteSize32(16),
            };
            vertexAttributes[3] = new VkVertexInputAttributeDescription
            {
                Location = 3,
                Binding = 0,
                Format = VkFormat.R32G32SFloat,
                Offset = new ByteSize32(32),
            };
            var vertexInputState = new VkPipelineVertexInputStateCreateInfo
            {
                VertexBindingDescriptionCount = 1,
                VertexBindingDescriptions = &vertexBinding,
                VertexAttributeDescriptionCount = 4,
                VertexAttributeDescriptions = vertexAttributes,
            };

            // No depth: sprites order by layer + call order. Depth format still declared to
            // match the frame's rendering block (which carries a depth attachment).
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

            // Blend state is pipeline state: explicit 2D-correct Porter-Duff attachments
            // (BRUTAL's 3D Presets.BlendState clobbers destination alpha and ignores src alpha on Additive/Multiply).
            const VkColorComponentFlags allChannels =
                VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit;
            var blendAttachment = blend switch
            {
                BlendMode.Alpha => new VkPipelineColorBlendAttachmentState
                {
                    BlendEnable = true,
                    SrcColorBlendFactor = VkBlendFactor.SrcAlpha,
                    DstColorBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                    ColorBlendOp = VkBlendOp.Add,
                    SrcAlphaBlendFactor = VkBlendFactor.One,
                    DstAlphaBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                    AlphaBlendOp = VkBlendOp.Add,
                    ColorWriteMask = allChannels,
                },
                BlendMode.Additive => new VkPipelineColorBlendAttachmentState
                {
                    BlendEnable = true,
                    SrcColorBlendFactor = VkBlendFactor.SrcAlpha,
                    DstColorBlendFactor = VkBlendFactor.One,
                    ColorBlendOp = VkBlendOp.Add,
                    SrcAlphaBlendFactor = VkBlendFactor.Zero,
                    DstAlphaBlendFactor = VkBlendFactor.One,
                    AlphaBlendOp = VkBlendOp.Add,
                    ColorWriteMask = allChannels,
                },
                BlendMode.Multiply => new VkPipelineColorBlendAttachmentState
                {
                    BlendEnable = true,
                    SrcColorBlendFactor = VkBlendFactor.DstColor,
                    DstColorBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                    ColorBlendOp = VkBlendOp.Add,
                    SrcAlphaBlendFactor = VkBlendFactor.Zero,
                    DstAlphaBlendFactor = VkBlendFactor.One,
                    AlphaBlendOp = VkBlendOp.Add,
                    ColorWriteMask = allChannels,
                },
                BlendMode.PremultipliedAlpha => new VkPipelineColorBlendAttachmentState
                {
                    BlendEnable = true,
                    SrcColorBlendFactor = VkBlendFactor.One,
                    DstColorBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                    ColorBlendOp = VkBlendOp.Add,
                    SrcAlphaBlendFactor = VkBlendFactor.One,
                    DstAlphaBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                    AlphaBlendOp = VkBlendOp.Add,
                    ColorWriteMask = allChannels,
                },
                BlendMode.Erase => new VkPipelineColorBlendAttachmentState
                {
                    BlendEnable = true,
                    SrcColorBlendFactor = VkBlendFactor.Zero,
                    DstColorBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                    ColorBlendOp = VkBlendOp.Add,
                    SrcAlphaBlendFactor = VkBlendFactor.Zero,
                    DstAlphaBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                    AlphaBlendOp = VkBlendOp.Add,
                    ColorWriteMask = allChannels,
                },
                _ => throw new ArgumentOutOfRangeException(nameof(blend), blend, "Unknown blend mode."),
            };
            var blendState = new VkPipelineColorBlendStateCreateInfo
            {
                AttachmentCount = 1,
                Attachments = &blendAttachment,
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
                    ColorBlendState = &blendState,
                    DepthStencilState = &depthState,
                    DynamicState = &dynamicState,
                    Layout = layout,
                },
                null
            );
        }
    }
}
