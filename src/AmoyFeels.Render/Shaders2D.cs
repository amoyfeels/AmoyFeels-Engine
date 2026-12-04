namespace AmoyFeels.Render;

/// <summary>
/// Embedded GLSL for the style-agnostic 2D sprite pipeline, compiled to SPIR-V at
/// startup with ShaderC.
///
/// Vertex layout (stride 40, built EXPLICITLY — the AOT rule, see Renderer's class doc):
/// vec2 position (screen pixels), vec2 uv, vec4 color, vec2 effects (x = flash,
/// y = desaturate; both 0..1, applied by the fragment shader).
///
/// Push constants (128-byte range): mat4 proj at offset 0 (the screen-pixel → clip ortho
/// matrix, uploaded row-major so GLSL's <c>pc.proj * v</c> computes the row-vector
/// product v * M). <see cref="Material2D"/> fragments additionally read vec4 params[4]
/// at offsets 64..127 (<see cref="MaterialParams"/>).
///
/// CUSTOM MATERIAL CONTRACT (<see cref="Renderer.CreateMaterial"/>): a material supplies
/// only the FRAGMENT shader; the vertex shader stays <see cref="SpriteVertexGlsl"/>. The
/// fragment must declare exactly this interface:
///
/// <code>
/// #version 450
/// layout(set = 0, binding = 0) uniform sampler2D uTexture;   // the sprite's texture
/// layout(set = 1, binding = 0) uniform sampler2D uPalette;   // OPTIONAL second texture
///                                                          // (drawn via the 2-texture
///                                                          // DrawSprite overload)
/// layout(location = 0) in vec2 vUv;        // texture coordinates
/// layout(location = 1) in vec4 vColor;     // per-sprite tint
/// layout(location = 2) in vec2 vEffects;   // x = flash, y = desaturate (apply or ignore)
/// layout(location = 0) out vec4 outColor;
/// layout(push_constant) uniform Push {
///     mat4 proj;          // offset 0   (vertex stage uses this)
///     vec4 params[4];     // offset 64  (MaterialParams — yours)
/// } pc;
/// void main() {
///     vec4 c = texture(uTexture, vUv) * vColor;
///     outColor = c;                       // ...plus your effect using pc.params[i]
/// }
/// </code>
/// </summary>
internal static class Shaders2D
{
    public static ReadOnlySpan<byte> SpriteVertexGlsl =>
        """
        #version 450

        layout(location = 0) in vec2 inPos;
        layout(location = 1) in vec2 inUv;
        layout(location = 2) in vec4 inColor;
        layout(location = 3) in vec2 inEffects;

        layout(location = 0) out vec2 vUv;
        layout(location = 1) out vec4 vColor;
        layout(location = 2) out vec2 vEffects;

        layout(push_constant) uniform Push
        {
            mat4 proj;
        } pc;

        void main()
        {
            gl_Position = pc.proj * vec4(inPos, 0.0, 1.0);
            vUv = inUv;
            vColor = inColor;
            vEffects = inEffects;
        }
        """u8;

    /// <summary>
    /// The built-in sprite fragment: sample × tint, then the per-sprite effects
    /// (desaturate, then flash). Custom materials replace this shader entirely.
    /// </summary>
    public static ReadOnlySpan<byte> SpriteFragmentGlsl =>
        """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uTexture;

        layout(location = 0) in vec2 vUv;
        layout(location = 1) in vec4 vColor;
        layout(location = 2) in vec2 vEffects;

        layout(location = 0) out vec4 outColor;

        void main()
        {
            vec4 c = texture(uTexture, vUv) * vColor;
            float luma = dot(c.rgb, vec3(0.299, 0.587, 0.114));
            c.rgb = mix(c.rgb, vec3(luma), clamp(vEffects.y, 0.0, 1.0));
            c.rgb = mix(c.rgb, vec3(1.0), clamp(vEffects.x, 0.0, 1.0));
            outColor = c;
        }
        """u8;
}
