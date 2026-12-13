using System.Text;

namespace AmoyFeels;

/// <summary>One baked glyph: page placement + metrics. SDF glyphs carry their signed
/// distance byte in the page's R channel (128 = the outline edge, spread = 8 atlas px);
/// emoji glyphs are premultiplied BGRA→RGBA color bitmaps from the emoji face.</summary>
public readonly struct SdfGlyph
{
    /// <summary>Horizontal advance in pixels (26.6 fixed converted to float).</summary>
    public readonly float Advance;
    public readonly int BitmapLeft;
    public readonly int BitmapTop;
    public readonly int Width;
    public readonly int Height;
    public readonly float U0;
    public readonly float V0;
    public readonly float U1;
    public readonly float V1;

    /// <summary>Index into <see cref="SdfAtlas.Pages"/> holding this glyph's pixels.</summary>
    public readonly int Page;

    /// <summary>False for whitespace/unknown glyphs (the advance is still valid).</summary>
    public readonly bool HasImage;

    /// <summary>True when the pixels are a color emoji bitmap (draw premultiplied).</summary>
    public readonly bool Emoji;

    public SdfGlyph(float advance, int bitmapLeft, int bitmapTop, int width, int height,
        float u0, float v0, float u1, float v1, int page, bool hasImage, bool emoji)
    {
        Advance = advance;
        BitmapLeft = bitmapLeft;
        BitmapTop = bitmapTop;
        Width = width;
        Height = height;
        U0 = u0;
        V0 = v0;
        U1 = u1;
        V1 = v1;
        Page = page;
        HasImage = hasImage;
        Emoji = emoji;
    }
}

/// <summary>One atlas page: a 512×512 RGBA8 CPU buffer the GPU layer uploads when dirty.</summary>
public sealed class SdfPage
{
    public const int Size = 512;

    public byte[] Rgba = new byte[Size * Size * 4];

    /// <summary>Set when pixels changed since the last GPU upload; cleared by the uploader.</summary>
    public bool Dirty;

    internal int PenX = 1;
    internal int PenY = 1;
    internal int RowH;

    /// <summary>Non-null on dedicated oversized pages (glyph larger than the standard size).</summary>
    public int? DedicatedWidth;
}

/// <summary>
/// The text rasterization core: a DYNAMIC signed-distance-field glyph store. Unlike the
/// retired <c>FontAtlas</c> (fixed ASCII 32..126, gray coverage bitmaps), this bakes ANY
/// codepoint on demand — directly with FreeType's outline-based SDF renderer
/// (FT_RENDER_MODE_SDF, crisp at any zoom) — and falls back to a color emoji face
/// (FT_LOAD_COLOR, premultiplied BGRA) for emoji, then to a space advance.
///
/// Device-agnostic: pages are CPU buffers; the GPU layer (<see cref="SdfFont"/>) uploads
/// dirty pages. NOT thread-safe (same contract as the old atlas).
/// </summary>
public sealed unsafe class SdfAtlas : IDisposable
{
    private const int Padding = 1;

    private nint _library;
    private nint _face;
    private nint _emojiFace;
    private bool _disposed;

    private readonly List<SdfPage> _pages = [];
    private readonly Dictionary<uint, SdfGlyph> _glyphs = [];

    public float Ascent { get; }
    public float LineHeight { get; }
    public int PixelHeight { get; }
    public IReadOnlyList<SdfPage> Pages => _pages;
    public int PageCount => _pages.Count;

    public SdfAtlas(string fontPath, int pixelHeight, string? emojiFontPath = null)
    {
        if (string.IsNullOrEmpty(fontPath))
            throw new ArgumentException("Font path must be non-empty.", nameof(fontPath));
        if (pixelHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelHeight), pixelHeight, "Pixel height must be positive.");
        if (IntPtr.Size != 8)
            throw new PlatformNotSupportedException(
                "AmoyFeels.Text's FreeType layer requires a 64-bit process (see FreeTypeNative.cs).");

        if (IntPtr.Size == 8 && !_layoutsVerified)
        {
            FreeTypeNative.VerifyLayouts();
            _layoutsVerified = true;
        }

        PixelHeight = pixelHeight;

        nint library = 0;
        Check(FreeTypeNative.FT_Init_FreeType(&library), "FT_Init_FreeType");
        _library = library;

