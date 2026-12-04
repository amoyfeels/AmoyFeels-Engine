using System.IO;
using System.Text;

namespace AmoyFeels.Packs;

/// <summary>
/// Reads AMOY asset packs written by <see cref="PackWriter"/> (format documented there).
/// The entry table is parsed up front and payloads are read on demand; every read
/// verifies the entry's CRC-32 and throws <see cref="InvalidDataException"/> on
/// corruption. Single entries are limited to <see cref="int.MaxValue"/> bytes.
/// </summary>
public sealed class PackReader : IDisposable
{
    private sealed class EntryInfo
    {
        internal string Name = "";
        internal long UncompressedSize;
        internal long StoredSize;
        internal byte Compression;
        internal uint Crc;
        internal long PayloadOffset;
    }

    private readonly FileStream _stream;
    private readonly BinaryReader _reader;
    private readonly Dictionary<string, EntryInfo> _byName = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>Entry names in pack order.</summary>
    public string[] Entries { get; }

    /// <summary>Total bytes of the payloads as stored on disk (what compression achieved).</summary>
    public long CompressedSize { get; }

    /// <summary>Total bytes the entries occupy once decompressed.</summary>
    public long UncompressedSize { get; }

    /// <summary>Opens a pack and parses its entry table. Throws on a bad header.</summary>
    public PackReader(string path)
    {
        _stream = File.OpenRead(path);
        _reader = new BinaryReader(_stream, Encoding.UTF8);
        try
        {
            var magic = _reader.ReadBytes(4);
            if (magic.Length != 4 || magic[0] != (byte)'A' || magic[1] != (byte)'M' || magic[2] != (byte)'O' || magic[3] != (byte)'Y')
                throw new InvalidDataException($"'{path}' is not an AMOY pack (bad magic).");

            var version = _reader.ReadByte();
            if (version != PackWriter.Version)
                throw new InvalidDataException($"Unsupported AMOY version {version} (expected {PackWriter.Version}).");

            var count = _reader.ReadInt32();
            if (count < 0)
                throw new InvalidDataException($"Invalid entry count {count}.");

            var names = new string[count];
            long storedTotal = 0;
            long uncompressedTotal = 0;
            for (var i = 0; i < count; i++)
            {
                var nameLen = _reader.ReadInt32();
                if (nameLen <= 0 || nameLen > 4096)
                    throw new InvalidDataException($"Invalid name length {nameLen} at entry {i}.");
                var name = Encoding.UTF8.GetString(_reader.ReadBytes(nameLen));

                var uncompressedSize = _reader.ReadInt64();
                var storedSize = _reader.ReadInt64();
                var compression = _reader.ReadByte();
                var crc = _reader.ReadUInt32();
                if (uncompressedSize < 0 || uncompressedSize > int.MaxValue)
                    throw new InvalidDataException($"Entry '{name}' has unsupported uncompressed size {uncompressedSize}.");
                if (storedSize < 0 || storedSize > int.MaxValue)
                    throw new InvalidDataException($"Entry '{name}' has unsupported stored size {storedSize}.");
                if (compression > 1)
                    throw new InvalidDataException($"Entry '{name}' has unknown compression flag {compression}.");

                var payloadOffset = _stream.Position;
                if (payloadOffset + storedSize > _stream.Length)
                    throw new InvalidDataException($"Entry '{name}' payload runs past the end of the file (truncated pack).");
                _stream.Position = payloadOffset + storedSize;

                var info = new EntryInfo
                {
                    Name = name,
                    UncompressedSize = uncompressedSize,
                    StoredSize = storedSize,
                    Compression = compression,
                    Crc = crc,
                    PayloadOffset = payloadOffset,
                };
                if (!_byName.TryAdd(name, info))
                    throw new InvalidDataException($"Duplicate entry name '{name}'.");

                names[i] = name;
                storedTotal += storedSize;
                uncompressedTotal += uncompressedSize;
            }

            Entries = names;
            CompressedSize = storedTotal;
            UncompressedSize = uncompressedTotal;
        }
        catch
        {
            _reader.Dispose();
            _stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads an entry (decompressing and CRC-verifying it). False when the name is not
    /// in the pack (<paramref name="data"/> is then an empty array).
    /// </summary>
    public bool TryGet(string name, out byte[] data)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_byName.TryGetValue(name, out var entry))
        {
            data = [];
            return false;
        }

        _stream.Position = entry.PayloadOffset;
        var stored = _reader.ReadBytes((int)entry.StoredSize);
        if (stored.Length != (int)entry.StoredSize)
            throw new InvalidDataException($"Entry '{name}' payload is truncated.");

        var raw = entry.Compression == 1 ? Zlib.Decompress(stored, (int)entry.UncompressedSize) : stored;
        var crc = Crc32.Compute(raw);
        if (crc != entry.Crc)
            throw new InvalidDataException(
                $"Entry '{name}' failed CRC verification (expected {entry.Crc:X8}, got {crc:X8}) — pack data is corrupt.");

        data = raw;
        return true;
    }

    /// <summary>Closes the pack file.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _reader.Dispose();
        _stream.Dispose();
    }
}
