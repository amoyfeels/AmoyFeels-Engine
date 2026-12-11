using System.Runtime.InteropServices;
using System.Text;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>One glyph's placement data inside a <see cref="FontAtlas"/> (atlas-space, pixels).</summary>
internal readonly struct GlyphInfo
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
    public readonly bool HasImage;

    public GlyphInfo(float advance, int bitmapLeft, int bitmapTop, int width, int height,
        float u0, float v0, float u1, float v1, bool hasImage)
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
        HasImage = hasImage;
    }
}

/// <summary>
/// A CPU-side font atlas: glyphs rasterised with FreeType into one RGBA texture.
/// Device-agnostic — it never touches the GPU; the renderer uploads <see cref="Rgba"/>
/// and draws the quads that <see cref="TextLayout"/> produces.
///
/// Coverage: ASCII 32..126 (95 glyphs). Channel layout: RGB is solid white (255) and
/// the A channel carries glyph coverage (0 = transparent, 255 = solid) — multiply by
/// a tint color at draw time. Glyphs are shelf-packed with 1 px transparent padding.
/// Kerning is NOT applied (v1; see TextLayout).
/// </summary>
public sealed unsafe class FontAtlas : IDisposable
{
    internal const int FirstChar = 32;
    internal const int LastChar = 126;
    private static readonly char[] ExtraChars =
    [
        '\u00B7', // · middle dot
        '\u2014', // — em dash
        '\u2013', // – en dash
        '\u2026', // … ellipsis
        '\u2018', // ‘ left single quote
        '\u2019', // ’ right single quote / apostrophe
        '\u201C', // “ left double quote
        '\u201D', // ” right double quote
        '\u2022', // • bullet
        '\u00B0', // ° degree
        '\u00D7', // × multiply
        '\u00F7', // ÷ divide
        '\u00B1', // ± plus-minus
        '\u00A9', // © copyright
        '\u00AE', // ® registered
        '\u2122', // ™ trademark
        '\u20AC', // € euro
        '\u00A3', // £ pound
        '\u00A5', // ¥ yen
    ];
    private const int AtlasWidth = 512;
    private const int Padding = 1;

    private nint _library;
    private nint _face;
    private readonly int _loadFlags;
    private bool _disposed;

    /// <summary>Atlas width in pixels (512 for v1).</summary>
    public int Width { get; }

    /// <summary>Atlas height in pixels (power of two).</summary>
    public int Height { get; }

    /// <summary>Raw atlas pixels, RGBA8, Width*Height*4 bytes.</summary>
    public byte[] Rgba { get; }

    /// <summary>Baseline-to-baseline distance in pixels (scaled from the font's height field).</summary>
    public float LineHeight { get; }

    /// <summary>Distance from the top of a line to the baseline, in pixels.</summary>
    internal float Ascent { get; }

    /// <summary>Per-glyph placement, indexed by character - <see cref="FirstChar"/>.</summary>
    internal GlyphInfo[] Glyphs { get; }

    /// <summary>Extra baked Unicode punctuation/symbol glyphs beyond ASCII 32..126.</summary>
    internal Dictionary<char, GlyphInfo> ExtraGlyphs { get; } = [];

    internal bool TryGetGlyph(char c, out GlyphInfo glyph)
    {
        if (c >= FirstChar && c <= LastChar)
        {
            glyph = Glyphs[c - FirstChar];
            return true;
        }
        return ExtraGlyphs.TryGetValue(c, out glyph);
    }

    /// <summary>The pixel size this atlas was baked at.</summary>
    public int PixelHeight { get; }

    public FontAtlas(string fontPath, int pixelHeight)
    {
        if (string.IsNullOrEmpty(fontPath))
            throw new ArgumentException("Font path must be non-empty.", nameof(fontPath));
        if (pixelHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelHeight), pixelHeight, "Pixel height must be positive.");

        // The FreeType struct views cover BOTH 64-bit ABIs — LP64 (FaceRecView /
        // GlyphSlotView) and LLP64/Windows (…Ll64) — and the typed readers in
        // FreeTypeNative dispatch on the running ABI (FreeTypeNative.Long64).
        // VerifyLayouts asserts both layouts' offsets against the C headers; it is
        // cheap and idempotent, so it runs once at first use and can never let a
        // drifted struct read silently wrong.
        if (IntPtr.Size != 8)
            throw new PlatformNotSupportedException(
                "AmoyFeels.Text's FreeType layer requires a 64-bit process; the verified " +
                "struct layouts cover the LP64 and LLP64 ABIs only (see FreeTypeNative.cs).");
        VerifyLayoutsOnce();

        PixelHeight = pixelHeight;

        // Several faces (macOS Helvetica.ttc among them) refuse to HINT glyphs below 8px:
        // FT_Load_Char fails with error 133 although FT_Set_Pixel_Sizes reported success.
        // Tiny atlases are therefore rendered unhinted — the right call at that size anyway.
        _loadFlags = pixelHeight < 8
            ? FreeTypeNative.LoadRender | FreeTypeNative.LoadNoHinting
            : FreeTypeNative.LoadRender;
        nint library = 0;
        Check(FreeTypeNative.FT_Init_FreeType(&library), "FT_Init_FreeType");
        _library = library;

