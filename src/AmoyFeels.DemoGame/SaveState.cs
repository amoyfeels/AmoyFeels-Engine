// SaveState — the demo's save-game components and their explicit serializers
// for AmoyFeels.Save. The save format stores ECS entities whose components are
// registered here; the sandbox scene captures/restores through these structs.
//
// REGISTRATION ORDER = TYPE KEYS. AmoyFeels.Save keys components by registration
// index, so NEVER reorder the Register calls below — only append new ones at the
// end (and bump SaveFormat.Version + add an ISaveMigration when a payload changes).

using AmoyFeels.Ecs;
using AmoyFeels.Save;
using AmoyFeels.Numerics;

namespace AmoyFeels.DemoGame;

/// <summary>
/// Sandbox gameplay state: what the player actually did — where they are, how fast,
/// the score, and which coins are taken (coin positions included so `spawn`-added
/// coins survive the round-trip too).
/// </summary>
struct SandboxSaveState
{
    public float2 PlayerPos;
    public float2 PlayerVel;
    public float2 CameraPos;
    public int Score;
    public float2[] CoinPos;
    public bool[] CoinCollected;
}

/// <summary>Scene routing + VN story position (node id; reveal restarts — v1 limit).</summary>
struct MetaState
{
    public string ActiveScene;
    public string VnNodeId;
    public string VnEnding;
}

static class SaveState
{
    public const int SlotCount = 3;

    /// <summary>Builds the registry ONCE per process (per-type registration is single-shot).</summary>
    public static SaveRegistry CreateRegistry()
    {
        var registry = new SaveRegistry();
        registry.Register<SandboxSaveState>(WriteSandbox, ReadSandbox); // type key 0 — never move
        registry.Register<MetaState>(WriteMeta, ReadMeta);               // type key 1 — never move
        return registry;
    }

    /// <summary>Captures both components into one entity and writes slot <paramref name="slot"/>.</summary>
    public static void Save(SaveSlots slots, SaveRegistry registry, int slot, in SandboxSaveState sandbox, in MetaState meta)
    {
        var world = new World();
        var entity = world.Create();
        world.Add(entity, sandbox);
        world.Add(entity, meta);
        slots.Save(slot, world, registry, new SaveMeta
        {
            Version = SaveFormat.Version,
            TimestampUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Title = $"Sandbox — score {sandbox.Score}",
        });
    }

    /// <summary>Loads slot <paramref name="slot"/> into a fresh world and returns its components.</summary>
    /// <exception cref="SaveCorruptedException">The file is damaged or truncated.</exception>
    /// <exception cref="SaveVersionException">The file predates the current format.</exception>
    public static (SandboxSaveState Sandbox, MetaState Meta) Load(SaveSlots slots, SaveRegistry registry, int slot)
    {
        var world = new World();
        slots.Load(slot, world, registry);

        Span<Entity> buffer = stackalloc Entity[8];
        world.Query<SandboxSaveState>(buffer, out var n);
        if (n == 0)
            throw new InvalidDataException($"slot {slot} contains no sandbox state");
        var sandbox = world.Get<SandboxSaveState>(buffer[0]);

        world.Query<MetaState>(buffer, out n);
        if (n == 0)
            throw new InvalidDataException($"slot {slot} contains no meta state");
        var meta = world.Get<MetaState>(buffer[0]);
        return (sandbox, meta);
    }

    // ---- payload serializers (explicit, zero reflection) ----

    static void WriteSandbox(BinaryWriter w, SandboxSaveState s)
    {
        WriteFloat2(w, s.PlayerPos);
        WriteFloat2(w, s.PlayerVel);
        WriteFloat2(w, s.CameraPos);
        w.Write(s.Score);
        w.Write(s.CoinPos.Length);
        foreach (var pos in s.CoinPos)
            WriteFloat2(w, pos);
        foreach (var collected in s.CoinCollected)
            w.Write(collected);
    }

    static SandboxSaveState ReadSandbox(BinaryReader r)
    {
        var state = new SandboxSaveState
        {
            PlayerPos = ReadFloat2(r),
            PlayerVel = ReadFloat2(r),
            CameraPos = ReadFloat2(r),
            Score = r.ReadInt32(),
        };
        var count = r.ReadInt32();
        if (count < 0 || count > 100_000)
            throw new InvalidDataException($"implausible coin count {count} in save");
        state.CoinPos = new float2[count];
        for (var i = 0; i < count; i++)
            state.CoinPos[i] = ReadFloat2(r);
        state.CoinCollected = new bool[count];
        for (var i = 0; i < count; i++)
            state.CoinCollected[i] = r.ReadBoolean();
        return state;
    }

    static void WriteMeta(BinaryWriter w, MetaState m)
    {
        w.Write(m.ActiveScene ?? "");
        w.Write(m.VnNodeId ?? "");
        w.Write(m.VnEnding ?? "");
    }

    static MetaState ReadMeta(BinaryReader r) => new()
    {
        ActiveScene = r.ReadString(),
        VnNodeId = r.ReadString(),
        VnEnding = r.ReadString(),
    };

    static void WriteFloat2(BinaryWriter w, float2 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
    }

    static float2 ReadFloat2(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle());
}
