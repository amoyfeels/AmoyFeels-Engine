using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal;
using Brutal.ShaderCApi;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Material side of the 2D sprite path (partial part of <see cref="Renderer"/>):
/// <see cref="Material2D"/> creation and teardown.
///
/// A material is a pipeline variant: the engine's sprite VERTEX shader + your FRAGMENT
/// shader (the interface contract lives on <see cref="Shaders2D"/>), the material's
/// <see cref="BlendMode"/>, and a 64-byte <see cref="MaterialParams"/> block pushed after
/// the projection matrix (GLSL: vec4 params[4] at offsets 64..127).
///
/// Descriptor sets for material pipelines: set 0 = the sprite's texture, set 1 = the
/// OPTIONAL second texture (palette strips and the like), bound through the two-texture
/// DrawSprite overload. Single-texture materials declare only set 0 in their fragment
/// shader and never see set 1. Both sets are ordinary per-texture descriptor sets
/// (<see cref="Texture2D"/> owns them), so no extra allocation happens per material.
/// </summary>
public sealed partial class Renderer
{
    /// <summary>
    /// Push block for material draws: mat4 proj (offset 0, same as the built-in path) plus
    /// the material's params (offset 64). 128 bytes = the whole guaranteed push range.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MaterialPush
    {
        public float4x4 Proj;
        public MaterialParams Params;
    }

    private VkPipelineLayout _materialPipelineLayout;
    private readonly List<SdfFont> _textFonts = [];

    /// <summary>SdfFont registers itself so its atlas pages upload at BeginFrame — the only
    /// frame-legal moment (CreateTexture2D/UpdateTexture2D throw inside a frame).</summary>
    internal void RegisterTextFont(SdfFont font)
    {
        if (!_textFonts.Contains(font))
            _textFonts.Add(font);
    }

    internal void UnregisterTextFont(SdfFont font) => _textFonts.Remove(font);
    private readonly List<Material2D> _materials = [];
    private readonly List<Material2D> _retiredMaterials = [];
    private bool _materialReady;

    /// <summary>
    /// Creates a custom material from GLSL FRAGMENT source (compiled now, at runtime,
    /// with ShaderC — a bad shader throws the ShaderException family whose message is the
    /// compiler's own error text). See <see cref="Shaders2D"/> for the required fragment
    /// interface, and <see cref="CreateMaterialFromSpirv"/> for the precompiled path.
    /// </summary>
    /// <param name="fragmentGlsl">The fragment shader (see <see cref="Shaders2D"/> for the contract).</param>
    /// <param name="blend">Blend mode for this material's pipeline (default straight alpha).</param>
    /// <param name="usesSecondTexture">
    /// True when the fragment samples a second texture at set 1 (drawn via the two-texture
    /// <c>DrawSprite</c> overload).
    /// </param>
    public Material2D CreateMaterial(
        ReadOnlySpan<byte> fragmentGlsl,
        BlendMode blend = BlendMode.Alpha,
        bool usesSecondTexture = false)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (fragmentGlsl.IsEmpty)
            throw new ArgumentException("Fragment GLSL is empty.", nameof(fragmentGlsl));

        using var stages = new ShaderStages(
            _device,
            [
                Presets.ShaderStage.Vertex(CompileGlsl(Shaders2D.SpriteVertexGlsl, ShaderKind.VertexShader)),
                Presets.ShaderStage.Fragment(CompileGlsl(fragmentGlsl, ShaderKind.FragmentShader)),
            ],
            null
        );
        return FinishMaterial(stages, blend, usesSecondTexture);
    }

    /// <summary>
    /// Creates a custom material from a PRECOMPILED SPIR-V fragment shader — the shipping
    /// path: no compiler needed at runtime and shaders can be validated offline. Precompile
    /// with the Vulkan SDK: <c>glslangValidator -V shader.frag -o shader.frag.spv</c> or
    /// <c>glslc shader.frag -o shader.frag.spv</c>. The blob is structurally validated
    /// (<see cref="Spirv.Validate"/>) before any GPU work, so garbage fails fast with
    /// <see cref="ArgumentException"/>.
    /// </summary>
    public Material2D CreateMaterialFromSpirv(
        ReadOnlySpan<byte> fragmentSpirv,
        BlendMode blend = BlendMode.Alpha,
        bool usesSecondTexture = false)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        Spirv.Validate(fragmentSpirv);

        using var stages = new ShaderStages(
            _device,
            [
                Presets.ShaderStage.Vertex(CompileGlsl(Shaders2D.SpriteVertexGlsl, ShaderKind.VertexShader)),
                Presets.ShaderStage.Fragment(ShaderModuleExtensions.FromSpirv(_device, fragmentSpirv, null)),
            ],
            null
        );
        return FinishMaterial(stages, blend, usesSecondTexture);
    }

    private Material2D FinishMaterial(ShaderStages stages, BlendMode blend, bool usesSecondTexture)
    {
        var pipeline = CreateSpritePipeline(stages, blend, _materialPipelineLayout);
        var material = new Material2D(this, blend, usesSecondTexture) { Pipeline = pipeline };
        _materials.Add(material);
        return material;
    }

    /// <summary>Defers a disposed material's pipeline until the previous frame fence
    /// has signaled. This also covers disposal while the current frame is recording.</summary>
    internal void DestroyMaterial(Material2D material)
    {
        _materials.Remove(material);
        if (_materialReady && !_disposed)
            _retiredMaterials.Add(material);
    }

    /// <summary>Called from BeginFrame after the previous frame fence. At that point
    /// every recorded command that could reference a retired pipeline has completed.</summary>
    private void DestroyRetiredMaterials()
    {
        foreach (var material in _retiredMaterials)
            _device.DestroyPipeline(material.Pipeline, null);
        _retiredMaterials.Clear();
    }

    /// <summary>Creates the two-texture material pipeline layout. Called from Init2DSupport.</summary>
    private void InitMaterialSupport()
    {
        unsafe
        {
            if (Unsafe.SizeOf<MaterialPush>() != 128)
                throw new InvalidOperationException("MaterialPush must be exactly 128 bytes (mat4 + MaterialParams).");
            if (Unsafe.SizeOf<MaterialParams>() != MaterialParams.SizeBytes)
                throw new InvalidOperationException("MaterialParams layout changed; update GLSL's vec4 params[4] contract.");

            var pushRange = new VkPushConstantRange
            {
                StageFlags = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
                Offset = new ByteSize32(0),
                Size = new ByteSize32(MaxPushConstantBytes),
            };

            // set 0 = sprite texture, set 1 = optional second texture. Both use the same
            // one-sampler layout, so existing per-texture sets bind directly.
            _materialPipelineLayout = _device.CreatePipelineLayout(
                [_textureSetLayout, _textureSetLayout],
                [pushRange],
                null
            );
            _materialReady = true;
        }
    }

    /// <summary>Destroys remaining materials and the material pipeline layout. Called from Dispose2DSupport.</summary>
    private void DisposeMaterialSupport()
    {
        if (!_materialReady)
            return;
        _materialReady = false;

        foreach (var material in _materials)
            _device.DestroyPipeline(material.Pipeline, null);
        _materials.Clear();
        DestroyRetiredMaterials();

        _device.DestroyPipelineLayout(_materialPipelineLayout, null);
    }
}
