/*
 * SaveSmoke
 *
 * Headless smoke test for AmoyFeels.Save: round-trips a world through ASAV,
 * exercises SaveSlots, corruption rejection and a v0 -> v1 migration, then
 * prints "SaveSmoke OK". Verifies envelope CRC extraction (trailing bytes).
 */
#:project ../src/AmoyFeels.Save/AmoyFeels.Save.csproj

using System.Text;
using AmoyFeels.Ecs;
using AmoyFeels.Save;

var registry = new SaveRegistry();
registry.Register<SPos>(
    (w, v) => { w.Write(v.X); w.Write(v.Y); },
    r => new SPos { X = r.ReadSingle(), Y = r.ReadSingle() });
registry.Register<SHealth>(
    (w, v) => w.Write(v.Hp),
    r => new SHealth { Hp = r.ReadInt32() });
Console.WriteLine($"registered {registry.Count} component types (SPos=0, SHealth=1)");

var tempDir = Path.Combine(Path.GetTempPath(), "amoyfeels-save-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempDir);
var savePath = Path.Combine(tempDir, "world.asav");

try
{
    // ---- 1. Build a world: 6 entities with registered components, 4 junk-only. ----
    var world = new World();
    for (var i = 0; i < 6; i++)
    {
        var e = world.Create();
        world.Add(e, new SPos { X = 1.5f + i, Y = -2.25f - i });
        world.Add(e, new SHealth { Hp = 10 * (i + 1) });
    }
    for (var i = 0; i < 4; i++)
        world.Add(world.Create(), new SJunk { Data = 99 }); // unregistered: must be skipped

    var meta = new SaveMeta { Title = "smoke slot", TimestampUnix = 1_700_000_000 };
    SaveGame.Save(savePath, world, registry, meta);
    Console.WriteLine($"saved 10 entities (6 with registered components) -> {Path.GetFileName(savePath)}");

    // ---- 2. Load into a fresh world: counts + values round-trip, junk skipped. ----
    var loaded = new World();
    var result = SaveGame.Load(savePath, loaded, registry);
    Console.WriteLine($"loaded: entities={result.EntityCount} components={result.ComponentCount} " +
                      $"title='{result.Meta.Title}' version={result.Meta.Version}");
    Check(result.EntityCount == 6, "entity count (junk-only entities skipped)");
    Check(result.ComponentCount == 12, "component count");
    Check(result.Meta.Title == "smoke slot", "meta title round-trip");

    Span<Entity> ebuf = stackalloc Entity[16];
    loaded.Query<SPos>(ebuf, out var posCount);
    Check(posCount == 6, "SPos count after load");
    var found = false;
    for (var i = 0; i < posCount; i++)
        if (loaded.TryGet(ebuf[i], out SPos p) && p.X == 4.5f && p.Y == -5.25f)
            found = true;
    Check(found, "SPos values round-trip exactly (4.5, -5.25)");

    loaded.Query<SHealth>(ebuf, out var hpCount);
    Check(hpCount == 6, "SHealth count after load");
    var anyHp = false;
    for (var i = 0; i < hpCount; i++)
        if (loaded.TryGet(ebuf[i], out SHealth h) && h.Hp is >= 10 and <= 60)
            anyHp = true;
    Check(anyHp, "SHealth values present");

    loaded.Query<SJunk>(ebuf, out var junkCount);
    Check(junkCount == 0, "unregistered components skipped on save");

    // ---- 3. Slots: save 0 + 1, list, probe, delete. ----
    var slots = new SaveSlots(Path.Combine(tempDir, "slots"));
    slots.Save(0, world, registry, new SaveMeta { Title = "slot zero", TimestampUnix = 100 });
    slots.Save(1, world, registry, new SaveMeta { Title = "slot one", TimestampUnix = 200 });
    Check(slots.List().Length == 2, "slots list shows 2");
    var info = slots.Get(0);
    Check(info is { Exists: true, Valid: true, Title: "slot zero", Version: SaveFormat.Version }, "slot 0 header probe");
    Check(!slots.Get(5).Exists, "missing slot probes as not-exists");
    slots.Delete(1);
    Check(slots.List().Length == 1, "list shrinks after delete");
    Console.WriteLine("slots: save/list/probe/delete OK");

    // ---- 4. Corruption: flip one body byte, expect SaveCorruptedException. ----
    var raw = File.ReadAllBytes(savePath);
    raw[raw.Length / 2] ^= 0xFF;
    var corruptPath = Path.Combine(tempDir, "corrupt.asav");
    File.WriteAllBytes(corruptPath, raw);
    try
    {
        SaveGame.Load(corruptPath, new World(), registry);
        Fail("corrupt file was accepted");
    }
    catch (SaveCorruptedException e)
    {
        Console.WriteLine($"corruption rejected as expected: {e.Message}");
    }

    // ---- 5. Migration: a v0 file (1-based type keys) migrated to v1. ----
    var v0Body = BuildV0Body();
    var v0Path = Path.Combine(tempDir, "legacy-v0.asav");
    WriteEnvelope(v0Path, 0, new SaveMeta { Title = "legacy save", TimestampUnix = 50 }, v0Body);

    try
    {
        SaveGame.Load(v0Path, new World(), registry);
        Fail("v0 file was accepted without a migration");
    }
    catch (SaveVersionException)
    {
        Console.WriteLine("v0 without migration rejected with SaveVersionException (as expected)");
    }

    var migratedWorld = new World();
    var migrated = SaveGame.Load(v0Path, migratedWorld, registry, new V0KeyRemap());
    Console.WriteLine("migrated v0 -> v1");
    Check(migrated.EntityCount == 1 && migrated.ComponentCount == 2, "migrated file applied 1 entity / 2 components");
    Span<Entity> mbuf = stackalloc Entity[4];
    migratedWorld.Query<SPos>(mbuf, out var mCount);
    Check(mCount == 1, "migrated SPos present");
    migratedWorld.TryGet(mbuf[0], out SPos mp);
    Check(mp.X == 9.5f && mp.Y == 8.25f, "migrated SPos value");
    migratedWorld.Query<SHealth>(mbuf, out var mhCount);
    Check(mhCount == 1, "migrated SHealth present");
    migratedWorld.TryGet(mbuf[0], out SHealth mh);
    Check(mh.Hp == 42, "migrated SHealth value");

    Console.WriteLine("SaveSmoke OK");
}
finally
{
    Directory.Delete(tempDir, recursive: true);
}

return;

static void Check(bool ok, string what)
{
    if (!ok)
        Fail(what);
    Console.WriteLine($"  check OK: {what}");
}

static void Fail(string what)
{
    Console.WriteLine($"SaveSmoke FAIL: {what}");
    Environment.Exit(1);
}

// v0 body: same record layout as v1 but type keys are 1-BASED. The migration
// remaps them to the current 0-based registration index.
static byte[] BuildV0Body()
{
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
    w.Write(1); // entityCount
    w.Write(2); // componentCount
    w.Write(50); // savedEntityId
    w.Write(1); // typeKey (v0: SPos was key 1)
    w.Write(8); // payloadLength (2 floats)
    w.Write(9.5f);
    w.Write(8.25f);
    w.Write(50);
    w.Write(2); // typeKey (v0: SHealth was key 2)
    w.Write(4);
    w.Write(42);
    w.Flush();
    return ms.ToArray();
}

static void WriteEnvelope(string path, int version, SaveMeta meta, byte[] body)
{
    using var w = new BinaryWriter(File.Create(path), Encoding.UTF8);
    w.Write("ASAV"u8);
    w.Write(version);
    w.Write(meta.TimestampUnix);
    w.Write(meta.Title);
    w.Write(body);
    w.Write(Crc(body));
}

static uint Crc(ReadOnlySpan<byte> data)
{
    var crc = 0xFFFFFFFFu;
    foreach (var b in data)
    {
        var c = crc ^ b;
        for (var k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        crc = c;
    }
    return crc ^ 0xFFFFFFFFu;
}

struct SPos
{
    public float X;
    public float Y;
}

struct SHealth
{
    public int Hp;
}

struct SJunk
{
    public int Data;
}

/// <summary>v0 -> v1: rewrites 1-based type keys as the current 0-based keys.</summary>
sealed class V0KeyRemap : ISaveMigration
{
    public bool CanMigrate(int fromVersion) => fromVersion == 0;

    public byte[] Migrate(int fromVersion, SaveMeta meta, byte[] oldBody)
    {
        using var reader = new BinaryReader(new MemoryStream(oldBody, writable: false), Encoding.UTF8);
        using var outMs = new MemoryStream();
        using var writer = new BinaryWriter(outMs, Encoding.UTF8, leaveOpen: true);
        var entityCount = reader.ReadInt32();
        var componentCount = reader.ReadInt32();
        writer.Write(entityCount);
        writer.Write(componentCount);
        for (var i = 0; i < componentCount; i++)
        {
            var savedId = reader.ReadInt32();
            var v0Key = reader.ReadInt32();
            var len = reader.ReadInt32();
            var payload = reader.ReadBytes(len);
            writer.Write(savedId);
            writer.Write(v0Key - 1); // remap 1-based -> 0-based
            writer.Write(len);
            writer.Write(payload);
        }
        writer.Flush();
        return outMs.ToArray();
    }
}
