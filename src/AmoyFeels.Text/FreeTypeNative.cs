// FreeType native layer for AmoyFeels.
//
// Ahwoo.Brutal.FreeType ships the native libraries plus the official C headers but NO
// managed API (same pattern as Ahwoo.Brutal.ZLib), so this file transcribes exactly the
// handful of functions and struct prefixes the atlas builder needs. Every declaration
// was verified against the headers shipped in the NuGet package:
//   build/natives/include/freetype/freetype.h  (FT_FaceRec, FT_GlyphSlotRec, FT_LOAD_*)
//   build/natives/include/freetype/ftimage.h   (FT_Bitmap, FT_PIXEL_MODE_*)
//   build/natives/include/freetype/fttypes.h   (typedefs)
//
// ABI NOTE — FreeType's FT_Long / FT_ULong / FT_Pos / FT_Fixed are C `long`, whose width
// is the ABI's native long: 8 bytes on LP64 (macOS/Linux) and 4 bytes on LLP64 (Windows).
// Pointers are 8 bytes on every 64-bit target. So a single flat struct cannot describe
// FT_FaceRec / FT_GlyphSlotRec on all platforms — the offsets after the first `long` field
// differ. This file therefore carries ONE layout per ABI (FaceRecView / GlyphSlotView for
// LP64, FaceRecViewLl64 / GlyphSlotViewLl64 for LLP64) and typed readers (ReadFace /
// ReadSlot) that pick the correct layout at runtime. Both layouts have fixed managed sizes
// on any 64-bit host (pointers are 8 there too), so VerifyLayouts() can assert both on any
// machine — it throws at first use if a field offset ever drifts from the C headers.
//
// FT_Int/FT_UInt are `int` (4 bytes) and FT_Short/FT_UShort are 16-bit on all platforms.

using System.Runtime.InteropServices;

namespace AmoyFeels;

internal static unsafe partial class FreeTypeNative
{
    /// <summary>True on LP64 (macOS/Linux, native long = 8 bytes); false on LLP64 (Windows, native long = 4 bytes).</summary>
    internal static readonly bool Long64 = !OperatingSystem.IsWindows();

    /// <summary>FT_LOAD_RENDER (freetype.h FT_LOAD_ enum): render the glyph to a bitmap on load.</summary>
    internal const int LoadRender = 1 << 2;

    /// <summary>FT_LOAD_NO_HINTING (freetype.h FT_LOAD_ enum): load the glyph outline without
    /// hinting. Required at tiny sizes — several faces (e.g. macOS Helvetica.ttc) refuse to
    /// hint below 8px and FT_Load_Char fails with error 133 while FT_Set_Pixel_Sizes lied OK.</summary>
    internal const int LoadNoHinting = 1 << 1;

    /// <summary>FT_LOAD_NO_BITMAP (freetype.h): skip embedded bitmap strikes — SDF generation
    /// only works from scalable outlines.</summary>
    internal const int LoadNoBitmap = 1 << 3;

    /// <summary>FT_LOAD_COLOR (freetype.h): load embedded color bitmaps (sbix / CBDT / COLR —
    /// the emoji path). Output pixel mode is BGRA, premultiplied, sRGB.</summary>
    internal const int LoadColor = 1 << 20;

    /// <summary>FT_LOAD_TARGET_SDF (freetype.h): render the glyph as a signed distance field.
    /// FT_RENDER_MODE_SDF = 5 in FT_Render_Mode (NORMAL, LIGHT, MONO, LCD, LCD_V, SDF) and
    /// FT_LOAD_TARGET_(x) = ((x) &amp; 15) &lt;&lt; 16 — verified against the headers shipped in
    /// Ahwoo.Brutal.FreeType 2026.10.2. Output: 8-bit distance bytes, 128 = edge, spread = 8.</summary>
    internal const int LoadTargetSdf = 5 << 16;

    /// <summary>FT_PIXEL_MODE_GRAY (ftimage.h): 8-bit coverage bitmap, one byte per pixel.</summary>
    internal const int PixelModeGray = 2;

