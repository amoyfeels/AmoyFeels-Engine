namespace AmoyFeels.GameLink;

/// <summary>
/// Entity introspection for the panel's Hierarchy/Inspector: components described by
/// explicitly registered describers (AOT-safe — ZERO reflection, by design).
///
/// Registration (startup, on the game thread):
/// <code>
/// inspect.Register("Transform",
///     describe: id => scene.DescribeTransform(id),          // empty = entity lacks it
///     setter:   (id, field, value) => scene.SetTransform(id, field, value));
/// </code>
/// A describer returns the entity's fields (empty when the entity has no such
/// component — <see cref="DescribeEntity"/> then omits the component entirely).
/// A setter is optional; fields of types without one report <c>Writable = false</c>.
///
/// <see cref="SetField"/> validates the value against the field's declared
/// <see cref="FieldKind"/> (invariant culture) before invoking the setter, so a
/// setter only ever sees well-formed values.
/// </summary>
public sealed class InspectRegistry
{
    private sealed class Entry
    {
        public string TypeName = string.Empty;
        public Func<int, IEnumerable<FieldDesc>> Describe = static _ => Array.Empty<FieldDesc>();
        public Action<int, string, string>? Set;
    }

    private readonly object _gate = new();
    private readonly List<Entry> _entries = new();

    /// <summary>Registers a component describer. Throws on a duplicate type name.</summary>
    public void Register(
        string typeName,
        Func<int, IEnumerable<FieldDesc>> describe,
        Action<int, string, string>? setter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentNullException.ThrowIfNull(describe);
        lock (_gate)
        {
            foreach (var e in _entries)
            {
                if (string.Equals(e.TypeName, typeName, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"inspect type '{typeName}' is already registered");
            }
            _entries.Add(new Entry { TypeName = typeName, Describe = describe, Set = setter });
        }
    }

    /// <summary>Registered type names, in registration order.</summary>
    public IReadOnlyList<string> Types
    {
        get
        {
            lock (_gate)
            {
                var names = new string[_entries.Count];
                for (var i = 0; i < names.Length; i++)
                    names[i] = _entries[i].TypeName;
                return names;
            }
        }
    }

    /// <summary>
    /// Every registered component the entity actually has (a describer returning no
    /// fields means "not present"). Deterministic order: registration order.
    /// </summary>
    public List<ComponentDesc> DescribeEntity(int entity)
    {
        Entry[] snapshot;
        lock (_gate)
            snapshot = _entries.ToArray();

        var result = new List<ComponentDesc>(snapshot.Length);
        foreach (var entry in snapshot)
        {
            var fields = new List<FieldDesc>();
            foreach (var f in entry.Describe(entity))
                fields.Add(f);
            if (fields.Count == 0)
                continue;
            foreach (var f in fields)
            {
                // A describer cannot know writability; stamp it from the setter slot.
                if (entry.Set is null)
                    f.Writable = false;
            }
            result.Add(new ComponentDesc { TypeName = entry.TypeName, Fields = fields });
        }
        return result;
    }

    /// <summary>
    /// Validates <paramref name="value"/> against the field's <see cref="FieldKind"/>
    /// (invariant culture) and routes it to the registered setter. Returns false with
    /// an explanatory error for unknown types/fields, non-writable fields, malformed
    /// values or missing setters.
    /// </summary>
    public bool SetField(int entity, string typeName, string field, string value, out string error)
    {
        Entry? entry = null;
        lock (_gate)
        {
            foreach (var e in _entries)
            {
                if (string.Equals(e.TypeName, typeName, StringComparison.OrdinalIgnoreCase))
                {
                    entry = e;
                    break;
                }
            }
        }

        if (entry is null)
        {
            error = $"unknown component '{typeName}'";
            return false;
        }
        if (entry.Set is null)
        {
            error = $"component '{typeName}' is read-only";
            return false;
        }

        FieldDesc? desc = null;
        foreach (var f in entry.Describe(entity))
        {
            if (string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase))
            {
                desc = f;
                break;
            }
        }
        if (desc is null)
        {
            error = $"unknown field '{typeName}.{field}'";
            return false;
        }
        if (!desc.Writable)
        {
            error = $"field '{typeName}.{field}' is read-only";
            return false;
        }

        // Validate + canonicalize by kind (invariant) before the setter ever sees it.
        string canonical;
        switch (desc.Kind)
        {
            case FieldKind.Float:
                if (!FieldText.TryFloat(value, out var f))
                {
                    error = $"'{value}' is not a float";
                    return false;
                }
                canonical = FieldText.Float(f);
                break;
            case FieldKind.Int:
                if (!FieldText.TryInt(value, out var i))
                {
                    error = $"'{value}' is not an integer";
                    return false;
                }
                canonical = FieldText.Int(i);
                break;
            case FieldKind.Bool:
                if (bool.TryParse(value, out var b))
                    canonical = FieldText.Bool(b);
                else
                {
                    error = $"'{value}' is not a bool (use true/false)";
                    return false;
                }
                break;
            case FieldKind.Vec2:
                if (!FieldText.TryVec2(value, out var x, out var y))
                {
                    error = $"'{value}' is not a vec2 (use x,y)";
                    return false;
                }
                canonical = FieldText.Vec2(x, y);
                break;
            case FieldKind.Enum:
            case FieldKind.String:
            default:
                canonical = value ?? string.Empty;
                break;
        }

        entry.Set(entity, desc.Name, canonical);
        error = string.Empty;
        return true;
    }

    /// <summary>JSON name for a kind ("float", "int", "bool", "string", "vec2", "enum").</summary>
    public static string KindName(FieldKind kind) => kind switch
    {
        FieldKind.Float => "float",
        FieldKind.Int => "int",
        FieldKind.Bool => "bool",
        FieldKind.Vec2 => "vec2",
        FieldKind.Enum => "enum",
        _ => "string",
    };
}