        try
        {
            nint faceHandle = 0;
            var pathBytes = Encoding.UTF8.GetBytes(fontPath + "\0");
            fixed (byte* pathPtr = pathBytes)
            {
                Check(FreeTypeNative.FT_New_Face(_library, pathPtr, 0, &faceHandle), $"FT_New_Face('{fontPath}')");
            }

            _face = faceHandle;

            Check(FreeTypeNative.FT_Set_Pixel_Sizes(_face, 0, (uint)pixelHeight), "FT_Set_Pixel_Sizes");

            var face = FreeTypeNative.ReadFace((byte*)_face);
            Glyphs = new GlyphInfo[LastChar - FirstChar + 1];

            // Pass 1: measure every glyph and shelf-pack its destination rectangle.
            var penX = Padding;
            var penY = Padding;
            var rowHeight = 0;
            var placements = new (int X, int Y)[Glyphs.Length + ExtraChars.Length];

            for (var i = 0; i < placements.Length; i++)
            {
                var c = i < Glyphs.Length ? FirstChar + i : ExtraChars[i - Glyphs.Length];
                LoadChar(c);
                var slot = FreeTypeNative.ReadSlot((byte*)face.Glyph);
                var w = (int)slot.Width;
                var h = (int)slot.Rows;

                if (w + 2 * Padding > AtlasWidth)
                    throw new NotSupportedException(
                        $"Glyph '{(char)c}' is {w}px wide at pixel height {pixelHeight}; wider than the {AtlasWidth}px atlas.");

                if (penX + w + Padding > AtlasWidth)
                {
                    penX = Padding;
                    penY += rowHeight + Padding;
                    rowHeight = 0;
                }

                placements[i] = (penX, penY);
                penX += w + Padding;
                rowHeight = Math.Max(rowHeight, h);
            }

            var neededHeight = penY + rowHeight + Padding;
            var height = 64;
            while (height < neededHeight)
                height <<= 1;

            Width = AtlasWidth;
            Height = height;
            Rgba = new byte[Width * Height * 4];

            // Metrics: scale font-unit values to pixels (fallback for non-scalable faces).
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

            // Pass 2: rasterise again and blit each glyph into its rectangle.
            for (var i = 0; i < placements.Length; i++)
            {
                var c = i < Glyphs.Length ? FirstChar + i : ExtraChars[i - Glyphs.Length];
                LoadChar(c);
                var slot = FreeTypeNative.ReadSlot((byte*)face.Glyph);
                var w = (int)slot.Width;
                var h = (int)slot.Rows;
                var (dx, dy) = placements[i];

                Blit(slot, dx, dy, w, h);

                var info = new GlyphInfo(
                    advance: slot.AdvanceX / 64f,
                    bitmapLeft: slot.Left,
                    bitmapTop: slot.Top,
                    width: w,
                    height: h,
                    u0: dx / (float)Width,
                    v0: dy / (float)Height,
                    u1: (dx + w) / (float)Width,
                    v1: (dy + h) / (float)Height,
                    hasImage: w > 0 && h > 0);
                if (i < Glyphs.Length)
                    Glyphs[i] = info;
                else
                    ExtraGlyphs[(char)c] = info;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void LoadChar(int c)
    {
        var error = FreeTypeNative.FT_Load_Char(_face, c, _loadFlags);
        if (error != 0 && (_loadFlags & FreeTypeNative.LoadNoHinting) == 0)
        {
            // Defensive retry without hinting: some face/size pairs refuse the hinter
            // (error 133) and rendering unhinted beats failing the whole atlas.
            error = FreeTypeNative.FT_Load_Char(_face, c, _loadFlags | FreeTypeNative.LoadNoHinting);
        }

        Check(error, $"FT_Load_Char('{(char)c}')");
    }

    private void Blit(in FreeTypeNative.GlyphBitmap slot, int dx, int dy, int w, int h)
    {
        if (w == 0 || h == 0)
            return;

        var mode = slot.PixelMode;
        if (mode != FreeTypeNative.PixelModeGray && mode != FreeTypeNative.PixelModeMono)
            throw new NotSupportedException($"Unsupported FreeType pixel mode {mode}; expected GRAY or MONO.");

        var buffer = slot.Buffer;
        var pitch = slot.Pitch; // signed: rows go down via +pitch for either sign
        var numGrays = slot.NumGrays;

        for (var y = 0; y < h; y++)
        {
            var row = buffer + (nint)y * pitch;
            for (var x = 0; x < w; x++)
            {
                int coverage = mode == FreeTypeNative.PixelModeMono
                    ? ((row[x >> 3] >> (7 - (x & 7))) & 1) * 255
                    : row[x];

                // GRAY coverage is 0..num_grays-1 (256 in practice); scale defensively.
                if (numGrays > 1 && numGrays != 256)
                    coverage = coverage * 255 / (numGrays - 1);

                var i = ((dy + y) * Width + dx + x) * 4;
                Rgba[i] = 255;
                Rgba[i + 1] = 255;
                Rgba[i + 2] = 255;
                Rgba[i + 3] = (byte)Math.Clamp(coverage, 0, 255);
            }
        }
    }

    private static bool _layoutsVerified;

    /// <summary>One-time ABI layout self-check (idempotent, ~microseconds) — the header
    /// contract of FreeTypeNative: a drifted struct must never read silently wrong.</summary>
    private static void VerifyLayoutsOnce()
    {
        if (_layoutsVerified)
            return;
        FreeTypeNative.VerifyLayouts();
        _layoutsVerified = true;
    }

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