    /// <summary>FT_PIXEL_MODE_MONO (ftimage.h): 1-bit bitmap, MSB-first, `pitch` bytes per row.</summary>
    internal const int PixelModeMono = 1;

    /// <summary>FT_PIXEL_MODE_BGRA (ftimage.h, value 7): 8-bit premultiplied BGRA color image
    /// (emoji bitmaps from FT_LOAD_COLOR). Enum order: NONE, MONO, GRAY, GRAY2, GRAY4, LCD,
    /// LCD_V, BGRA — verified against the shipped ftimage.h.</summary>
    internal const int PixelModeBgra = 7;

    [LibraryImport("freetype")]
    internal static partial int FT_Init_FreeType(nint* library);

    [LibraryImport("freetype")]
    internal static partial int FT_Done_FreeType(nint library);

    [LibraryImport("freetype")]
    internal static partial int FT_New_Face(nint library, byte* path, nint faceIndex, nint* face);

    [LibraryImport("freetype")]
    internal static partial int FT_Done_Face(nint face);

    [LibraryImport("freetype")]
    internal static partial int FT_Set_Pixel_Sizes(nint face, uint pixelWidth, uint pixelHeight);

    [LibraryImport("freetype")]
    internal static partial int FT_Load_Char(nint face, nint charCode, int loadFlags);

    /// <summary>FT_Get_Char_Index: the glyph index for a codepoint, or 0 when unmapped.
    /// MUST be checked before FT_Load_Char — an unmapped codepoint silently loads glyph 0
    /// (.notdef) without error, which would shadow the emoji fallback chain.</summary>
    [LibraryImport("freetype")]
    internal static partial nint FT_Get_Char_Index(nint face, nint charCode);

    // P/Invoke note: FT_New_Face's faceIndex and FT_Load_Char's charCode are C `long`/
    // FT_ULong. They are passed in a 64-bit register on all 64-bit targets and the callee
    // reads the native-long low half; for the small values we send (0, a code point) the
    // `nint` parameter is safe on both ABIs. The struct LAYOUT is what needs the per-ABI
    // split below — that is where a too-wide field would corrupt every later offset.

    // ------------------------------------------------------------- ABI-correct views
    //
    // FaceRecView / GlyphSlotView are the LP64 layout (native long = 8). The *Ll64
    // variants use `int` for the C `long` fields (4 bytes on Windows). Both use nint/byte*
    // for pointers (8 bytes everywhere). Field order matches the C headers; the compiler
    // inserts the same padding C does, EXCEPT where a nested struct is flattened (see
    // PadAfterFormat). VerifyLayouts() asserts the resulting offsets.

    /// <summary>
    /// Prefix of FT_FaceRec (freetype.h) — LP64 layout. Offsets: NumGlyphs@32,
    /// UnitsPerEm@136, Ascender@138, Descender@140, Height@142, Glyph@152, Size@160.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FaceRecView
    {
        public nint NumFaces;
        public nint FaceIndex;
        public nint FaceFlags;
        public nint StyleFlags;
        public nint NumGlyphs;
        public byte* FamilyName;
        public byte* StyleName;
        public int NumFixedSizes;
        public nint AvailableSizes;
        public int NumCharmaps;
        public nint Charmaps;
        public nint GenericData;
        public nint GenericFinalizer;
        public nint BboxXMin;
        public nint BboxYMin;
        public nint BboxXMax;
        public nint BboxYMax;
        public ushort UnitsPerEm;
        public short Ascender;
        public short Descender;
        public short Height;
        public short MaxAdvanceWidth;
        public short MaxAdvanceHeight;
        public short UnderlinePosition;
        public short UnderlineThickness;
        public nint Glyph;
        public nint Size;
        public nint Charmap;
    }

