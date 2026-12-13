/*
 * TextMetricsProbe — temporary: compare FreeType's COVERAGE vs SDF glyph bitmap
 * placement (bitmap_left / bitmap_top / size) for the same face + codepoint. If the
 * SDF renderer compensates the spread in its metrics, the ink lands identically and
 * scene layouts are unaffected by the migration.
 */
#:project ../src/AmoyFeels.Text/AmoyFeels.Text.csproj

using System.Text;
using AmoyFeels;

var fontPath = SystemFont.FindSystemFont() ?? throw new InvalidOperationException("no font");

unsafe
{
    foreach (var (label, sdf) in new[] { ("COVERAGE", false), ("SDF     ", true) })
    {
        var m = TextNativeAbi.ProbeGlyphMetrics(fontPath, 30, 'T', sdf);
        Console.WriteLine($"{label}: left={m.Left} top={m.Top} w={m.Width} h={m.Height} mode={m.Mode} advance={m.Advance:F2}");
    }
}

Console.WriteLine("TextMetricsProbe OK (metrics above are informational)");
