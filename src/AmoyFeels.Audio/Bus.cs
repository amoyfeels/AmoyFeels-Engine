// AmoyFeels.Audio — a mixing bus: one node of the customer-defined mixer tree.
//
// The tree is the game's own: Master is the base every sound flows through; buses
// below it are whatever the game creates (music, sfx, steps, voices … any depth).
// AOT-safe: plain objects, zero reflection. See ARCHITECTURE.md.

namespace AmoyFeels;

/// <summary>
/// One mixing bus. Effective gain = this bus's <see cref="Gain"/> × every ancestor's
/// gain × <see cref="Audio.Master"/>'s — the chain product, cached and recomputed only
/// when something changes. <see cref="Mute"/> zeroes this bus and everything under it;
/// <see cref="Solo"/> zeroes everything outside the solo'd chains. Create buses with
/// <see cref="Audio.CreateBus"/> (never <c>new</c> — the tree owns its nodes).
/// </summary>
public sealed class Bus
{
    readonly List<Bus> _children = [];
    float _gain = 1f;
    bool _mute;
    bool _solo;
    float _duckFactor = 1f;

    internal Bus(Audio owner, string name, Bus? parent)
    {
        Owner = owner;
        Name = name;
        Parent = parent;
    }

    /// <summary>The mixer this bus belongs to.</summary>
    internal Audio Owner { get; }

    /// <summary>The bus name (unique within its mixer — what settings and docs speak).</summary>
    public string Name { get; }

    /// <summary>The parent bus; null only for <see cref="Audio.Master"/>.</summary>
    public Bus? Parent { get; }

    /// <summary>Child buses (read-only view of the tree).</summary>
    public IReadOnlyList<Bus> Children => _children;

    /// <summary>This bus's own volume, 0..1 (clamped). Live: playing voices follow.</summary>
    public float Gain
    {
        get => _gain;
        set
        {
            var clamped = Math.Clamp(value, 0f, 1f);
            if (clamped == _gain)
                return;
            _gain = clamped;
            Owner.NotifyTreeChanged(this);
        }
    }

    /// <summary>Mute: this bus and everything under it goes silent. Live.</summary>
    public bool Mute
    {
        get => _mute;
        set
        {
            if (value == _mute)
                return;
            _mute = value;
            Owner.NotifyTreeChanged(this);
        }
    }

    /// <summary>
    /// Solo: while any bus is solo'd, only the solo'd chains sound. Live.
    /// Mute wins over solo (an explicitly muted bus stays silent).
    /// </summary>
    public bool Solo
    {
        get => _solo;
        set
        {
            if (value == _solo)
                return;
            _solo = value;
            Owner.NotifyTreeChanged(this);
        }
    }

    /// <summary>
    /// The gain actually applied to sounds played on this bus: the chain product to
    /// master, × the bus's own gain, honouring mute/solo and any active duck rules.
    /// Cached — recomputed when the tree changes, not per play.
    /// </summary>
    public float EffectiveGain
    {
        get
        {
            if (Owner.IsSilenced(this))
                return 0f;
            return _cached;
        }
    }

    // The cached chain product (own gain × ancestors × master × duck), recomputed
    // by Audio.Recompute.
    internal float _cached = 1f;

    internal float DuckFactor
    {
        get => _duckFactor;
        set => _duckFactor = Math.Clamp(value, 0f, 1f);
    }

    /// <summary>This bus's own gain product WITHOUT mute/solo/duck (the plain chain).
    /// The settings screen shows this; EffectiveGain is what plays.</summary>
    internal float ChainGain()
    {
        var g = _gain;
        for (var p = Parent; p is not null; p = p.Parent)
            g *= p._gain;
        return g;
    }

    internal void AddChild(Bus child) => _children.Add(child);

    internal void Walk(Action<Bus> visit)
    {
        visit(this);
        foreach (var child in _children)
            child.Walk(visit);
    }

    /// <summary>True when <paramref name="ancestor"/> is this bus or above it.</summary>
    public bool IsUnder(Bus ancestor)
    {
        for (Bus? b = this; b is not null; b = b.Parent)
            if (ReferenceEquals(b, ancestor))
                return true;
        return false;
    }

    public override string ToString() => $"Bus({Name}, gain={EffectiveGain:0.###})";
}
