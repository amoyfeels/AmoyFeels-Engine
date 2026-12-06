using Brutal.VulkanApi;

namespace AmoyFeels;

/// <summary>
/// Validates SPIR-V blobs before they are handed to the GPU. Used by
/// <see cref="Renderer.CreateMaterialFromSpirv"/> (and testable headless — it touches no
/// GPU state), so garbage input fails fast with a clear message instead of a driver crash.
/// </summary>
public static class Spirv
{
    /// <summary>The SPIR-V magic number (0x07230203, little-endian in the file).</summary>
    public const uint Magic = 0x07230203;

    /// <summary>
    /// Throws <see cref="ArgumentException"/> unless <paramref name="code"/> looks like a
    /// SPIR-V module: at least a 5-word header, a length that is a multiple of 4 bytes,
    /// and the magic word in the first word. (Structural validation only — the driver
    /// still does the real parse at pipeline creation.)
    /// </summary>
    public static void Validate(ReadOnlySpan<byte> code)
    {
        if (code.Length < 5 * sizeof(uint))
            throw new ArgumentException($"SPIR-V code is too short ({code.Length} bytes; a module needs at least a 5-word header).", nameof(code));
        if (code.Length % sizeof(uint) != 0)
            throw new ArgumentException($"SPIR-V code length {code.Length} is not a multiple of 4 bytes.", nameof(code));
        var magic = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(code);
        if (magic != Magic)
            throw new ArgumentException($"Not SPIR-V: first word 0x{magic:X8} is not the magic number 0x{Magic:X8}.", nameof(code));
    }
}

/// <summary>
/// A custom 2D sprite material: your own GLSL FRAGMENT shader (the vertex shader stays the
/// engine's — see <see cref="Shaders2D"/> for the exact interface contract) compiled to a
/// pipeline variant with its own <see cref="BlendMode"/> and a 64-byte
/// <see cref="Params"/> block.
///
/// Create via <see cref="Renderer.CreateMaterial"/> (GLSL at runtime, compiled with
/// ShaderC) or <see cref="FromSpirv"/> (precompiled SPIR-V — the shipping path: no
/// compiler needed at runtime, and shaders can be validated offline. Precompile with the
/// Vulkan SDK: <c>glslangValidator -V shader.frag -o shader.frag.spv</c>, or
/// <c>glslc shader.frag -o shader.frag.spv</c>).
///
/// Draw with <see cref="Renderer.DrawSprite(Material2D, Texture2D, in Sprite2D)"/> (one
/// texture) or the two-texture overload (e.g. sprite + palette strip). Sprites drawn with
/// a material carry the MATERIAL's blend mode; <see cref="Sprite2D.Blend"/> is ignored.
///
/// Lifetime: materials are destroyed by their own <see cref="Dispose"/> or automatically
/// when the owning <see cref="Renderer"/> is disposed — a material must not outlive its
/// renderer.
/// </summary>
public sealed class Material2D : IDisposable
{
    /// <summary>
    /// Per-material parameters pushed with every draw run (GLSL: pc.params[0..3]).
    /// A mutable field: assign slots with <c>material.Params[i] = new float4(...)</c>.
    /// Snapshotted at batch-flush time.
    /// </summary>
    public MaterialParams Params;

    /// <summary>The blend mode this material's pipeline was created with.</summary>
    public BlendMode Blend { get; }

    /// <summary>
    /// True when the fragment samples a SECOND texture (set 1, e.g. a palette strip) —
    /// such materials must be drawn with the two-texture <c>DrawSprite</c> overload.
    /// </summary>
    public bool UsesSecondTexture { get; }

    /// <summary>False after <see cref="Dispose"/>.</summary>
    public bool IsDisposed => _disposed;

    internal VkPipeline Pipeline;

    private readonly Renderer _owner;
    private bool _disposed;

    internal Material2D(Renderer owner, BlendMode blend, bool usesSecondTexture)
    {
        _owner = owner;
        Blend = blend;
        UsesSecondTexture = usesSecondTexture;
    }

    /// <summary>
    /// Creates a material from a precompiled SPIR-V FRAGMENT shader — see
    /// <see cref="Renderer.CreateMaterialFromSpirv"/>. The code is structurally validated
    /// (<see cref="Spirv.Validate"/>) before any GPU work, so garbage fails fast.
    /// </summary>
    public static Material2D FromSpirv(
        Renderer renderer,
        byte[] fragmentSpirv,
        BlendMode blend = BlendMode.Alpha,
        bool usesSecondTexture = false)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(fragmentSpirv);
        return renderer.CreateMaterialFromSpirv(fragmentSpirv, blend, usesSecondTexture);
    }

    /// <summary>Releases the material. Its pipeline is destroyed after any recorded GPU work
    /// that could reference it has completed. Safe to call twice, including inside a frame.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _owner.DestroyMaterial(this);
    }
}
