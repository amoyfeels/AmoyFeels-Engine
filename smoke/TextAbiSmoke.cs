/*
 * TextAbiSmoke
 *
 * Verifies the FreeType interop struct layouts against the C headers for BOTH ABIs
 * (LP64 and LLP64). FreeTypeNative.VerifyLayouts() checks every field offset of both
 * layouts — and because each layout has a fixed managed size on any 64-bit host, this
 * runs on macOS and still catches a Windows (LLP64) drift, and vice versa. This is the
 * ship-blocker guard: a too-wide `long` field would silently corrupt every later offset.
 *
 * Then drives the running-ABI readers through a REAL SDF bake: a system font is
 * rasterised through SdfAtlas with FT_RENDER_MODE_SDF, and the atlas page must contain
 * true distance bytes (values straddling the 128 edge) — proving ReadFace / ReadSlot
 * read a sane FT_GlyphSlot and the SDF render mode is live.
 *
 * Prints "TextAbiSmoke OK" and exits 0.
 * Revision 3: SDF pipeline (the coverage-bitmap atlas is retired).
 */
#:project ../src/AmoyFeels.Text/AmoyFeels.Text.csproj


using AmoyFeels;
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
    Console.WriteLine("TextAbiSmoke OK");
    return;
}

using (var atlas = new SdfAtlas(fontPath, 24))
{
    Require(atlas.LineHeight > 0, $"LineHeight should be positive (FT_FaceRec metric), got {atlas.LineHeight}");
    Require(atlas.TryGetGlyph('A', out var a) && a.HasImage, "glyph 'A' should bake an SDF image");
    Require(!a.Emoji, "'A' from the primary face is not an emoji glyph");

    // The page must hold true SDF bytes: values BELOW 128 (outside) and ABOVE 128 (inside)
    // both present around the glyph — a coverage bitmap (0..255 alpha) would fail this.
    var page = atlas.Pages[a.Page].Rgba;
    var below = 0;
    var above = 0;
    for (var i = 0; i < page.Length; i += 4)
    {
        if (page[i] > 0 && page[i] < 128) below++;
        if (page[i] > 128) above++;
    }
    Require(below > 50 && above > 50,
        $"SDF page should straddle the 128 edge (below: {below}, above: {above})");

    Console.WriteLine($"font: {fontPath}  lineHeight={atlas.LineHeight:F2}  " +
                      $"pages={atlas.PageCount}  sdf below/above edge: {below}/{above}");
}

// 3) Tiny sizes: SDF output ignores hinting, so the old error-133 hinter refusal cannot
// bite — but construction at tiny pixel heights still proves FT_Set_Pixel_Sizes +
// FT_Load_Char(' ') work down the whole chain.
foreach (var h in new[] { 4, 7, 8, 12 })
{
    using var tiny = new SdfAtlas(fontPath, h);
    Require(tiny.TryGetGlyph('A', out var g) && g.HasImage, $"tiny atlas ({h}px) should bake 'A'");
}
Console.WriteLine("tiny-size atlases OK: 4, 7, 8, 12 px");

Console.WriteLine("TextAbiSmoke OK");
