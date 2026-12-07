namespace AmoyFeels;

/// <summary>
/// Handle to an entity in a <see cref="World" />. Id 0 is invalid. Ids are never
/// recycled, so a stale handle can never alias a newer entity.
/// </summary>
public struct Entity : IEquatable<Entity>
{
    public int Id;

    /// <summary>The world this handle belongs to; 0 for detached/default handles.</summary>
    internal int WorldId;

    public Entity(int id)
    {
        Id = id;
        WorldId = 0;
    }

    internal Entity(int id, int worldId)
    {
        Id = id;
        WorldId = worldId;
    }

    public readonly bool Equals(Entity other) => Id == other.Id && WorldId == other.WorldId;

    public override readonly bool Equals(object? obj) => obj is Entity other && Equals(other);

    public override readonly int GetHashCode() => HashCode.Combine(Id, WorldId);

    public override readonly string ToString() => $"Entity({Id})";

    public static bool operator ==(Entity left, Entity right) => left.Equals(right);

    public static bool operator !=(Entity left, Entity right) => !left.Equals(right);
}
