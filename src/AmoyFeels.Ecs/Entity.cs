namespace AmoyFeels.Ecs;

/// <summary>
/// Handle to an entity in a <see cref="World" />. Id 0 is invalid. Ids are never
/// recycled, so a stale handle can never alias a newer entity.
/// </summary>
public struct Entity : IEquatable<Entity>
{
    public int Id;

    public Entity(int id) => Id = id;

    public readonly bool Equals(Entity other) => Id == other.Id;

    public override readonly bool Equals(object? obj) => obj is Entity other && Equals(other);

    public override readonly int GetHashCode() => Id;

    public override readonly string ToString() => $"Entity({Id})";

    public static bool operator ==(Entity left, Entity right) => left.Equals(right);

    public static bool operator !=(Entity left, Entity right) => !left.Equals(right);
}