    /// <summary>
    /// Prefix of FT_FaceRec (freetype.h) — LLP64 layout (Windows). Offsets: NumGlyphs@16,
    /// UnitsPerEm@104, Ascender@106, Descender@108, Height@110, Glyph@120, Size@128.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FaceRecViewLl64
    {
        public int NumFaces;
        public int FaceIndex;
        public int FaceFlags;
        public int StyleFlags;
        public int NumGlyphs;
        public byte* FamilyName;
        public byte* StyleName;
        public int NumFixedSizes;
        public nint AvailableSizes;
        public int NumCharmaps;
        public nint Charmaps;
        public nint GenericData;
        public nint GenericFinalizer;
        public int BboxXMin;
        public int BboxYMin;
        public int BboxXMax;
        public int BboxYMax;
        public ushort UnitsPerEm;
        public short Ascender;
        public short Descender;
        public short Height;
        public short MaxAdvanceWidth;
        public short MaxAdvanceHeight;
        public short UnderlinePosition;
        public short UnderlineThickness;
        public nint Glyph;
        public nint Size;
        public nint Charmap;
    }

    /// <summary>
    /// Prefix of FT_GlyphSlotRec (freetype.h) through bitmap_left/bitmap_top — LP64 layout.
    /// Offsets: AdvanceX@128, Format@144 (enum is 4 bytes + 4 pad before the 8-aligned
    /// FT_Bitmap), BitmapRows@152, BitmapWidth@156, BitmapPitch@160, BitmapBuffer@168,
    /// BitmapNumGrays@176, BitmapPixelMode@178, BitmapLeft@192, BitmapTop@196.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GlyphSlotView
    {
        public nint Library;
        public nint Face;
        public nint Next;
        public uint GlyphIndex;
        public nint GenericData;
        public nint GenericFinalizer;
        public nint MetricsWidth;
        public nint MetricsHeight;
        public nint MetricsHoriBearingX;
        public nint MetricsHoriBearingY;
        public nint MetricsHoriAdvance;
        public nint MetricsVertBearingX;
        public nint MetricsVertBearingY;
        public nint MetricsVertAdvance;
        public nint LinearHoriAdvance;
        public nint LinearVertAdvance;
        public nint AdvanceX;
        public nint AdvanceY;
        public int Format;
        // FT_Bitmap is a nested struct aligned to 8 (it contains a pointer), so the C
        // compiler pads 4 bytes after the 4-byte enum to start it on an 8-byte boundary.
        // Flattening the struct into sequential fields LOSES that struct-level alignment,
        // so the padding is reproduced explicitly — verified empirically against the
        // shipped dylib (rows read 0 without it).
        public int PadAfterFormat;
        public uint BitmapRows;
        public uint BitmapWidth;
        public int BitmapPitch;
        public byte* BitmapBuffer;
        public ushort BitmapNumGrays;
        public byte BitmapPixelMode;
        public byte BitmapPaletteMode;
        public nint BitmapPalette;
        public int BitmapLeft;
        public int BitmapTop;
    }

    /// <summary>
    /// Prefix of FT_GlyphSlotRec (freetype.h) — LLP64 layout (Windows). Offsets:
    /// AdvanceX@88, Format@96, BitmapRows@104, BitmapWidth@108, BitmapPitch@112,
    /// BitmapBuffer@120, BitmapNumGrays@128, BitmapPixelMode@130, BitmapLeft@144, BitmapTop@148.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GlyphSlotViewLl64
    {
        public nint Library;
        public nint Face;
        public nint Next;
        public uint GlyphIndex;
        public nint GenericData;
        public nint GenericFinalizer;
        public int MetricsWidth;
        public int MetricsHeight;
        public int MetricsHoriBearingX;
        public int MetricsHoriBearingY;
        public int MetricsHoriAdvance;
        public int MetricsVertBearingX;
        public int MetricsVertBearingY;
        public int MetricsVertAdvance;
        public int LinearHoriAdvance;
        public int LinearVertAdvance;
        public int AdvanceX;
        public int AdvanceY;
        public int Format;
        public int PadAfterFormat;
        public uint BitmapRows;
        public uint BitmapWidth;
        public int BitmapPitch;
        public byte* BitmapBuffer;
        public ushort BitmapNumGrays;
        public byte BitmapPixelMode;
        public byte BitmapPaletteMode;
        public nint BitmapPalette;
        public int BitmapLeft;
        public int BitmapTop;
    }

