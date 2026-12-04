namespace AmoyFeels.Render;

/// <summary>
/// Embedded GLSL for the style-agnostic 2D sprite pipeline, compiled to SPIR-V at
/// startup with ShaderC.
///
/// Vertex layout (stride 32, built EXPLICITLY — the AOT rule, see Renderer's class doc):
/// vec2 position (screen pixels), vec2 uv, vec4 color.
///
/// Push constants carry one mat4 (64 bytes of the 128-byte range): the screen-pixel →
/// clip ortho matrix, uploaded row-major so GLSL's <c>pc.proj * v</c> computes the
/// row-vector product v * M (the conventions cancel, same as the 3D shaders).
/// </summary>
internal static class Shaders2D
{
    public static ReadOnlySpan<byte> SpriteVertexGlsl =>
        """
        #version 450

        layout(location = 0) in vec2 inPos;
        layout(location = 1) in vec2 inUv;
        layout(location = 2) in vec4 inColor;

        layout(location = 0) out vec2 vUv;
        layout(location = 1) out vec4 vColor;

        layout(push_constant) uniform Push
        {
            mat4 proj;
        } pc;

        void main()
        {
            gl_Position = pc.proj * vec4(inPos, 0.0, 1.0);
            vUv = inUv;
            vColor = inColor;
        }
        """u8;

    public static ReadOnlySpan<byte> SpriteFragmentGlsl =>
        """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uTexture;

        layout(location = 0) in vec2 vUv;
        layout(location = 1) in vec4 vColor;

        layout(location = 0) out vec4 outColor;

        void main()
        {
            outColor = texture(uTexture, vUv) * vColor;
        }
        """u8;
}
