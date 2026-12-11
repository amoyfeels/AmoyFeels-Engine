using System.Text;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Snapshots an ECS <see cref="World" /> to an ASAV file and restores it again.
/// See <see cref="SaveFormat" /> for the on-disk layout.
/// </summary>
/// <remarks>
/// Load APPENDS to the target world: entities are re-created via
/// <see cref="World.Create" /> and receive NEW ids (the world never recycles or
/// reuses ids). Pass a fresh world, or destroy existing entities first, if you
/// want a clean restore. Cross-entity references stored inside component
/// payloads are the game's business — re-map them on load if ids matter.
/// </remarks>
public static class SaveGame
{
    /// <summary>
    /// Writes every entity that has at least one REGISTERED component to
    /// <paramref name="path" /> (overwrites). Unregistered components are skipped.
    /// </summary>
    public static void Save(string path, World world, SaveRegistry registry, SaveMeta meta)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(registry);
        if (string.IsNullOrEmpty(meta.Title))
            throw new ArgumentException("SaveMeta.Title must be non-empty.", nameof(meta));

        meta.Version = SaveFormat.Version;

        // 1. Collect every entity that has at least one registered component.
        var idSet = new HashSet<int>();
        foreach (var handler in registry.Handlers)
            handler.Collect(world, idSet);
        var ids = new List<int>(idSet);
        ids.Sort();

        // 2. Serialize each component instance (entity-major, deterministic).
        var records = new List<(int EntityId, int TypeKey, byte[] Payload)>();
        foreach (var id in ids)
        {
            var entity = world.GetEntity(id);
            foreach (var handler in registry.Handlers)
            {
                if (!handler.Has(world, entity))
                    continue;

                using var payloadStream = new MemoryStream();
                using (var payloadWriter = new BinaryWriter(payloadStream, Encoding.UTF8, leaveOpen: true))
                    handler.WritePayload(payloadWriter, world, entity);
                records.Add((id, handler.Key, payloadStream.ToArray()));
            }
        }

