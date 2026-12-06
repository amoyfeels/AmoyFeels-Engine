using System.Buffers.Binary;

namespace AmoyFeels.Packs;

/// <summary>
/// Minimal deterministic PNG encoder for in-game screenshots (8-bit truecolour + alpha,
/// no interlace, scanline filter 0). The heavy lifting is <see cref="Zlib"/>'s compress2;
/// this file is the PNG chunk framing (signature, IHDR, IDAT, IEND) and the CRC32 every
/// chunk carries. Same input encodes to the same bytes on every platform — screenshots
/// and smoke assertions depend on that.
/// <para>
/// Deliberately not a decoder: tests verify the output with an independent reader
/// (System.IO.Compression.ZLibStream in CaptureSmoke), and the in-game seam is
/// write-only (AmoyFeels.Render's <c>FrameCapture.SavePng</c>).
/// </para>
/// </summary>
public static class Png
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Encodes tightly packed RGBA8 pixels (width × height × 4, row-major, row 0 = top)
    /// into a PNG byte stream. Throws on size mismatches.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "PNG width must be positive.");
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height), "PNG height must be positive.");
        if (rgba.Length != width * height * 4)
            throw new ArgumentException($"RGBA length {rgba.Length} does not match {width}x{height}x4 = {width * height * 4}.");

        // Scanlines: one filter byte (0 = None) per row, then that row's raw pixels.
        var raw = new byte[height * (1 + width * 4)];
        for (var y = 0; y < height; y++)
        {
            var dst = y * (1 + width * 4);
            raw[dst] = 0;
            rgba.Slice(y * width * 4, width * 4).CopyTo(raw.AsSpan(dst + 1));
        }

        var idat = Zlib.Compress(raw);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;  // bit depth: 8 bits per channel
        ihdr[9] = 6;  // colour type: truecolour with alpha (RGBA)
        ihdr[10] = 0; // compression: deflate (zlib stream in IDAT)
        ihdr[11] = 0; // filter: adaptive, but only filter 0 is emitted
        ihdr[12] = 0; // interlace: none

        using var stream = new MemoryStream(8 + 25 + 12 + idat.Length + 12);
        stream.Write(Signature);
        WriteChunk(stream, "IHDR"u8, ihdr);
        WriteChunk(stream, "IDAT"u8, idat);
        WriteChunk(stream, "IEND"u8, []);
        return stream.ToArray();
    }

    /// <summary>Encodes the pixels and writes the PNG to <paramref name="path"/> (overwrites).</summary>
    public static void Save(ReadOnlySpan<byte> rgba, int width, int height, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllBytes(path, Encode(rgba, width, height));
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        stream.Write(length);
        stream.Write(type);
        stream.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(type, data));
        stream.Write(crc);
    }

    /// <summary>IEEE CRC32 over the chunk's type bytes followed by its data bytes.</summary>
    private static uint Crc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in type)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }

        return table;
    }
}
