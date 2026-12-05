// Bmp — minimal 32bpp BMP writer so the demo's hot-reloadable assets are REAL
// files (stb_image reads uncompressed 32bpp BMP). Demo plumbing only: the
// procedural art is seeded to disk on first run, then loaded back through
// TextureLoader so editing the file hot-reloads (see AssetWatcher).

using System.Buffers.Binary;

namespace AmoyFeels.DemoGame;

static class Bmp
{
    /// <summary>Writes tightly-packed RGBA8 pixels as a bottom-up 32bpp BMP.</summary>
    public static void Save(string path, int width, int height, byte[] rgba)
    {
        var rowStride = width * 4;
        var pixelBytes = rowStride * height;
        var file = new byte[14 + 40 + pixelBytes];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), 14 + 40);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), height);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(26), 1);   // planes
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(28), 32);  // bpp
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), pixelBytes);
        for (var y = 0; y < height; y++)
        {
            var src = (height - 1 - y) * rowStride;
            var dst = 54 + y * rowStride;
            for (var x = 0; x < width; x++)
            {
                file[dst + x * 4 + 0] = rgba[src + x * 4 + 2];   // B
                file[dst + x * 4 + 1] = rgba[src + x * 4 + 1];   // G
                file[dst + x * 4 + 2] = rgba[src + x * 4 + 0];   // R
                file[dst + x * 4 + 3] = rgba[src + x * 4 + 3];   // A
            }
        }
        File.WriteAllBytes(path, file);
    }
}
