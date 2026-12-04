// FreeType native layer for AmoyFeels.Text.
//
// Ahwoo.Brutal.FreeType ships the native libraries plus the official C headers but NO
// managed API (same pattern as Ahwoo.Brutal.ZLib), so this file transcribes exactly the
// handful of functions and struct prefixes the atlas builder needs. Every declaration
// was verified against the headers shipped in the NuGet package:
//   build/natives/include/freetype/freetype.h  (FT_FaceRec, FT_GlyphSlotRec, FT_LOAD_*)
//   build/natives/include/freetype/ftimage.h   (FT_Bitmap, FT_PIXEL_MODE_*)
//   build/natives/include/freetype/fttypes.h   (typedefs)
//
// ABI NOTE — the struct views assume the LP64 ABI (macOS/Linux), where
// FT_Long/FT_ULong/FT_Pos/FT_Fixed are `signed long` = 8 bytes. On Windows (LLP64,
// `long` = 4 bytes) the offsets differ and these views are NOT valid; FontAtlas guards
// with a clear exception. FT_Int/FT_UInt are `int` (4) and FT_Short/FT_UShort are
// 16-bit on all platforms.
//
// Verified offsets (LP64) kept alongside each field group as documentation.
using System.Runtime.InteropServices;

namespace AmoyFeels.Text;

internal static unsafe partial class FreeTypeNative
{
    /// <summary>FT_LOAD_RENDER (freetype.h FT_LOAD_ enum): render the glyph to a bitmap on load.</summary>
    internal const int LoadRender = 1 << 2;

    /// <summary>FT_PIXEL_MODE_GRAY (ftimage.h): 8-bit coverage bitmap, one byte per pixel.</summary>
    internal const int PixelModeGray = 2;

    /// <summary>FT_PIXEL_MODE_MONO (ftimage.h): 1-bit bitmap, MSB-first, `pitch` bytes per row.</summary>
    internal const int PixelModeMono = 1;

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

    /// <summary>
    /// Prefix of FT_FaceRec (freetype.h). Offsets (LP64): NumGlyphs@32, UnitsPerEm@136,
    /// Ascender@138, Descender@140, Height@142, Glyph@152, Size@160.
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
    /// Prefix of FT_GlyphSlotRec (freetype.h) through bitmap_left/bitmap_top.
    /// Offsets (LP64): AdvanceX@128, Format@144 (enum is 4 bytes + 4 pad before the
    /// 8-aligned FT_Bitmap), BitmapRows@152, BitmapWidth@156, BitmapPitch@160,
    /// BitmapBuffer@168, BitmapNumGrays@176, BitmapPixelMode@178, BitmapLeft@192,
    /// BitmapTop@196.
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
        // FT_Bitmap is aligned to 8 (it contains a pointer), so the C compiler pads 4
        // bytes after the 4-byte enum to start the nested struct at a 8-byte boundary.
        // A flattened C# view must reproduce that padding explicitly — verified
        // empirically against the shipped dylib (rows read 0 without it).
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
}
