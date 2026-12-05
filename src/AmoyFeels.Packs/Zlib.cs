using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace AmoyFeels.Packs;

/// <summary>
/// Minimal zlib interop for pack compression.
/// <para>
/// <c>Ahwoo.Brutal.ZLib</c> distributes the native zlib libraries but ships NO managed
/// API (Brutal.ZLib.dll is an empty facade assembly), so the two entry points this
/// package needs are imported directly from the bundled native library ("zlib" resolves
/// to zlib.dll / libzlib.so / libzlib.dylib through .NET's default probing).
/// </para>
/// <para>
/// zlib's <c>uLong</c> is C's <c>unsigned long</c>: 32-bit on Windows (LLP64) and
/// 64-bit elsewhere (LP64) — hence the two marshalling variants. Every signature is
/// blittable (pointers + integers), so the source-generated import is AOT-safe.
/// </para>
/// </summary>
internal static unsafe partial class Zlib
{
    private const int ZDefaultCompression = -1;
    private const int ZBufError = -5;

    static Zlib() => NativeLibrary.SetDllImportResolver(typeof(Zlib).Assembly, ResolveNative);

    /// <summary>
    /// "zlib" matches the NuGet-bundled libzlib.* natives (the name the import uses),
    /// but bare systems provide z/libz (POSIX) or zlib1.dll (Windows) instead — the
    /// arm64 CI legs have no bundled natives and rely on the system library. Probe
    /// both families, bundled first. Returns IntPtr.Zero to let .NET throw its usual
    /// DllNotFoundException naming the library.
    /// </summary>
    private static IntPtr ResolveNative(string name, Assembly asm, DllImportSearchPath? search)
    {
        if (name != "zlib")
            return IntPtr.Zero;
        string[] candidates = OperatingSystem.IsWindows()
            ? ["zlib", "zlib1", "libzlib", "libz"]
            : ["zlib", "libz.so.1", "libz", "z"];
        foreach (var c in candidates)
            if (NativeLibrary.TryLoad(c, asm, DllImportSearchPath.SafeDirectories, out var handle))
                return handle;
        return IntPtr.Zero;
    }

    [LibraryImport("zlib", EntryPoint = "compress2")]
    private static partial int Compress2_64(byte* dest, ref ulong destLen, byte* src, ulong srcLen, int level);

    [LibraryImport("zlib", EntryPoint = "compress2")]
    private static partial int Compress2_32(byte* dest, ref uint destLen, byte* src, uint srcLen, int level);

    [LibraryImport("zlib", EntryPoint = "uncompress")]
    private static partial int Uncompress_64(byte* dest, ref ulong destLen, byte* src, ulong srcLen);

    [LibraryImport("zlib", EntryPoint = "uncompress")]
    private static partial int Uncompress_32(byte* dest, ref uint destLen, byte* src, uint srcLen);

    /// <summary>Exact port of zlib's own compressBound(): upper bound of the compressed size.</summary>
    private static int Bound(int sourceLen) =>
        sourceLen + (sourceLen >> 12) + (sourceLen >> 14) + (sourceLen >> 25) + 13;

    /// <summary>Compresses to a zlib stream (RFC 1950). Throws on native failure.</summary>
    internal static byte[] Compress(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return [];

        var dest = new byte[Bound(data.Length)];
        int status;
        int destLen;
        unsafe
        {
            fixed (byte* destPtr = dest)
            fixed (byte* srcPtr = data)
            {
                if (OperatingSystem.IsWindows())
                {
                    uint len = (uint)dest.Length;
                    status = Compress2_32(destPtr, ref len, srcPtr, (uint)data.Length, ZDefaultCompression);
                    destLen = (int)len;
                }
                else
                {
                    ulong len = (ulong)dest.Length;
                    status = Compress2_64(destPtr, ref len, srcPtr, (ulong)data.Length, ZDefaultCompression);
                    destLen = (int)len;
                }
            }
        }

        if (status != 0)
            throw new IOException($"zlib compress2 failed with status {status}.");
        Array.Resize(ref dest, destLen);
        return dest;
    }

    /// <summary>
    /// Decompresses a zlib stream into a buffer of exactly <paramref name="expectedSize"/>
    /// bytes. Throws <see cref="InvalidDataException"/> on corrupt data or a size mismatch.
    /// </summary>
    internal static byte[] Decompress(ReadOnlySpan<byte> data, int expectedSize)
    {
        if (expectedSize < 0)
            throw new InvalidDataException($"Negative uncompressed size {expectedSize}.");
        if (expectedSize == 0)
            return [];

        var dest = new byte[expectedSize];
        int status;
        int destLen;
        unsafe
        {
            fixed (byte* destPtr = dest)
            fixed (byte* srcPtr = data)
            {
                if (OperatingSystem.IsWindows())
                {
                    uint len = (uint)dest.Length;
                    status = Uncompress_32(destPtr, ref len, srcPtr, (uint)data.Length);
                    destLen = (int)len;
                }
                else
                {
                    ulong len = (ulong)dest.Length;
                    status = Uncompress_64(destPtr, ref len, srcPtr, (ulong)data.Length);
                    destLen = (int)len;
                }
            }
        }

        if (status != 0)
            throw new InvalidDataException(
                status == ZBufError
                    ? $"zlib uncompress failed: output buffer too small (status {status})."
                    : $"zlib uncompress failed: data is corrupt (status {status}).");
        if (destLen != expectedSize)
            throw new InvalidDataException($"Uncompressed size mismatch: expected {expectedSize}, got {destLen}.");
        return dest;
    }
}
