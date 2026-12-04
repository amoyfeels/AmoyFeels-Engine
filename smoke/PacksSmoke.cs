/*
 * PacksSmoke
 *
 * Round-trip test for AmoyFeels.Packs: writes an AMOY pack (a raw text entry, 64 KB of
 * zeros, a 16x16 RGBA fake texture), reopens it, verifies every entry comes back
 * byte-identical, checks the entry listing and size counters, verifies CRC catches
 * corruption on a COPY of the file, deletes the temp files, prints "PacksSmoke OK".
 */
#:project ../src/AmoyFeels.Packs/AmoyFeels.Packs.csproj

using System.Text;
using AmoyFeels.Packs;

var text = Encoding.UTF8.GetBytes("AmoyFeels asset pack smoke — hello, café! 33 bytes-ish.");
var zeros = new byte[64 * 1024];
var texture = new byte[16 * 16 * 4];
for (var i = 0; i < texture.Length; i++)
    texture[i] = (byte)(i * 7); // deterministic compressible pattern

var path = Path.Combine(Path.GetTempPath(), $"amoyfeels-pack-{Guid.NewGuid():N}.amoy");
var corruptPath = path + ".corrupt";
try
{
    using (var writer = new PackWriter())
    {
        writer.Add("readme.txt", text, compress: false);
        writer.Add("zeros.bin", zeros, compress: true);
        writer.Add("textures/fake.rgba", texture, compress: true);
        writer.Save(path);
    }

    using (var reader = new PackReader(path))
    {
        // Entry listing, in insertion order.
        var expected = new[] { "readme.txt", "zeros.bin", "textures/fake.rgba" };
        if (!reader.Entries.SequenceEqual(expected))
            throw new Exception($"Entries mismatch: [{string.Join(", ", reader.Entries)}]");
        Console.WriteLine($"Entries: {string.Join(", ", reader.Entries)}");

        // Round-trip byte-identical.
        Check(reader, "readme.txt", text);
        Check(reader, "zeros.bin", zeros);
        Check(reader, "textures/fake.rgba", texture);

        // Missing name returns false.
        if (reader.TryGet("nope", out _))
            throw new Exception("TryGet returned true for a missing entry.");

        // Size counters.
        var expectedUncompressed = (long)text.Length + zeros.Length + texture.Length;
        if (reader.UncompressedSize != expectedUncompressed)
            throw new Exception($"UncompressedSize {reader.UncompressedSize} != {expectedUncompressed}");
        if (reader.CompressedSize >= reader.UncompressedSize)
            throw new Exception($"CompressedSize {reader.CompressedSize} should be smaller than {reader.UncompressedSize}.");
        var fileLength = new FileInfo(path).Length;
        Console.WriteLine(
            $"sizes: stored payloads {reader.CompressedSize} B, uncompressed {reader.UncompressedSize} B, " +
            $"file {fileLength} B — ratio {100.0 * reader.CompressedSize / reader.UncompressedSize:F1}%");
    }

    // Corruption: flip the last file byte (inside the final entry's payload) on a copy;
    // either the zlib stream or the CRC must reject the read.
    File.Copy(path, corruptPath, overwrite: true);
    var bytes = File.ReadAllBytes(corruptPath);
    bytes[^1] ^= 0xFF;
    File.WriteAllBytes(corruptPath, bytes);
    try
    {
        using var bad = new PackReader(corruptPath);
        bad.TryGet("textures/fake.rgba", out _);
        throw new Exception("corruption NOT detected — CRC/decompress check failed its job!");
    }
    catch (InvalidDataException e)
    {
        Console.WriteLine($"corruption detected as expected: {e.Message}");
    }

    // Writer API: duplicate names throw.
    try
    {
        using var writer = new PackWriter();
        writer.Add("dup", [1, 2, 3]);
        writer.Add("dup", [4, 5, 6]);
        throw new Exception("duplicate name NOT rejected!");
    }
    catch (ArgumentException e)
    {
        Console.WriteLine($"duplicate rejected as expected: {e.Message}");
    }

    Console.WriteLine("PacksSmoke OK");
}
finally
{
    File.Delete(path);
    File.Delete(corruptPath);
}

static void Check(PackReader reader, string name, byte[] expected)
{
    if (!reader.TryGet(name, out var data))
        throw new Exception($"entry '{name}' missing");
    if (!data.AsSpan().SequenceEqual(expected))
        throw new Exception($"entry '{name}' round-trip mismatch ({data.Length} vs {expected.Length} bytes)");
}
