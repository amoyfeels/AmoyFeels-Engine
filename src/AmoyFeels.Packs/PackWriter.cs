using System.IO;
using System.Text;

namespace AmoyFeels.Packs;

/// <summary>
/// Writes AMOY asset packs — the engine's binary asset container.
/// <para>
/// Format <c>AMOY</c> v1, little-endian throughout:
/// </para>
/// <code>
///   offset  size  field
///   0       4     magic "AMOY"
///   4       1     version (1)
///   5       4     entry count (int32)
///   then per entry, in insertion order:
///     4     name length in bytes (int32)
///     N     name, UTF-8
///     8     uncompressed size (int64)
///     8     stored size (int64)
///     1     compression: 0 = raw, 1 = zlib (RFC 1950)
///     4     CRC-32 of the UNCOMPRESSED data (uint32)
///     S     payload (stored size bytes)
/// </code>
/// <para>
/// The CRC covers the uncompressed bytes, so corruption is caught regardless of the
/// compression flag. <see cref="PackReader"/> verifies it on every read and throws
/// <see cref="InvalidDataException"/> on mismatch. This is a packaging and deterrence
/// layer (names + zlib keep casual extraction out), not cryptographic protection.
/// </para>
/// </summary>
public sealed class PackWriter : IDisposable
{
    internal const byte Version = 1;

    private sealed class Entry(string name, byte[] data, bool compress)
    {
        internal readonly string Name = name;
        internal readonly byte[] Data = data;
        internal readonly bool Compress = compress;
    }

    private readonly List<Entry> _entries = [];
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>
    /// Adds an entry. Duplicate names throw. The data is copied; the caller's buffer is
    /// not retained. When <paramref name="compress"/> is true the entry is stored as
    /// zlib unless compression does not shrink it (then it is stored raw and the flag
    /// records that).
    /// </summary>
    public void Add(string name, ReadOnlySpan<byte> data, bool compress = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (!_names.Add(name))
            throw new ArgumentException($"An entry named '{name}' already exists.", nameof(name));
        _entries.Add(new Entry(name, data.ToArray(), compress));
    }

    /// <summary>
    /// Writes the container to <paramref name="path"/>, overwriting any existing file.
    /// The writer stays usable — <see cref="Save"/> may be called again (e.g. to write
    /// the same pack elsewhere) until <see cref="Dispose"/>.
    /// </summary>
    public void Save(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.UTF8);

        writer.Write("AMOY"u8);
        writer.Write(Version);
        writer.Write(_entries.Count);
        foreach (var entry in _entries)
        {
            var nameBytes = Encoding.UTF8.GetBytes(entry.Name);
            var crc = Crc32.Compute(entry.Data);

            byte[] stored = entry.Data;
            var compression = (byte)0;
            if (entry.Compress && entry.Data.Length > 0)
            {
                var compressed = Zlib.Compress(entry.Data);
                if (compressed.Length < entry.Data.Length)
                {
                    stored = compressed;
                    compression = 1;
                }
            }

            writer.Write(nameBytes.Length);
            writer.Write(nameBytes);
            writer.Write((long)entry.Data.Length);
            writer.Write((long)stored.Length);
            writer.Write(compression);
            writer.Write(crc);
            writer.Write(stored);
        }
    }

    /// <summary>Clears the writer's entries. The pack file is not affected.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _entries.Clear();
        _names.Clear();
    }
}