        // 3. Body + envelope (atomic write via temp file + rename so crashes never truncate saves).
        var body = EncodeBody(ids.Count, records);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var file = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: false))
            {
                file.Write(SaveFormat.Magic);
                file.Write(SaveFormat.Version);
                file.Write(meta.TimestampUnix);
                file.Write(meta.Title);
                file.Write(body);
                file.Write(Crc32.Compute(body));
                file.Flush();
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmpPath); } catch { /* best-effort cleanup */ }
            throw;
        }
    }

    /// <summary>
    /// Restores a save into <paramref name="world" /> (APPENDS — see the class
    /// remarks). Records whose type key is not registered are skipped.
    /// </summary>
    /// <exception cref="SaveCorruptedException">File is truncated, mis-magicked, or fails its CRC.</exception>
    /// <exception cref="SaveVersionException">Body version is not current and no <paramref name="migration" /> accepted it.</exception>
    public static SaveLoadResult Load(
        string path,
        World world,
        SaveRegistry registry,
        ISaveMigration? migration = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(registry);

        var (meta, body) = ReadEnvelope(path);

        if (meta.Version != SaveFormat.Version)
        {
            if (migration is null || !migration.CanMigrate(meta.Version))
                throw new SaveVersionException(
                    $"Save '{path}' has body version {meta.Version}, current is {SaveFormat.Version}, " +
                    "and no ISaveMigration accepted it.");
            body = migration.Migrate(meta.Version, meta, body) ??
                   throw new SaveCorruptedException($"Migration for version {meta.Version} returned no body.");
        }

        return DecodeBody(body, world, registry, meta);
    }

    /// <summary>
    /// Reads and fully validates a file's envelope without applying components
    /// (used by <see cref="SaveSlots.Get" />). Throws on corruption.
    /// </summary>
    internal static (SaveMeta Meta, byte[] Body) ReadEnvelope(string path)
    {
        byte[] raw;
        try
        {
            raw = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SaveCorruptedException($"Save '{path}' could not be read: {e.Message}");
        }

        const int headerMin = 4 + 4 + 8 + 4 + 4; // magic + version + timestamp + title length + crc
        if (raw.Length < headerMin)
            throw new SaveCorruptedException($"Save '{path}' is truncated ({raw.Length} bytes).");

        using var reader = new BinaryReader(new MemoryStream(raw, writable: false), Encoding.UTF8);

        var magic = reader.ReadBytes(4);
        if (!magic.AsSpan().SequenceEqual(SaveFormat.Magic))
            throw new SaveCorruptedException($"Save '{path}' has bad magic (not an ASAV file).");

        var meta = new SaveMeta
        {
            Version = reader.ReadInt32(),
            TimestampUnix = reader.ReadInt64(),
            Title = reader.ReadString(),
        };
        if (meta.Version < 0 || meta.Version > SaveFormat.Version)
            throw new SaveVersionException(
                $"Save '{path}' has body version {meta.Version}; this build understands 0..{SaveFormat.Version}.");

        // Body = everything between the title and the trailing CRC.
        var bodyStart = (int)reader.BaseStream.Position;
        var bodyLength = raw.Length - bodyStart - 4;
        if (bodyLength < 0)
            throw new SaveCorruptedException($"Save '{path}' is truncated (no CRC).");

        var body = raw.AsSpan(bodyStart, bodyLength).ToArray();
        var storedCrc = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(raw.Length - 4));
        if (Crc32.Compute(body) != storedCrc)
            throw new SaveCorruptedException($"Save '{path}' failed its CRC check (body damaged).");

        return (meta, body);
    }

    private static byte[] EncodeBody(int entityCount, List<(int EntityId, int TypeKey, byte[] Payload)> records)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(entityCount);
        writer.Write(records.Count);
        foreach (var (entityId, typeKey, payload) in records)
        {
            writer.Write(entityId);
            writer.Write(typeKey);
            writer.Write(payload.Length);
            writer.Write(payload);
        }
        writer.Flush();
        return stream.ToArray();
    }

    private static SaveLoadResult DecodeBody(byte[] body, World world, SaveRegistry registry, SaveMeta meta)
    {
        using var reader = new BinaryReader(new MemoryStream(body, writable: false), Encoding.UTF8);

        int entityCount, componentCount;
        try
        {
            entityCount = reader.ReadInt32();
            componentCount = reader.ReadInt32();
        }
        catch (EndOfStreamException)
        {
            throw new SaveCorruptedException("Save body is truncated in its header.");
        }

        if (entityCount < 0 || componentCount < 0)
            throw new SaveCorruptedException("Save body has negative counts.");

        var entities = new Dictionary<int, Entity>(entityCount);
        var applied = 0;

        try
        {
            for (var i = 0; i < componentCount; i++)
            {
                var savedId = reader.ReadInt32();
                var typeKey = reader.ReadInt32();
                var payloadLength = reader.ReadInt32();
                if (savedId <= 0 || payloadLength < 0)
                    throw new SaveCorruptedException($"Save body record {i} is malformed.");

                var payload = reader.ReadBytes(payloadLength);
                if (payload.Length != payloadLength)
                    throw new SaveCorruptedException($"Save body record {i} is truncated.");

                var handler = registry.FindByKey(typeKey);
                if (handler is null)
                    continue; // retired component type: skip (forward compatibility)

                if (!entities.TryGetValue(savedId, out var entity))
                {
                    entity = world.Create();
                    entities[savedId] = entity;
                }

                using var payloadReader = new BinaryReader(new MemoryStream(payload, writable: false), Encoding.UTF8);
                handler.Apply(payloadReader, world, entity);
                applied++;
            }
        }
        catch (EndOfStreamException)
        {
            throw new SaveCorruptedException("Save body is truncated mid-record.");
        }

        return new SaveLoadResult
        {
            Meta = meta,
            EntityCount = entities.Count,
            ComponentCount = applied,
        };
    }
}
