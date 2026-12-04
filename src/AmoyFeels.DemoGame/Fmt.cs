namespace AmoyFeels.DemoGame;

/// <summary>
/// Small formatting helpers for the demo's debug tooling.
/// <see cref="FormatBytes"/> allocates (rare paths only: console lines, the benchmark
/// result block). The <c>Put</c> overloads write into a caller-owned span with ZERO
/// allocations — the "stats for nerds" panel formats into reusable buffers every frame.
/// </summary>
static class Fmt
{
    /// <summary>Human-readable byte count ("812 KB" / "214.3 MB"). Allocates a string.</summary>
    public static string FormatBytes(long bytes) =>
        bytes < 1024L * 1024L ? $"{bytes / 1024f:F0} KB" : $"{bytes / (1024f * 1024f):F1} MB";

    public static int Put(Span<char> dst, int pos, string text)
    {
        text.AsSpan().CopyTo(dst[pos..]);
        return pos + text.Length;
    }

    public static int Put(Span<char> dst, int pos, int value)
    {
        value.TryFormat(dst[pos..], out var written);
        return pos + written;
    }

    public static int Put(Span<char> dst, int pos, long value)
    {
        value.TryFormat(dst[pos..], out var written);
        return pos + written;
    }

    public static int Put(Span<char> dst, int pos, float value, string format = "F1")
    {
        value.TryFormat(dst[pos..], out var written, format);
        return pos + written;
    }
}
