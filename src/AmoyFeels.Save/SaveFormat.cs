namespace AmoyFeels.Save;

/// <summary>File-format constants and the on-disk layout.</summary>
/// <remarks>
/// <para>
/// ENVELOPE (stable across versions, little-endian):
/// <c>"ASAV"</c> (4 bytes) | int32 version | int64 timestampUnix | string title
/// | body bytes | uint32 CRC-32 of the body (IEEE, zlib-compatible).
/// </para>
/// <para>
/// BODY (version 1): int32 entityCount | int32 componentCount | records, one per
/// component instance, entity-major and sorted by saved entity id:
/// <c>int32 savedEntityId | int32 typeKey | int32 payloadLength | payload</c>.
/// </para>
/// <para>
/// <c>typeKey</c> is the component's <b>registration index</b> in the
/// <see cref="SaveRegistry" /> used to write the file (0-based, registration order).
/// Keep registration order stable across releases, or remap keys in an
/// <see cref="ISaveMigration" />.
/// </para>
/// <para>
/// Only REGISTERED component types are written; unregistered components (render
/// caches, scratch state) are skipped — partial saves are a feature. On load,
/// records whose typeKey is not registered in the loading registry are skipped
/// (forward compatibility when a type is retired).
/// </para>
/// </remarks>
public static class SaveFormat
{
    /// <summary>File magic ("ASAV").</summary>
    public static ReadOnlySpan<byte> Magic => "ASAV"u8;

    /// <summary>Current body-layout version.</summary>
    public const int Version = 1;
}

/// <summary>Save metadata stored in the file header.</summary>
public struct SaveMeta
{
    /// <summary>Body-layout version the file was written with.</summary>
    public int Version;

    /// <summary>Unix seconds when the save was written (writer sets it; loader reports it).</summary>
    public long TimestampUnix;

    /// <summary>Player-facing slot title.</summary>
    public string Title;
}

/// <summary>Summary of a completed save or load.</summary>
public struct SaveLoadResult
{
    /// <summary>Header metadata (loaded files report what is on disk).</summary>
    public SaveMeta Meta;

    /// <summary>Entities written (save) or created (load).</summary>
    public int EntityCount;

    /// <summary>Component instances written (save) or applied (load).</summary>
    public int ComponentCount;
}

/// <summary>
/// Upgrades a save BODY from an older version to the current one. The envelope
/// (magic/version/meta/CRC) is stable across versions; only the body layout
/// changes, so a migration receives the raw old body and returns the same data
/// re-encoded in the current body layout. Implementations must be AOT-safe
/// (no reflection) like the rest of the engine.
/// </summary>
public interface ISaveMigration
{
    /// <summary>True if this migration can upgrade files written with <paramref name="fromVersion" />.</summary>
    bool CanMigrate(int fromVersion);

    /// <summary>
    /// Rewrites <paramref name="oldBody" /> (the CRC-verified body of a version
    /// <paramref name="fromVersion" /> file) into the current body layout.
    /// </summary>
    byte[] Migrate(int fromVersion, SaveMeta meta, byte[] oldBody);
}

/// <summary>Thrown when a save file is truncated, mis-magicked, or fails its CRC check.</summary>
public sealed class SaveCorruptedException : Exception
{
    /// <summary>Creates the exception with a diagnostic message.</summary>
    public SaveCorruptedException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a file's body version is not current and no
/// <see cref="ISaveMigration" /> accepted it.
/// </summary>
public sealed class SaveVersionException : Exception
{
    /// <summary>Creates the exception with a diagnostic message.</summary>
    public SaveVersionException(string message)
        : base(message)
    {
    }
}
