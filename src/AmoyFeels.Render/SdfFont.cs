namespace AmoyFeels;

/// <summary>
/// GPU-side SDF text: owns an <see cref="SdfAtlas"/> (CPU baking), its atlas page
/// textures, and two materials — the signed-distance-field text material and a
/// premultiplied-alpha material for color emoji.
///
/// Frame law, solved: glyph baking may happen ANY time (it only touches CPU pages);
/// the renderer flushes dirty page uploads at BeginFrame — the one moment outside any
/// open frame. Glyphs first drawn in frame N are visible in frame N+1.
///
/// Crispness: the atlas stores signed distances (FreeType's outline-based SDF, spread 8,
/// 128 = edge) and the material derives its smoothing width from screen-space derivatives
/// — the same glyphs stay sharp at any zoom, unlike the retired coverage-bitmap atlas.
/// </summary>
public sealed class SdfFont : IDisposable
{
    private readonly SdfAtlas _atlas;
    private readonly Renderer _renderer;
    private readonly List<Texture2D> _pageTextures = [];
    private readonly Material2D _sdfMaterial;
    private readonly Material2D _emojiMaterial;
    private bool _disposed;
    internal bool _debugDrawText = Environment.GetEnvironmentVariable("AMOYFEELS_SDF_DEBUG") is not null;

    public float Ascent => _atlas.Ascent;
    public float LineHeight => _atlas.LineHeight;
    public int PixelHeight => _atlas.PixelHeight;

    /// <summary>The SDF text material (public for probes and custom text effects).</summary>
    public Material2D Material => _sdfMaterial;

    /// <param name="renderer">Owning renderer (pages and materials share its lifetime).</param>
    /// <param name="fontPath">TTF/OTF path — any scalable face FreeType opens.</param>
    /// <param name="pixelHeight">Design pixel size of the SDF bake (layout metrics scale).</param>
    /// <param name="emojiFontPath">
    /// Optional color-emoji face (sbix/CBDT — e.g. macOS "/System/Library/Fonts/Apple Color
    /// Emoji.ttc", Windows "seguiemj.ttf", Linux NotoColorEmoji). Missing codepoints fall
    /// back to it, then to a space advance.
    /// </param>
    public SdfFont(Renderer renderer, string fontPath, int pixelHeight, string? emojiFontPath = null)
    {
        _renderer = renderer;
        _atlas = new SdfAtlas(fontPath, pixelHeight, emojiFontPath);
        _sdfMaterial = renderer.CreateMaterial(SdfFragmentGlsl, BlendMode.Alpha);
        _emojiMaterial = renderer.CreateMaterial(Shaders2D.SpriteFragmentGlsl, BlendMode.PremultipliedAlpha);
        renderer.RegisterTextFont(this);
    }

    /// <summary>
    /// The SDF text fragment: sample the distance (0.5 = edge), smoothstep over the
    /// screen-space derivative of the field — resolution- and zoom-independent AA.
    /// </summary>
    private static ReadOnlySpan<byte> SdfFragmentGlsl => """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uTexture;

        layout(location = 0) in vec2 vUv;
        layout(location = 1) in vec4 vColor;
        layout(location = 2) in vec2 vEffects;

        layout(location = 0) out vec4 outColor;

        void main()
        {
            float sd = texture(uTexture, vUv).r;          // 0.5 = edge (FreeType SDF)
            float w = clamp(fwidth(sd), 1e-4, 0.5);
            float alpha = smoothstep(0.5 - w, 0.5 + w, sd) * vColor.a;
            outColor = vec4(vColor.rgb, alpha);
        }
        """u8;

    /// <summary>
    /// Bakes every codepoint of <paramref name="text"/> into the atlas and uploads dirty
    /// pages. Call OUTSIDE BeginFrame/EndFrame (in Update) — it touches textures.
    /// </summary>
    /// <summary>Bakes every codepoint of <paramref name="text"/> CPU-side. Optional —
    /// <see cref="DrawText"/> bakes on demand; pages upload at the renderer's next BeginFrame.
    /// Pre-warm paths use this to keep first-draw pop-in away.</summary>
    public void Prepare(string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (var rune in (text ?? string.Empty).EnumerateRunes())
            _atlas.TryGetGlyph((uint)rune.Value, out _);
    }

