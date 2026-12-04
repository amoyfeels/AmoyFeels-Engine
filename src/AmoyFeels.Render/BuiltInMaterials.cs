namespace AmoyFeels.Render;

/// <summary>
/// Built-in materials shipped with the engine — complete <see cref="Material2D"/> effects
/// that need no hand-written shader. Each factory returns a normal material: give it
/// <see cref="Material2D.Params"/> values, draw it through the material overloads of
/// <c>DrawSprite</c>, dispose it like any other.
/// </summary>
public static class BuiltInMaterials
{
    /// <summary>
    /// The palette-swap fragment GLSL, public so tools and smokes can compile/inspect it
    /// offline (it is exactly what <see cref="PaletteSwap"/> installs). Contract: samples
    /// <c>uTexture</c> (set 0) and <c>uPalette</c> (set 1), consumes the standard vertex
    /// outputs and applies the built-in effects (desaturate, then flash) at the end.
    /// </summary>
    public static ReadOnlySpan<byte> PaletteSwapFragmentGlsl =>
        """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uTexture;
        layout(set = 1, binding = 0) uniform sampler2D uPalette;

        layout(location = 0) in vec2 vUv;
        layout(location = 1) in vec4 vColor;
        layout(location = 2) in vec2 vEffects;

        layout(location = 0) out vec4 outColor;

        layout(push_constant) uniform Push
        {
            mat4 proj;
            vec4 params[4];
        } pc;

        void main()
        {
            vec4 tex = texture(uTexture, vUv);
            // Recolour by luminance: the source sprite should be drawn in distinct
            // grey bands; each band's brightness indexes the palette strip (N x 1,
            // Nearest). Alpha is kept from the source sprite.
            float idx = clamp(dot(tex.rgb, vec3(0.299, 0.587, 0.114)), 0.0, 1.0);
            vec3 swapped = texture(uPalette, vec2(idx, 0.5)).rgb;
            vec4 c = vec4(swapped, tex.a) * vColor;

            float luma = dot(c.rgb, vec3(0.299, 0.587, 0.114));
            c.rgb = mix(c.rgb, vec3(luma), clamp(vEffects.y, 0.0, 1.0));
            c.rgb = mix(c.rgb, vec3(1.0), clamp(vEffects.x, 0.0, 1.0));
            outColor = c;
        }
        """u8;

    /// <summary>
    /// Palette swap for pixel art: the sprite is recoloured through a palette texture
    /// (N×1, <see cref="TextureFilter.Nearest"/> — set the strip's filter accordingly)
    /// selected per draw via the two-texture <c>DrawSprite</c> overload. The source art
    /// should use distinct luminance bands; each band maps to one palette texel.
    /// </summary>
    public static Material2D PaletteSwap(Renderer renderer, BlendMode blend = BlendMode.Alpha)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        return renderer.CreateMaterial(PaletteSwapFragmentGlsl, blend, usesSecondTexture: true);
    }
}
