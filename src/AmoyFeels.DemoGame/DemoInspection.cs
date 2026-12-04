using AmoyFeels.GameLink;

namespace AmoyFeels.DemoGame;

/// <summary>
/// P1 editor panels: a scene that exposes its objects as inspectable entities for
/// the link's <c>GET /world</c> and <c>POST /world/field</c>. The engine's Transform
/// is flat (no parenting), so <see cref="EntityInfo.Parent"/> is always 0.
///
/// The demo is ECS-free (scene objects live in plain collections), so entity ids are
/// the scene's own stable object indices. ECS-based games can implement the same
/// shape over <c>World</c> entity ids instead — the contract is id-based either way.
/// </summary>
interface IWorldProbe
{
    /// <summary>Appends the scene's entities (stable ids, human names).</summary>
    void ListEntities(List<EntityInfo> into);

    /// <summary>
    /// Fields of <paramref name="typeName"/> on <paramref name="id"/> (the registered
    /// describer's body); empty when the entity lacks that component or id is unknown.
    /// </summary>
    IEnumerable<FieldDesc> Describe(int id, string typeName);

    /// <summary>
    /// Applies a pre-validated, invariant-canonicalized value (InspectRegistry
    /// guarantees kind + format). Throws <see cref="ArgumentException"/> to reject.
    /// </summary>
    void SetField(int id, string typeName, string field, string value);
}
