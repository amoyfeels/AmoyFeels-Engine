using AmoyFeels.Ecs;

namespace AmoyFeels.Save;

/// <summary>Header summary of a slot, cheap to read without applying components.</summary>
public struct SaveSlotInfo
{
    /// <summary>False when the slot file does not exist.</summary>
    public bool Exists;

    /// <summary>False when the file exists but is corrupt (or its version is unreadable).</summary>
    public bool Valid;

    /// <summary>Body version on disk.</summary>
    public int Version;

    /// <summary>Unix seconds recorded when the slot was written.</summary>
    public long TimestampUnix;

    /// <summary>Player-facing title; empty when the slot is missing or invalid.</summary>
    public string Title;
}

/// <summary>
/// Thin slot management over <see cref="SaveGame" />: numbered files
/// <c>slot-N.asav</c> in one directory (created on demand).
/// </summary>
public sealed class SaveSlots
{
    private readonly string _directory;

    /// <summary>Opens (and creates) the slots directory.</summary>
    public SaveSlots(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = directory;
        Directory.CreateDirectory(_directory);
    }

    /// <summary>The slots directory.</summary>
    public string DirectoryPath => _directory;

    /// <summary>Full paths of existing slot files, sorted by slot number.</summary>
    public string[] List()
    {
        var files = System.IO.Directory.GetFiles(_directory, "slot-*.asav");
        Array.Sort(files, (a, b) => SlotNumberOf(a).CompareTo(SlotNumberOf(b)));
        return files;
    }

    /// <summary>Full path for a slot (whether or not it exists).</summary>
    public string PathFor(int slot)
    {
        if (slot < 0)
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "Slot numbers are non-negative.");
        return System.IO.Path.Combine(_directory, $"slot-{slot}.asav");
    }

    /// <summary>Probes a slot's header. Missing or corrupt slots report <see cref="SaveSlotInfo.Valid" /> = false.</summary>
    public SaveSlotInfo Get(int slot)
    {
        var path = PathFor(slot);
        if (!File.Exists(path))
            return new SaveSlotInfo { Exists = false, Valid = false, Title = string.Empty };

        try
        {
            var (meta, _) = SaveGame.ReadEnvelope(path);
            return new SaveSlotInfo
            {
                Exists = true,
                Valid = true,
                Version = meta.Version,
                TimestampUnix = meta.TimestampUnix,
                Title = meta.Title,
            };
        }
        catch (Exception e) when (e is SaveCorruptedException or SaveVersionException)
        {
            return new SaveSlotInfo { Exists = true, Valid = false, Title = string.Empty };
        }
    }

    /// <summary>Saves the world into a slot (overwrites).</summary>
    public void Save(int slot, World world, SaveRegistry registry, SaveMeta meta) =>
        SaveGame.Save(PathFor(slot), world, registry, meta);

    /// <summary>Loads a slot into the world (appends — see <see cref="SaveGame" />).</summary>
    public SaveLoadResult Load(int slot, World world, SaveRegistry registry, ISaveMigration? migration = null) =>
        SaveGame.Load(PathFor(slot), world, registry, migration);

    /// <summary>Deletes a slot file if present. Idempotent.</summary>
    public void Delete(int slot) => File.Delete(PathFor(slot));

    private static int SlotNumberOf(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        return int.TryParse(name.AsSpan("slot-".Length), out var n) ? n : int.MaxValue;
    }
}