    // ------------------------------------------------------------- ABI-correct readers

    /// <summary>The FT_FaceRec fields the atlas needs, snapped out of the native face for the running ABI.</summary>
    internal readonly struct FaceMetrics
    {
        internal FaceMetrics(nint glyph, ushort unitsPerEm, short ascender, short descender, short height)
        {
            Glyph = glyph;
            UnitsPerEm = unitsPerEm;
            Ascender = ascender;
            Descender = descender;
            Height = height;
        }

        /// <summary>FT_GlyphSlot pointer — pass to <see cref="ReadSlot"/>.</summary>
        internal readonly nint Glyph;
        internal readonly ushort UnitsPerEm;
        internal readonly short Ascender;
        internal readonly short Descender;
        internal readonly short Height;
    }

    /// <summary>The FT_GlyphSlotRec bitmap + advance fields the atlas needs, for the running ABI.</summary>
    internal readonly struct GlyphBitmap
    {
        internal GlyphBitmap(nint advanceX, uint width, uint rows, int left, int top,
            int pitch, byte* buffer, ushort numGrays, byte pixelMode)
        {
            AdvanceX = advanceX;
            Width = width;
            Rows = rows;
            Left = left;
            Top = top;
            Pitch = pitch;
            Buffer = buffer;
            NumGrays = numGrays;
            PixelMode = pixelMode;
        }

        /// <summary>FT_Pos (26.6 fixed) horizontal advance.</summary>
        internal readonly nint AdvanceX;
        internal readonly uint Width;
        internal readonly uint Rows;
        internal readonly int Left;
        internal readonly int Top;
        internal readonly int Pitch;
        internal readonly byte* Buffer;
        internal readonly ushort NumGrays;
        internal readonly byte PixelMode;
    }

    /// <summary>Read the FT_FaceRec prefix correctly for the running ABI.</summary>
    internal static FaceMetrics ReadFace(byte* face)
    {
        if (Long64)
        {
            var v = (FaceRecView*)face;
            return new FaceMetrics(v->Glyph, v->UnitsPerEm, v->Ascender, v->Descender, v->Height);
        }
        else
        {
            var v = (FaceRecViewLl64*)face;
            return new FaceMetrics(v->Glyph, v->UnitsPerEm, v->Ascender, v->Descender, v->Height);
        }
    }

    /// <summary>Read the FT_GlyphSlotRec prefix correctly for the running ABI.</summary>
    internal static GlyphBitmap ReadSlot(byte* slot)
    {
        if (Long64)
        {
            var v = (GlyphSlotView*)slot;
            return new GlyphBitmap(v->AdvanceX, v->BitmapWidth, v->BitmapRows,
                v->BitmapLeft, v->BitmapTop, v->BitmapPitch, v->BitmapBuffer,
                v->BitmapNumGrays, v->BitmapPixelMode);
        }
        else
        {
            var v = (GlyphSlotViewLl64*)slot;
            return new GlyphBitmap(v->AdvanceX, v->BitmapWidth, v->BitmapRows,
                v->BitmapLeft, v->BitmapTop, v->BitmapPitch, v->BitmapBuffer,
                v->BitmapNumGrays, v->BitmapPixelMode);
        }
    }

    // ------------------------------------------------------------- layout self-verify

