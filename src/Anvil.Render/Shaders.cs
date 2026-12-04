namespace Anvil.Render;

/// <summary>
/// Embedded GLSL, compiled to SPIR-V at startup with ShaderC (per the BRUTAL samples).
///
/// Push constants (128 bytes — exactly the Vulkan guaranteed minimum) carry the
/// per-draw data: mat4 mvp, three vec4 rows of the model matrix's upper 3x3 (the
/// normal basis), and a vec4 tint. Matrices are uploaded row-major (System.Numerics
/// convention) and GLSL reads them transposed — the conventions cancel, so
/// <c>pc.mvp * vec4(pos, 1)</c> computes the row-vector product v * M.
/// </summary>
internal static class Shaders
{
    public static ReadOnlySpan<byte> VertexGlsl =>
        """
        #version 450

        layout(location = 0) in vec3 inPosition;
        layout(location = 1) in vec3 inNormal;
        layout(location = 2) in vec4 inColor;

        layout(location = 0) out vec4 color;

        layout(push_constant) uniform Push
        {
            mat4 mvp;
            vec4 normalR0;
            vec4 normalR1;
            vec4 normalR2;
            vec4 tint;
        } pc;

        void main()
        {
            gl_Position = pc.mvp * vec4(inPosition, 1.0);

            mat3 normalBasis = mat3(pc.normalR0.xyz, pc.normalR1.xyz, pc.normalR2.xyz);
            vec3 worldNormal = normalize(normalBasis * inNormal);
            const vec3 lightDir = normalize(vec3(0.35, 0.8, 0.55));
            float lambert = max(dot(worldNormal, lightDir), 0.0);

            color = inColor * pc.tint * (0.25 + 0.75 * lambert);
        }
        """u8;

    public static ReadOnlySpan<byte> FragmentGlsl =>
        """
        #version 450

        layout(location = 0) in vec4 color;
        layout(location = 0) out vec4 outColor;

        void main()
        {
            outColor = color;
        }
        """u8;
}
