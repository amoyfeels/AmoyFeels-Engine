namespace AmoyFeels.Render;

/// <summary>
/// Embedded GLSL for the post-FX fullscreen passes, compiled to SPIR-V at pipeline
/// creation with ShaderC (same pattern as <see cref="Shaders2D"/>).
///
/// The vertex shader draws a fullscreen triangle from gl_VertexIndex alone — no vertex
/// buffer, no vertex input (the pipeline's vertex input state is empty).
///
/// Fragment contract (every post-FX effect):
///
/// <code>
/// #version 450
/// layout(set = 0, binding = 0) uniform sampler2D uSource;   // the previous pass's result
/// layout(location = 0) in vec2 vUv;                          // 0..1 over the target
/// layout(location = 0) out vec4 outColor;
/// layout(push_constant) uniform Push {
///     vec4 a;   // effect params, see PostFxParams
///     vec4 b;
/// } pc;
/// void main() { ... }
/// </code>
///
/// AOT note: push constants only (32 bytes), no UBOs, no reflection.
/// </summary>
internal static class ShadersPostFx
{
    public static ReadOnlySpan<byte> FullscreenVertexGlsl =>
        """
        #version 450

        layout(location = 0) out vec2 vUv;

        void main()
        {
            vUv = vec2((gl_VertexIndex << 1) & 2, gl_VertexIndex & 2);
            gl_Position = vec4(vUv * 2.0 - 1.0, 0.0, 1.0);
        }
        """u8;

    /// <summary>
    /// Vignette: darkens toward the frame's edges. a = (intensity 0..1, radius, softness, –).
    /// d is the distance from the centre in UV space (corner ≈ 0.707); the shade falls
    /// from 1 inside radius − softness to 0 past radius, mixed by intensity.
    /// </summary>
    public static ReadOnlySpan<byte> VignetteFragmentGlsl =>
        """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uSource;

        layout(location = 0) in vec2 vUv;
        layout(location = 0) out vec4 outColor;

        layout(push_constant) uniform Push
        {
            vec4 a;
            vec4 b;
        } pc;

        void main()
        {
            vec4 c = texture(uSource, vUv);
            float d = distance(vUv, vec2(0.5, 0.5));
            float inner = pc.a.y - max(pc.a.z, 0.0001);
            float v = 1.0 - smoothstep(inner, pc.a.y, d);
            float shade = mix(1.0, v, clamp(pc.a.x, 0.0, 1.0));
            outColor = vec4(c.rgb * shade, c.a);
        }
        """u8;

    /// <summary>
    /// Colour grade: brightness/contrast/saturation plus an optional tint.
    /// a = (brightness, contrast, saturation, –), b = (tint r, tint g, tint b, tint strength).
    /// </summary>
    public static ReadOnlySpan<byte> ColorGradeFragmentGlsl =>
        """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uSource;

        layout(location = 0) in vec2 vUv;
        layout(location = 0) out vec4 outColor;

        layout(push_constant) uniform Push
        {
            vec4 a;
            vec4 b;
        } pc;

        void main()
        {
            vec4 c = texture(uSource, vUv);
            vec3 rgb = (c.rgb - vec3(0.5)) * pc.a.y + vec3(0.5) + vec3(pc.a.x);
            float luma = dot(rgb, vec3(0.299, 0.587, 0.114));
            rgb = mix(vec3(luma), rgb, pc.a.z);
            rgb = mix(rgb, pc.b.rgb, clamp(pc.b.w, 0.0, 1.0));
            outColor = vec4(clamp(rgb, 0.0, 1.0), c.a);
        }
        """u8;

    /// <summary>
    /// Blur: one axis of a separable 9-tap Gaussian (fixed weights, sigma ≈ 2 — no
    /// runtime math, the taps are deterministic). a = (step_u, step_v, –, –) is the
    /// per-tap UV offset: the chain runs this shader twice, once with (step, 0) and
    /// once with (0, step), so one effect blurs both axes without an 81-tap kernel.
    /// </summary>
    public static ReadOnlySpan<byte> BlurFragmentGlsl =>
        """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uSource;

        layout(location = 0) in vec2 vUv;
        layout(location = 0) out vec4 outColor;

        layout(push_constant) uniform Push
        {
            vec4 a;
            vec4 b;
        } pc;

        void main()
        {
            vec2 s = pc.a.xy;
            vec4 c = texture(uSource, vUv) * 0.2042;
            c += (texture(uSource, vUv + s) + texture(uSource, vUv - s)) * 0.1802;
            c += (texture(uSource, vUv + s * 2.0) + texture(uSource, vUv - s * 2.0)) * 0.1238;
            c += (texture(uSource, vUv + s * 3.0) + texture(uSource, vUv - s * 3.0)) * 0.0663;
            c += (texture(uSource, vUv + s * 4.0) + texture(uSource, vUv - s * 4.0)) * 0.0276;
            outColor = c;
        }
        """u8;
}
