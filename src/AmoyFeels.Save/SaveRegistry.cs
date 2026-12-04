using AmoyFeels.Ecs;

namespace AmoyFeels.Save;

/// <summary>
/// Explicit per-type component serializers. Reflection-free by design: each
/// component type is registered with hand-written write/read delegates, so
/// NativeAOT never needs type metadata to serialize.
/// </summary>
/// <remarks>
/// The file's <c>typeKey</c> is the REGISTRATION INDEX (0-based). Keep the
/// registration order stable across releases of your game, or remap keys in an
/// <see cref="ISaveMigration" />.
/// </remarks>
public sealed class SaveRegistry
{
    private readonly List<ComponentHandler> _handlers = [];

    /// <summary>
    /// Registers serializers for component type <typeparamref name="T" />.
    /// Duplicate registration of the same type throws. Registration order is
    /// significant: it becomes the on-disk type key.
    /// </summary>
    public void Register<T>(Action<BinaryWriter, T> write, Func<BinaryReader, T> read)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(read);
        if (TypeMarker<T>.Claimed)
            throw new InvalidOperationException(
                $"Component type {typeof(T).Name} is already registered; each type may be registered once.");

        TypeMarker<T>.Claimed = true;
        _handlers.Add(new ComponentHandler<T>(_handlers.Count, write, read));
    }

    /// <summary>Number of registered component types.</summary>
    public int Count => _handlers.Count;

    // ---- internals used by SaveGame only ----

    internal IReadOnlyList<ComponentHandler> Handlers => _handlers;

    internal ComponentHandler? FindByKey(int key) =>
        key >= 0 && key < _handlers.Count && _handlers[key].Key == key ? _handlers[key] : null;

    /// <summary>Per-type one-shot flag so a type can only ever be registered once.</summary>
    private static class TypeMarker<T>
        where T : struct
    {
        public static bool Claimed;
    }
}

/// <summary>
/// Non-generic view of one registered component type. Internal: only
/// <see cref="SaveGame" /> walks handlers.
/// </summary>
internal abstract class ComponentHandler
{
    /// <summary>On-disk type key = registration index.</summary>
    public abstract int Key { get; }

    /// <summary>Adds the ids of every entity that has this component.</summary>
    public abstract void Collect(World world, HashSet<int> entityIds);

    /// <summary>True if the entity has this component.</summary>
    public abstract bool Has(World world, Entity entity);

    /// <summary>Writes the component payload (no length prefix — the codec adds it).</summary>
    public abstract void WritePayload(BinaryWriter writer, World world, Entity entity);

    /// <summary>Reads a payload and applies it to the entity.</summary>
    public abstract void Apply(BinaryReader reader, World world, Entity entity);
}

internal sealed class ComponentHandler<T> : ComponentHandler
    where T : struct
{
    private readonly Action<BinaryWriter, T> _write;
    private readonly Func<BinaryReader, T> _read;

    public ComponentHandler(int key, Action<BinaryWriter, T> write, Func<BinaryReader, T> read)
    {
        Key = key;
        _write = write;
        _read = read;
    }

    public override int Key { get; }

    public override void Collect(World world, HashSet<int> entityIds)
    {
        // World.Query<T> fills a span and TRUNCATES at its length with no paging,
        // so grow-and-retry until the query returns fewer than the buffer holds.
        var size = 256;
        while (true)
        {
            var buffer = new Entity[size];
            world.Query<T>(buffer, out var count);
            for (var i = 0; i < count; i++)
                entityIds.Add(buffer[i].Id);
            if (count < size)
                return;
            size *= 2;
        }
    }

    public override bool Has(World world, Entity entity) => world.Has<T>(entity);

    public override void WritePayload(BinaryWriter writer, World world, Entity entity)
    {
        if (!world.TryGet<T>(entity, out var value))
            throw new InvalidOperationException("Entity lost the component between collect and write.");
        _write(writer, value);
    }

    public override void Apply(BinaryReader reader, World world, Entity entity) =>
        world.Set(entity, _read(reader));
}
