using System.Runtime.InteropServices;
using Brutal.VulkanApi;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>Which post-FX pass runs. One pipeline per kind; extend by adding a shader + entry.</summary>
public enum PostFxKind : byte
{
    /// <summary>Darkens toward the frame's edges (see <see cref="PostFxParams.Vignette"/>).</summary>
    Vignette = 0,

    /// <summary>Brightness/contrast/saturation/tint (see <see cref="PostFxParams.ColorGrade(float, float, float)"/>).</summary>
    ColorGrade = 1,

    /// <summary>Separable Gaussian blur (see <see cref="PostFxParams.Blur"/>) — expands to two passes, horizontal then vertical.</summary>
    Blur = 2,
}

/// <summary>
/// Per-effect parameters pushed to the effect's fragment shader (vec4 a, vec4 b).
/// Use the factory helpers so the meaning of each field stays with its effect.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct PostFxParams
{
    /// <summary>Effect params (meaning depends on the kind — see the factories).</summary>
    public float4 A;

    /// <summary>Effect params (meaning depends on the kind — see the factories).</summary>
    public float4 B;

    /// <summary>Vignette: <paramref name="intensity"/> 0 (off) to 1 (full), darkening starts
    /// at <paramref name="radius"/> − <paramref name="softness"/> (UV distance from centre)
    /// and reaches zero at <paramref name="radius"/>.</summary>
    public static PostFxParams Vignette(float intensity = 1f, float radius = 0.5f, float softness = 0.5f) =>
        new() { A = new float4(intensity, radius, softness, 0f), B = new float4(0f, 0f, 0f, 0f) };

    /// <summary>Colour grade without tint: <paramref name="brightness"/> added, contrast
    /// around 0.5 (<paramref name="contrast"/> 1 = unchanged), <paramref name="saturation"/>
    /// 1 = unchanged, 0 = greyscale.</summary>
    public static PostFxParams ColorGrade(float brightness = 0f, float contrast = 1f, float saturation = 1f) =>
        new() { A = new float4(brightness, contrast, saturation, 0f), B = new float4(0f, 0f, 0f, 0f) };

    /// <summary>Colour grade with a tint: as above, plus the result is mixed toward
    /// <paramref name="tint"/> by <paramref name="tintStrength"/> (0..1).</summary>
    public static PostFxParams ColorGrade(float brightness, float contrast, float saturation, float3 tint, float tintStrength) =>
        new()
        {
            A = new float4(brightness, contrast, saturation, 0f),
            B = new float4(tint.X, tint.Y, tint.Z, tintStrength),
        };

    /// <summary>
    /// Blur: separable 9-tap Gaussian (the chain expands it to a horizontal + a vertical
    /// pass). <paramref name="radius"/> 3 ≈ the game source's camera postFX.addBlur(3):
    /// the per-tap step is radius ÷ 2 texels (radius 3 taps out to ±6 texels, radius 8
    /// to ±16), so bigger is wider. Zero radius is a no-op blur (identity).
    /// </summary>
    public static PostFxParams Blur(float radius = 3f) =>
        new() { A = new float4(MathF.Max(0f, radius), 0f, 0f, 0f), B = new float4(0f, 0f, 0f, 0f) };
}

/// <summary>One effect in a post-FX chain (kind + parameters).</summary>
public struct PostFxEffect
{
    /// <summary>Which pass runs.</summary>
    public PostFxKind Kind;

    /// <summary>The pass's parameters.</summary>
    public PostFxParams Params;

    /// <summary>One effect in a post-FX chain.</summary>
    public PostFxEffect(PostFxKind kind, PostFxParams parameters)
    {
        Kind = kind;
        Params = parameters;
    }
}

