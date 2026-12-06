/*
 * TextAbiSmoke
 *
 * Verifies the FreeType interop struct layouts against the C headers for BOTH ABIs
 * (LP64 and LLP64). FreeTypeNative.VerifyLayouts() checks every field offset of both
 * layouts — and because each layout has a fixed managed size on any 64-bit host, this
 * runs on macOS and still catches a Windows (LLP64) drift, and vice versa. This is the
 * ship-blocker guard: a too-wide `long` field would silently corrupt every later offset.
 *
 * Then rasterises a system font through FontAtlas to prove the ABI-correct readers
 * (ReadFace / ReadSlot) drive real work on the running platform: LineHeight comes from
 * FT_FaceRec metrics and the RGBA buffer holds rasterised glyph coverage from FT_GlyphSlot.
 *
 * Prints "TextAbiSmoke OK" and exits 0.
 * Revision 1 (runfile cache-bust).
 */
#:project ../src/AmoyFeels.Text/AmoyFeels.Text.csproj

using AmoyFeels.Text;

static void Require(bool condition, string what)
{
    if (!condition)
        throw new Exception($"REQUIREMENT FAILED: {what}");
}

Console.WriteLine($"running ABI: native long is {(TextNativeAbi.NativeLongIs64 ? "8" : "4")} bytes " +
                  $"({(TextNativeAbi.NativeLongIs64 ? "LP64 — macOS/Linux" : "LLP64 — Windows")})");

// 1) Offset self-check for BOTH ABI layouts — throws on any drift from the C headers.
TextNativeAbi.VerifyNativeLayouts();
Console.WriteLine("FreeType struct layouts verified (LP64 + LLP64 field offsets match headers)");

// 2) End-to-end: drive the running-ABI readers through a real face + glyph slot.
var fontPath = SystemFont.FindSystemFont();
if (fontPath is null)
{
    Console.WriteLine("font read part SKIPPED (no system font)");
    // 3) Tiny sizes: several faces (macOS Helvetica.ttc among them) refuse the HINTER below
// 8px (FT_Load_Char error 133 while FT_Set_Pixel_Sizes reported success). FontAtlas must
// fall back to unhinted rendering there — pixelHeight >= 4 is the documented contract.
foreach (var h in new[] { 4, 7, 8, 12 })
{
    using var tiny = new FontAtlas(fontPath, h);
    Require(tiny.Width > 0 && tiny.Height > 0, $"tiny atlas ({h}px) should have area, got {tiny.Width}x{tiny.Height}");
    var any = false;
    for (var i = 3; i < tiny.Rgba.Length; i += 4)
        if (tiny.Rgba[i] > 0) { any = true; break; }
    Require(any, $"tiny atlas ({h}px) should rasterise coverage (regression: FT error 133 hinter refusal)");
}
Console.WriteLine("tiny-size atlases OK: 4, 7, 8, 12 px");

Console.WriteLine("TextAbiSmoke OK");
    return;
}

using (var atlas = new FontAtlas(fontPath!, 24))
{
    Require(atlas.LineHeight > 0, $"LineHeight should be positive (FT_FaceRec metric), got {atlas.LineHeight}");
    Require(atlas.Width > 0 && atlas.Height > 0, $"atlas should have area, got {atlas.Width}x{atlas.Height}");
    Require(atlas.Rgba.Length == atlas.Width * atlas.Height * 4,
        $"RGBA buffer should be W*H*4, got {atlas.Rgba.Length} for {atlas.Width}x{atlas.Height}");

    // At least one glyph must have rasterised real coverage (proves ReadSlot + Blit read a
    // sane FT_Bitmap: buffer pointer, pitch, num_grays). A wrong slot offset writes nothing.
    var covered = 0;
    for (var i = 3; i < atlas.Rgba.Length; i += 4)
        if (atlas.Rgba[i] > 0)
            covered++;
    Require(covered > 0, "at least one glyph pixel should have non-zero coverage");

    Console.WriteLine($"font: {fontPath}  lineHeight={atlas.LineHeight:F2}  " +
                      $"atlas={atlas.Width}x{atlas.Height}  coveredPixels={covered}");
}

// 3) Tiny sizes: several faces (macOS Helvetica.ttc among them) refuse the HINTER below
// 8px (FT_Load_Char error 133 while FT_Set_Pixel_Sizes reported success). FontAtlas must
// fall back to unhinted rendering there — pixelHeight >= 4 is the documented contract.
foreach (var h in new[] { 4, 7, 8, 12 })
{
    using var tiny = new FontAtlas(fontPath, h);
    Require(tiny.Width > 0 && tiny.Height > 0, $"tiny atlas ({h}px) should have area, got {tiny.Width}x{tiny.Height}");
    var any = false;
    for (var i = 3; i < tiny.Rgba.Length; i += 4)
        if (tiny.Rgba[i] > 0) { any = true; break; }
    Require(any, $"tiny atlas ({h}px) should rasterise coverage (regression: FT error 133 hinter refusal)");
}
Console.WriteLine("tiny-size atlases OK: 4, 7, 8, 12 px");

Console.WriteLine("TextAbiSmoke OK");