    /// <summary>
    /// Assert every field offset against the value computed from the C headers, for BOTH
    /// ABIs (each layout has a fixed managed size on any 64-bit host, so both check here).
    /// Throws on the first mismatch — a struct that drifted from the headers can never be
    /// read silently wrong. Called by the public hook and by TextAbiSmoke.
    /// </summary>
    internal static void VerifyLayouts()
    {
        FaceRecView f = default;
        CheckLayout((byte*)&f.NumGlyphs - (byte*)&f, 32, "FaceRecView.NumGlyphs");
        CheckLayout((byte*)&f.UnitsPerEm - (byte*)&f, 136, "FaceRecView.UnitsPerEm");
        CheckLayout((byte*)&f.Ascender - (byte*)&f, 138, "FaceRecView.Ascender");
        CheckLayout((byte*)&f.Height - (byte*)&f, 142, "FaceRecView.Height");
        CheckLayout((byte*)&f.Glyph - (byte*)&f, 152, "FaceRecView.Glyph");

        GlyphSlotView g = default;
        CheckLayout((byte*)&g.AdvanceX - (byte*)&g, 128, "GlyphSlotView.AdvanceX");
        CheckLayout((byte*)&g.Format - (byte*)&g, 144, "GlyphSlotView.Format");
        CheckLayout((byte*)&g.BitmapRows - (byte*)&g, 152, "GlyphSlotView.BitmapRows");
        CheckLayout((byte*)&g.BitmapWidth - (byte*)&g, 156, "GlyphSlotView.BitmapWidth");
        CheckLayout((byte*)&g.BitmapPitch - (byte*)&g, 160, "GlyphSlotView.BitmapPitch");
        CheckLayout((byte*)&g.BitmapBuffer - (byte*)&g, 168, "GlyphSlotView.BitmapBuffer");
        CheckLayout((byte*)&g.BitmapNumGrays - (byte*)&g, 176, "GlyphSlotView.BitmapNumGrays");
        CheckLayout((byte*)&g.BitmapPixelMode - (byte*)&g, 178, "GlyphSlotView.BitmapPixelMode");
        CheckLayout((byte*)&g.BitmapLeft - (byte*)&g, 192, "GlyphSlotView.BitmapLeft");
        CheckLayout((byte*)&g.BitmapTop - (byte*)&g, 196, "GlyphSlotView.BitmapTop");

        FaceRecViewLl64 f2 = default;
        CheckLayout((byte*)&f2.NumGlyphs - (byte*)&f2, 16, "FaceRecViewLl64.NumGlyphs");
        CheckLayout((byte*)&f2.UnitsPerEm - (byte*)&f2, 104, "FaceRecViewLl64.UnitsPerEm");
        CheckLayout((byte*)&f2.Ascender - (byte*)&f2, 106, "FaceRecViewLl64.Ascender");
        CheckLayout((byte*)&f2.Height - (byte*)&f2, 110, "FaceRecViewLl64.Height");
        CheckLayout((byte*)&f2.Glyph - (byte*)&f2, 120, "FaceRecViewLl64.Glyph");

        GlyphSlotViewLl64 g2 = default;
        CheckLayout((byte*)&g2.AdvanceX - (byte*)&g2, 88, "GlyphSlotViewLl64.AdvanceX");
        CheckLayout((byte*)&g2.Format - (byte*)&g2, 96, "GlyphSlotViewLl64.Format");
        CheckLayout((byte*)&g2.BitmapRows - (byte*)&g2, 104, "GlyphSlotViewLl64.BitmapRows");
        CheckLayout((byte*)&g2.BitmapWidth - (byte*)&g2, 108, "GlyphSlotViewLl64.BitmapWidth");
        CheckLayout((byte*)&g2.BitmapPitch - (byte*)&g2, 112, "GlyphSlotViewLl64.BitmapPitch");
        CheckLayout((byte*)&g2.BitmapBuffer - (byte*)&g2, 120, "GlyphSlotViewLl64.BitmapBuffer");
        CheckLayout((byte*)&g2.BitmapNumGrays - (byte*)&g2, 128, "GlyphSlotViewLl64.BitmapNumGrays");
        CheckLayout((byte*)&g2.BitmapPixelMode - (byte*)&g2, 130, "GlyphSlotViewLl64.BitmapPixelMode");
        CheckLayout((byte*)&g2.BitmapLeft - (byte*)&g2, 144, "GlyphSlotViewLl64.BitmapLeft");
        CheckLayout((byte*)&g2.BitmapTop - (byte*)&g2, 148, "GlyphSlotViewLl64.BitmapTop");
    }

    private static void CheckLayout(long actual, int expected, string what)
    {
        if (actual != expected)
            throw new InvalidOperationException(
                $"FreeType ABI layout mismatch: {what} is at offset {actual}, expected {expected}. " +
                "The struct drifted from the C headers — reads would be silently wrong.");
    }
}
