namespace AmoyFeels.GameLink;

/// <summary>One inspectable field of a component (values are invariant-culture strings).</summary>
public sealed class FieldDesc
{
    public string Name { get; set; } = string.Empty;

    public FieldKind Kind { get; set; }

    /// <summary>Current value, formatted invariant (see <see cref="FieldText"/> rules).</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>True when <see cref="InspectRegistry.SetField"/> can change it.</summary>
    public bool Writable { get; set; }
}

/// <summary>The kinds an inspector value can carry (serialized lowercase in JSON).</summary>
public enum FieldKind
{
    Float,
    Int,
    Bool,
    String,
    Vec2,
    Enum,
}

/// <summary>One component of an entity, as described by its registered describer.</summary>
public sealed class ComponentDesc
{
    public string TypeName { get; set; } = string.Empty;

    public List<FieldDesc> Fields { get; set; } = new();
}
