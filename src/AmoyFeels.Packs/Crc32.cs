namespace AmoyFeels.Packs;

/// <summary>
/// CRC-32 (IEEE 802.3, polynomial 0xEDB88320) — bit-compatible with zlib's own
/// <c>crc32()</c>. Implemented managed on purpose: it avoids zlib's <c>uLong</c>
/// return-value marshalling (32-bit on Windows, 64-bit elsewhere) and keeps the
/// integrity check portable and AOT-safe.
/// </summary>
internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }

        return table;
    }

    /// <summary>Computes the CRC-32 of <paramref name="data"/> (zlib-compatible).</summary>
    internal static uint Compute(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}
