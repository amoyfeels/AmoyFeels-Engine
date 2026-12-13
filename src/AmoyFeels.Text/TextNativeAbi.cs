using System.Text;

namespace AmoyFeels;

/// <summary>
/// Public hook exposing the FreeType interop layout self-check. The native struct views in
/// FreeTypeNative must match the C headers byte-for-byte on every ABI; this validates that
/// and throws on the first drift. TextAbiSmoke calls it (the structs themselves are internal).
/// </summary>
public static class TextNativeAbi
{
    /// <summary>Throws InvalidOperationException if any FreeType field offset drifted from the headers.</summary>
    public static void VerifyNativeLayouts() => FreeTypeNative.VerifyLayouts();

    /// <summary>True when the running ABI treats C `long` as 8 bytes (LP64); false on Windows (LLP64).</summary>
    public static bool NativeLongIs64 => FreeTypeNative.Long64;

    /// <summary>
    /// Diagnostic probe: loads one codepoint from a face and snaps the raw placement
    /// metrics (bitmap_left / bitmap_top / size / pixel mode / advance) for either render
    /// mode. Used by the text metrics probe to verify that the SDF renderer compensates
    /// its spread in the bitmap metrics (ink position preserved vs coverage bitmaps).
    /// </summary>
    public static (int Left, int Top, int Width, int Height, byte Mode, float Advance) ProbeGlyphMetrics(
        string fontPath, int pixelHeight, int codepoint, bool sdf)
    {
        unsafe
        {
            nint lib = 0, face = 0;
            var initErr = FreeTypeNative.FT_Init_FreeType(&lib);
            if (initErr != 0)
                throw new InvalidOperationException($"FT_Init_FreeType failed with FreeType error {initErr}.");
            try
            {
                int err;
                var pathBytes = Encoding.UTF8.GetBytes(fontPath + "\0");
                fixed (byte* p = pathBytes)
                {
                    err = FreeTypeNative.FT_New_Face(lib, p, 0, &face);
                    if (err != 0)
                        throw new InvalidOperationException($"FT_New_Face('{fontPath}') failed with FreeType error {err}.");
                }
                err = FreeTypeNative.FT_Set_Pixel_Sizes(face, 0, (uint)pixelHeight);
                if (err != 0)
                    throw new InvalidOperationException($"FT_Set_Pixel_Sizes failed with FreeType error {err}.");

                var flags = FreeTypeNative.LoadRender
                    | (sdf ? FreeTypeNative.LoadTargetSdf | FreeTypeNative.LoadNoBitmap : 0);
                err = FreeTypeNative.FT_Load_Char(face, codepoint, flags);
                if (err != 0)
                    throw new InvalidOperationException($"FT_Load_Char('{(char)codepoint}') failed with FreeType error {err}.");

                var faceMetrics = FreeTypeNative.ReadFace((byte*)face);
                var slot = FreeTypeNative.ReadSlot((byte*)faceMetrics.Glyph);
                return (slot.Left, slot.Top, (int)slot.Width, (int)slot.Rows, slot.PixelMode, slot.AdvanceX / 64f);
            }
            finally
            {
                if (face != 0) FreeTypeNative.FT_Done_Face(face);
                if (lib != 0) FreeTypeNative.FT_Done_FreeType(lib);
            }
        }
    }
}