    /// <summary>Measured block size in pixels (origin-relative; wraps at <paramref name="maxWidth"/> when positive).</summary>
    public float2 MeasureText(string text, float maxWidth = 0f)
        => TextLayout.Layout(_atlas, text ?? string.Empty, new float2(0, 0), maxWidth, float4.One).Size;

    /// <summary>
    /// Draws text inside an open Begin2D block. <paramref name="topLeft"/> is the WORLD
    /// point of the text block's top-left (text flows right and down in world space).
    /// Glyphs not yet baked draw on the next <see cref="Prepare"/> — zero-pop-in needs
    /// Prepare in Update.
    /// </summary>
    public void DrawText(string text, float2 topLeft, float maxWidth, float4 color, int layer = 0, float scale = 1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_debugDrawText) Console.WriteLine($"[sdf] DrawText entry: '{text[..Math.Min(20, text.Length)]}'");
        var layout = TextLayout.Layout(_atlas, text ?? string.Empty, new float2(0, 0), maxWidth, color);
        var dbgSkipped = 0;
        foreach (var q in layout.Quads)
        {
            var tex = GetPageTexture(q.Page);
            if (tex is null)
            {
                dbgSkipped++;
                continue; // baked CPU-side this frame; appears after the next BeginFrame flush
            }
            var sprite = new Sprite2D
            {
                // layout space is y-down from the block top; world is y-up — flip at draw
                Position = new float2(topLeft.X + q.Position.X * scale, topLeft.Y - q.Position.Y * scale),
                Size = q.Size * scale,
                UvMin = q.UvMin,
                UvMax = q.UvMax,
                Color = q.Color,
                Layer = layer,
            };
            if (q.Emoji)
                _renderer.DrawSprite(_emojiMaterial, tex, sprite);
            else
                _renderer.DrawSprite(_sdfMaterial, tex, sprite);
        }
        if (_debugDrawText)
        {
            var q0 = layout.Quads.Length > 0 ? layout.Quads[0] : (GlyphQuad?)null;
            Console.WriteLine($"[sdf] '{text[..Math.Min(24, text.Length)]}': {layout.Quads.Length} quads, " +
                              $"pages={_atlas.PageCount}, textures={_pageTextures.Count}, skipped={dbgSkipped}, " +
                              (q0 is { } q
                                  ? $"pos=({q.Position.X:F1},{q.Position.Y:F1}) size=({q.Size.X:F1},{q.Size.Y:F1}) uv=({q.UvMin.X:F3},{q.UvMin.Y:F3})"
                                  : "NO QUADS"));
        }
    }

    private Texture2D? GetPageTexture(int page)
        => page >= 0 && page < _pageTextures.Count ? _pageTextures[page] : null;

    internal void FlushDirtyPages()
    {
        for (var i = 0; i < _atlas.Pages.Count; i++)
        {
            var page = _atlas.Pages[i];
            if (!page.Dirty)
                continue;

            var width = page.DedicatedWidth ?? SdfPage.Size;
            var height = SdfPage.Size;
            if (i >= _pageTextures.Count)
            {
                var tex = _renderer.CreateTexture2D(width, height, page.Rgba);
                _renderer.SetFilter(tex, TextureFilter.Linear);
                while (_pageTextures.Count < i)
                    _pageTextures.Add(_pageTextures[^1]); // placeholder keeps indices aligned
                _pageTextures.Add(tex);
            }
            else
            {
                _renderer.UpdateTexture2D(_pageTextures[i], page.Rgba);
            }
            page.Dirty = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _renderer.UnregisterTextFont(this);
        _sdfMaterial.Dispose();
        _emojiMaterial.Dispose();
        foreach (var tex in _pageTextures)
            _renderer.DestroyTexture2D(tex);
        _pageTextures.Clear();
        _atlas.Dispose();
    }
}