        try
        {
            _face = NewFace(fontPath);
            // SDF output ignores hinting entirely; NO_BITMAP keeps embedded strikes out of
            // the SDF path (FreeType's SDF renderer only works from scalable outlines).
            Check(FreeTypeNative.FT_Set_Pixel_Sizes(_face, 0, (uint)pixelHeight), "FT_Set_Pixel_Sizes");

            if (!string.IsNullOrEmpty(emojiFontPath))
            {
                try
                {
                    _emojiFace = NewFace(emojiFontPath);
                    // Color fonts are fixed-strike (sbix/CBDT); FT_Set_Pixel_Sizes picks the
                    // nearest strike. 96px balances sharpness against atlas space.
                    var err = FreeTypeNative.FT_Set_Pixel_Sizes(_emojiFace, 0, 96);
                    if (err != 0)
                    {
                        if (_debug) Console.WriteLine($"[sdf-emoji] set-pixel-size failed: {err} — emoji disabled");
                        FreeTypeNative.FT_Done_Face(_emojiFace);
                        _emojiFace = 0;
                    }
                    else if (_debug)
                    {
                        Console.WriteLine("[sdf-emoji] color face ready");
                    }
                }
                catch
                {
                    _emojiFace = 0;   // emoji is best-effort: a broken color font never kills text
                }
            }

            var face = FreeTypeNative.ReadFace((byte*)_face);
            var unitsPerEm = face.UnitsPerEm;
            if (unitsPerEm > 0)
            {
                Ascent = face.Ascender * (float)pixelHeight / unitsPerEm;
                LineHeight = face.Height * (float)pixelHeight / unitsPerEm;
            }
            else
            {
                Ascent = pixelHeight * 0.8f;
                LineHeight = pixelHeight * 1.2f;
            }

            // Warm the space glyph so unknown-codepoint fallbacks always have an advance.
            Bake(' ');
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Returns the glyph for a codepoint, baking it on demand. Always succeeds:
    /// unknown codepoints fall back to the emoji face, then to a space advance with no image.</summary>
    public bool TryGetGlyph(uint codepoint, out SdfGlyph glyph)
    {
        if (_glyphs.TryGetValue(codepoint, out glyph))
            return true;

        glyph = Bake(codepoint);
        return true;
    }

    private SdfGlyph Bake(uint codepoint)
    {
        // 1) primary face as SDF — crisp at any zoom. Defensive unhinted retry: some
        //    face/size pairs refuse the hinter even though SDF ignores it (the old
        //    coverage-atlas error 133 family). FT_Get_Char_Index guards the .notdef trap:
        //    FT_Load_Char loads glyph 0 WITHOUT error for unmapped codepoints.
        if (FreeTypeNative.FT_Get_Char_Index(_face, (nint)codepoint) == 0)
        {
            if (_debug) Console.WriteLine($"[sdf] U+{codepoint:X} unmapped in the primary face — trying the emoji face");
        }
        else
        {
            var err = FreeTypeNative.FT_Load_Char(_face, (nint)codepoint,
                FreeTypeNative.LoadRender | FreeTypeNative.LoadTargetSdf | FreeTypeNative.LoadNoBitmap);
            if (err != 0)
                err = FreeTypeNative.FT_Load_Char(_face, (nint)codepoint,
                    FreeTypeNative.LoadRender | FreeTypeNative.LoadTargetSdf | FreeTypeNative.LoadNoBitmap | FreeTypeNative.LoadNoHinting);
            if (err == 0)
            {
                var face = FreeTypeNative.ReadFace((byte*)_face);
                var slot = FreeTypeNative.ReadSlot((byte*)face.Glyph);
                if (slot.PixelMode == FreeTypeNative.PixelModeGray)
                {
                    var glyph = Place(slot, emoji: false);
                    _glyphs[codepoint] = glyph;
                    return glyph;
                }
            }
        }

        // 2) emoji face — premultiplied color bitmap
        if (_emojiFace != 0)
        {
            var emojiErr = FreeTypeNative.FT_Load_Char(_emojiFace, (nint)codepoint,
                FreeTypeNative.LoadColor | FreeTypeNative.LoadRender);
            if (emojiErr == 0)
            {
                var eface = FreeTypeNative.ReadFace((byte*)_emojiFace);
                var slot = FreeTypeNative.ReadSlot((byte*)eface.Glyph);
                if (slot.PixelMode == FreeTypeNative.PixelModeBgra && slot.Width > 0)
                {
                    var glyph = Place(slot, emoji: true);
                    _glyphs[codepoint] = glyph;
                    return glyph;
                }
                else if (_debug)
                {
                    Console.WriteLine($"[sdf-emoji] U+{codepoint:X} loaded but pixelMode={slot.PixelMode} w={slot.Width}");
                }
            }
            else if (_debug)
            {
                Console.WriteLine($"[sdf-emoji] U+{codepoint:X} load error {emojiErr}");
            }
        }

        // 3) fallback: space advance, no image
        SdfGlyph fallback = default;
        if (FreeTypeNative.FT_Load_Char(_face, (nint)' ', FreeTypeNative.LoadRender) == 0)
        {
            var face = FreeTypeNative.ReadFace((byte*)_face);
            var slot = FreeTypeNative.ReadSlot((byte*)face.Glyph);
            fallback = new SdfGlyph(slot.AdvanceX / 64f, 0, 0, 0, 0, 0, 0, 0, 0, -1, false, false);
        }
        _glyphs[codepoint] = fallback;
        return fallback;
    }

    private SdfGlyph Place(FreeTypeNative.GlyphBitmap slot, bool emoji)
    {
        var w = (int)slot.Width;
        var h = (int)slot.Rows;
        if (w == 0 || h == 0)
            return new SdfGlyph(slot.AdvanceX / 64f, slot.Left, slot.Top, 0, 0, 0, 0, 0, 0, -1, false, false);

        SdfPage page;
        var pageIndex = 0;
        var (dx, dy) = (0, 0);

        // find shelf space (or a dedicated page for oversized glyphs)
        if (w + 2 * Padding > SdfPage.Size || h + 2 * Padding > SdfPage.Size)
        {
            page = NewPage(w + 2 * Padding, h + 2 * Padding);
            pageIndex = _pages.Count - 1;
            dx = Padding;
            dy = Padding;
        }
        else
        {
            if (_pages.Count == 0 || _pages[^1].DedicatedWidth is not null)
                page = NewPage(SdfPage.Size, SdfPage.Size);   // first page, or a fresh one after a dedicated oversized page
            else
                page = _pages[^1];
            pageIndex = _pages.Count - 1;
            if (page.PenX + w + Padding > SdfPage.Size)
            {
                page.PenX = Padding;
                page.PenY += page.RowH + Padding;
                page.RowH = 0;
            }
            if (page.PenY + h + Padding > SdfPage.Size)
            {
                page = NewPage(SdfPage.Size, SdfPage.Size);
                pageIndex = _pages.Count - 1;
            }
            dx = page.PenX;
            dy = page.PenY;
            page.PenX += w + Padding;
            page.RowH = Math.Max(page.RowH, h);
        }

        if (emoji)
            BlitColor(page, slot, dx, dy, w, h);
        else
            BlitSdf(page, slot, dx, dy, w, h);
        page.Dirty = true;

        return new SdfGlyph(
            advance: slot.AdvanceX / 64f,
            bitmapLeft: slot.Left,
            bitmapTop: slot.Top,
            width: w,
            height: h,
            u0: dx / (float)SdfPage.Size,
            v0: dy / (float)SdfPage.Size,
            u1: (dx + w) / (float)SdfPage.Size,
            v1: (dy + h) / (float)SdfPage.Size,
            page: pageIndex,
            hasImage: true,
            emoji: emoji);
    }

    private SdfPage NewPage(int width, int height)
    {
        var page = new SdfPage();
        if (width != SdfPage.Size || height != SdfPage.Size)
        {
            // dedicated oversized page — Rgba is lazily grown by the blitter
            page.Rgba = new byte[width * height * 4];
            page.DedicatedWidth = width;
        }
        _pages.Add(page);
        return page;
    }

    private void BlitSdf(SdfPage page, in FreeTypeNative.GlyphBitmap slot, int dx, int dy, int w, int h)
    {
        var width = page.DedicatedWidth ?? SdfPage.Size;
        var buffer = slot.Buffer;
        var pitch = slot.Pitch;
        for (var y = 0; y < h; y++)
        {
            var row = buffer + (nint)y * pitch;
            for (var x = 0; x < w; x++)
            {
                var d = row[x];                      // 128 = edge, ±spread around it
                var i = ((dy + y) * width + dx + x) * 4;
                page.Rgba[i] = d;                    // R carries the signed distance
                page.Rgba[i + 3] = 255;
            }
        }
    }

    private void BlitColor(SdfPage page, in FreeTypeNative.GlyphBitmap slot, int dx, int dy, int w, int h)
    {
        var width = page.DedicatedWidth ?? SdfPage.Size;
        var buffer = slot.Buffer;
        var pitch = slot.Pitch;
        for (var y = 0; y < h; y++)
        {
            var row = buffer + (nint)y * pitch;
            for (var x = 0; x < w; x++)
            {
                var b = row[(nint)x * 4];
                var g = row[(nint)x * 4 + 1];
                var r = row[(nint)x * 4 + 2];
                var a = row[(nint)x * 4 + 3];
                var i = ((dy + y) * width + dx + x) * 4;
                page.Rgba[i] = r;                    // BGRA (premultiplied) -> RGBA, kept
                page.Rgba[i + 1] = g;                // premultiplied — drawn with the
                page.Rgba[i + 2] = b;                // PremultipliedAlpha emoji material
                page.Rgba[i + 3] = a;
            }
        }
    }

    private nint NewFace(string path)
    {
        nint faceHandle = 0;
        var pathBytes = Encoding.UTF8.GetBytes(path + "\0");
        fixed (byte* pathPtr = pathBytes)
        {
            Check(FreeTypeNative.FT_New_Face(_library, pathPtr, 0, &faceHandle), $"FT_New_Face('{path}')");
        }
        return faceHandle;
    }

    private static bool _layoutsVerified;
    internal static bool _debug = Environment.GetEnvironmentVariable("AMOYFEELS_SDF_DEBUG") is not null;

    private static void Check(int error, string what)
    {
        if (error != 0)
            throw new InvalidOperationException($"{what} failed with FreeType error {error}.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_emojiFace != 0)
        {
            FreeTypeNative.FT_Done_Face(_emojiFace);
            _emojiFace = 0;
        }
        if (_face != 0)
        {
            FreeTypeNative.FT_Done_Face(_face);
            _face = 0;
        }
        if (_library != 0)
        {
            FreeTypeNative.FT_Done_FreeType(_library);
            _library = 0;
        }
    }
}