/// <summary>
/// Post-processing chain over render targets: render your scene into <see cref="Scene"/>
/// (via <see cref="Renderer.BeginTarget"/>), then <see cref="Apply(PostFxEffect[], RenderTarget2D?)"/>
/// runs the effects and draws the final image into the frame (or a destination target).
///
/// Mechanics: one fullscreen pass per effect, ping-ponging through two internal targets;
/// the final pass samples the last result directly into the frame's open block. Call
/// Apply outside BeginTarget/EndTarget (it opens targets of its own for the intermediate
/// passes and the final pass draws wherever the frame currently is — the window).
///
/// Ownership: the chain owns its pipelines and internal targets (freed by
/// <see cref="Dispose"/> and on <see cref="Resize"/>); <see cref="Scene"/> is a normal
/// renderer-owned <see cref="RenderTarget2D"/>. Not thread-safe; call on the frame's thread.
///
/// AOT-safe: explicit push-constant struct, no reflection, GLSL compiled at construction.
/// </summary>
public sealed class PostFx : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PostFxPush
    {
        public float4 A;
        public float4 B;
    }

    private readonly Renderer _renderer;
    private readonly VkPipeline _vignettePipeline;
    private readonly VkPipeline _gradePipeline;
    private readonly VkPipeline _blurPipeline;
    private RenderTarget2D _scene = null!;
    private RenderTarget2D _ping0 = null!;
    private RenderTarget2D _ping1 = null!;
    private bool _disposed;

    /// <summary>Where the scene is drawn (render into it with Renderer.BeginTarget).</summary>
    public RenderTarget2D Scene => _scene;

    /// <summary>Target width in texels.</summary>
    public int Width { get; private set; }

    /// <summary>Target height in texels.</summary>
    public int Height { get; private set; }

    /// <summary>Creates a chain with <paramref name="width"/> × <paramref name="height"/> targets.</summary>
    public PostFx(Renderer renderer, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Post-FX target dimensions must be positive.");
        _renderer = renderer;
        _vignettePipeline = renderer.CreatePostFxPipeline(ShadersPostFx.VignetteFragmentGlsl);
        _gradePipeline = renderer.CreatePostFxPipeline(ShadersPostFx.ColorGradeFragmentGlsl);
        _blurPipeline = renderer.CreatePostFxPipeline(ShadersPostFx.BlurFragmentGlsl);
        CreateTargets(width, height);
    }

    /// <summary>Reallocates the chain's targets (window resized). Contents are discarded.</summary>
    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Post-FX target dimensions must be positive.");
        if (width == Width && height == Height)
            return;
        DestroyTargets();
        CreateTargets(width, height);
    }

    /// <summary>Runs one effect and draws the result into the frame (or <paramref name="destination"/>).</summary>
    public void Apply(PostFxKind kind, in PostFxParams parameters, RenderTarget2D? destination = null) =>
        Apply([new PostFxEffect(kind, parameters)], destination);

    /// <summary>
    /// Runs <paramref name="effects"/> in order over <see cref="Scene"/> and draws the
    /// final image into the frame's open block — or into <paramref name="destination"/>
    /// when given (then sample it yourself). Must be called outside BeginTarget/EndTarget;
    /// an empty list does nothing. The chain runs the effects in list order — a
    /// <see cref="PostFxKind.Blur"/> expands to two passes (horizontal then vertical),
    /// so blur and its neighbours compose exactly as written.
    /// </summary>
    public void Apply(PostFxEffect[] effects, RenderTarget2D? destination = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(effects);
        if (effects.Length == 0)
            return;
        if (_renderer.TargetIsOpen)
            throw new InvalidOperationException("PostFx.Apply must be called outside BeginTarget/EndTarget (its final pass draws into the frame's open block).");

        // The pass list is the effects list in order — a Blur expands to two passes
        // (horizontal then vertical), so chains compose exactly as written. Passes
        // ping-pong through the internal targets; the last draws to the frame or the
        // destination.
        var total = effects.Length;
        for (var i = 0; i < effects.Length; i++)
        {
            if (effects[i].Kind == PostFxKind.Blur)
                total++;
        }

        var pass = 0;
        for (var i = 0; i < effects.Length; i++)
        {
            if (effects[i].Kind == PostFxKind.Blur)
            {
                // Per-tap step = radius ÷ 2 texels (radius 3 ≈ the game source's
                // addBlur(3)); one axis per pass keeps the kernel at 9 taps.
                var step = MathF.Max(0f, effects[i].Params.A.X) * 0.5f;
                RunPass(_blurPipeline, new PostFxPush { A = new float4(step / Width, 0f, 0f, 0f), B = effects[i].Params.B }, pass++, total, destination);
                RunPass(_blurPipeline, new PostFxPush { A = new float4(0f, step / Height, 0f, 0f), B = effects[i].Params.B }, pass++, total, destination);
                continue;
            }

            var pipeline = effects[i].Kind switch
            {
                PostFxKind.Vignette => _vignettePipeline,
                PostFxKind.ColorGrade => _gradePipeline,
                _ => throw new ArgumentOutOfRangeException(nameof(effects), effects[i].Kind, "Unknown post-FX kind."),
            };
            RunPass(pipeline, new PostFxPush { A = effects[i].Params.A, B = effects[i].Params.B }, pass++, total, destination);
        }
    }

    private void RunPass(VkPipeline pipeline, PostFxPush push, int pass, int total, RenderTarget2D? destination)
    {
        var source = pass == 0 ? _scene : Ping((pass - 1) & 1);
        var pushBytes = MemoryMarshal.AsBytes(new ReadOnlySpan<PostFxPush>(ref push));
        if (pass == total - 1 && destination is null)
        {
            _renderer.DrawPostFxPass(pipeline, source, pushBytes);
        }
        else
        {
            var target = pass == total - 1 ? destination! : Ping(pass & 1);
            _renderer.BeginTarget(target, clear: false);
            _renderer.DrawPostFxPass(pipeline, source, pushBytes);
            _renderer.EndTarget();
        }
    }

    /// <summary>Destroys the chain's pipelines and internal targets.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DestroyTargets();
        _renderer.Device.DestroyPipeline(_vignettePipeline, null);
        _renderer.Device.DestroyPipeline(_gradePipeline, null);
        _renderer.Device.DestroyPipeline(_blurPipeline, null);
    }

    private RenderTarget2D Ping(int index) => index == 0 ? _ping0 : _ping1;

    private void CreateTargets(int width, int height)
    {
        RenderTarget2D? scene = null;
        RenderTarget2D? ping0 = null;
        RenderTarget2D? ping1 = null;
        try
        {
            scene = _renderer.CreateRenderTarget(width, height);
            ping0 = _renderer.CreateRenderTarget(width, height);
            ping1 = _renderer.CreateRenderTarget(width, height);
            (_scene, _ping0, _ping1) = (scene, ping0, ping1);
            Width = width;
            Height = height;
        }
        catch
        {
            if (scene is not null) _renderer.DestroyRenderTarget(scene);
            if (ping0 is not null) _renderer.DestroyRenderTarget(ping0);
            if (ping1 is not null) _renderer.DestroyRenderTarget(ping1);
            throw;
        }
    }

    private void DestroyTargets()
    {
        // Clear first: every target is optional after a partial creation failure,
        // and a second Dispose must never revisit an already-destroyed target.
        var scene = _scene;
        var ping0 = _ping0;
        var ping1 = _ping1;
        _scene = null!;
        _ping0 = null!;
        _ping1 = null!;
        if (scene is not null) _renderer.DestroyRenderTarget(scene);
        if (ping0 is not null) _renderer.DestroyRenderTarget(ping0);
        if (ping1 is not null) _renderer.DestroyRenderTarget(ping1);
    }
}
