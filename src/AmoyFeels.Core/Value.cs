namespace AmoyFeels;

/// <summary>
/// A change-propagating value: setting <see cref="Current"/> to a NEW value notifies every
/// listener — setting the SAME value notifies nobody. That is the whole contract ("change
/// when value changed"): UI binds to a value and updates itself, with no hand-wired
/// refresh code anywhere. (The accessor is <c>Current</c> because C# forbids a member
/// named after its enclosing type.)
/// </summary>
/// <remarks>
/// <para>
/// Notifications are synchronous on set and fire in subscription order (the engine loop is
/// single-threaded — no locking anywhere in this type). A listener may set other values:
/// cascades are allowed, and a listener cycle that never settles is stopped LOUDLY by a
/// cascade guard (see <see cref="Changed"/>), never spun silently.
/// </para>
/// <para>
/// Equality is <see cref="EqualityComparer{T}.Default"/> unless a comparer is passed:
/// value types and strings compare by content; other reference types compare by reference.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var health = new Value&lt;float&gt;(100f);
/// using var sub = health.Changed(v =&gt; bar.Text = $"{v:0} hp");
/// health.Current = 50f;        // the bar updates itself
/// health.Current = 50f;        // same value — nothing happens, nobody is notified
/// </code>
/// </example>
public sealed class Value<T>
{
    /// <summary>
    /// How deep a listener cascade may go before it is declared a cycle. Each nested
    /// notification (a listener setting another value) counts one level; a well-behaved
    /// two-way bind settles at depth 2 because the equal value stops the chain.
    /// </summary>
    public const int MaxCascadeDepth = 32;

    [ThreadStatic]
    static int s_cascadeDepth;

    readonly IEqualityComparer<T> _comparer;
    readonly List<Listener> _listeners = [];
    T _value;

    /// <summary>Creates a value with an initial state and an optional equality comparer.</summary>
    public Value(T initial = default!, IEqualityComparer<T>? comparer = null)
    {
        _value = initial;
        _comparer = comparer ?? EqualityComparer<T>.Default;
    }

    /// <summary>
    /// The current value. Setting a different value (per the comparer) notifies every
    /// listener; setting an equal value does nothing at all.
    /// </summary>
    public T Current
    {
        get => _value;
        set
        {
            if (_comparer.Equals(_value, value))
                return;

            _value = value;
            Notify(value);
        }
    }

    /// <summary>
    /// Subscribes to changes. The listener fires on every future change (NOT immediately —
    /// bind helpers pull the initial value themselves) and stops firing the moment the
    /// returned handle is disposed. If a cascade of listener sets exceeds
    /// <see cref="MaxCascadeDepth"/>, an <see cref="InvalidOperationException"/> names the
    /// cycle instead of looping forever.
    /// </summary>
    public IDisposable Changed(Action<T> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        var entry = new Listener(listener);
        _listeners.Add(entry);
        return new Subscription(entry, _listeners);
    }

    /// <summary>
    /// Two-way binding: a change on either side writes to the other. The equal-value rule
    /// stops the loop by itself (A → B → A: the last write is equal, so nobody is notified).
    /// The bind connects the two as they are — values converge on the first change.
    /// </summary>
    public IDisposable BindTo(Value<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(other, this))
            throw new ArgumentException("Cannot bind a value to itself.", nameof(other));

        var toOther = Changed(v => other.Current = v);
        var toThis = other.Changed(v => Current = v);
        return new Subscription([toOther, toThis]);
    }

    void Notify(T value)
    {
        // Cascade guard: listeners setting values are allowed (depth grows), an endless
        // cycle is stopped loudly. The counter is per-thread and spans the whole cascade,
        // so it counts the CHAIN depth, not this instance's nesting.
        if (s_cascadeDepth >= MaxCascadeDepth)
            throw new InvalidOperationException(
                $"Value<{typeof(T).Name}> change cascade exceeded {MaxCascadeDepth} levels — " +
                "a listener chain is setting values in an endless cycle.");

        s_cascadeDepth++;
        try
        {
            // Snapshot + alive check: listeners may be added or disposed mid-notify,
            // and a disposed listener must never fire again.
            var snapshot = _listeners.ToArray();
            foreach (var entry in snapshot)
            {
                if (entry.Alive)
                    entry.Action(value);
            }
        }
        finally
        {
            s_cascadeDepth--;
        }
    }

    sealed class Listener(Action<T> action)
    {
        public Action<T> Action { get; } = action;
        public bool Alive { get; set; } = true;
    }

    sealed class Subscription : IDisposable
    {
        readonly Listener? _single;
        readonly List<Listener>? _owner;
        readonly IReadOnlyList<IDisposable>? _many;
        bool _disposed;

        public Subscription(Listener single, List<Listener> owner)
        {
            _single = single;
            _owner = owner;
        }

        public Subscription(IReadOnlyList<IDisposable> many) => _many = many;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (_single is not null && _owner is not null)
            {
                _single.Alive = false;
                _owner.Remove(_single);
            }

            if (_many is not null)
            {
                foreach (var d in _many)
                    d.Dispose();
            }
        }
    }
}
