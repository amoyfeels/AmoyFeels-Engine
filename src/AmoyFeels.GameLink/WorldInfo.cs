namespace AmoyFeels.GameLink;

/// <summary>
/// One entity row of a world snapshot for <c>GET /world</c>. Components are composed
/// by <see cref="LinkServer"/> from the game's <see cref="InspectRegistry"/>.
/// </summary>
public sealed class EntityInfo
{
    /// <summary>Stable entity id (an ECS entity id, or the game's own object id).</summary>
    public int Id { get; set; }

    /// <summary>Human name for the Hierarchy panel ("" = show the id).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Parent entity id, or 0 for roots. The engine's Transform is flat today, so
    /// games without parenting report 0 — the field exists so the UI can build trees
    /// the moment games track hierarchies.
    /// </summary>
    public int Parent { get; set; }
}

/// <summary>
/// A world snapshot: the entity listing plus a monotonic change counter.
/// <see cref="Seq"/> bumps whenever the world may have changed; a client passing
/// the current seq as <c>since</c> gets an empty <see cref="Entities"/> list
/// ("nothing changed"), which keeps pollers cheap.
/// </summary>
public sealed class WorldInfo
{
    public int Seq { get; set; }

    /// <summary>Entity rows (the server may cap the list; see LinkServer docs).</summary>
    public List<EntityInfo> Entities { get; set; } = new();
}
