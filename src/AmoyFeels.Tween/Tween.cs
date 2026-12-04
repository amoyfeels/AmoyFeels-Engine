namespace AmoyFeels.Tween;

/// <summary>
/// A single tween: drives <c>setter</c> from <c>from</c> to <c>to</c> over
/// <c>durationSeconds</c> of caller-supplied delta time (clock-agnostic — feed it
/// <c>GameClock.Delta</c> or any other dt). <see cref="Update"/> is allocation-free.
/// </summary>
public sealed class Tween
{
    readonly Action<float> _setter;
    readonly float _from;
    readonly float _to;
    readonly float _duration;
    readonly EaseKind _ease;

    float _elapsed;
    bool _alive = true;
    bool _completed;

    /// <summary>Fired exactly once, only when the tween finishes naturally or via <see cref="Complete"/>.</summary>
    public event Action? OnComplete;

    /// <summary>True while the tween still wants <see cref="Update"/> calls.</summary>
    public bool IsAlive => _alive;

    /// <summary>True iff the tween reached its target (never set by <see cref="Cancel"/>).</summary>
    public bool Completed => _completed;

    /// <summary>Seconds of delta accumulated so far, clamped to the duration at completion.</summary>
    public float Elapsed => _elapsed;

    /// <summary><see cref="Elapsed"/> / duration in [0, 1]; 1 for a zero-duration tween.</summary>
    public float NormalizedTime => _duration <= 0f ? 1f : Math.Clamp(_elapsed / _duration, 0f, 1f);

    /// <summary>
    /// Creates a tween. <paramref name="durationSeconds"/> must be ≥ 0 (0 completes on the
    /// first <see cref="Update"/> or on <see cref="Complete"/>). Negative deltas are treated
    /// as 0. On completion the setter receives the exact <c>to</c> value — no overshoot.
    /// </summary>
    public Tween(Action<float> setter, float from, float to, float durationSeconds, EaseKind ease = EaseKind.Linear)
    {
        ArgumentNullException.ThrowIfNull(setter);
        if (durationSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), durationSeconds, "Duration must be >= 0.");

        _setter = setter;
        _from = from;
        _to = to;
        _duration = durationSeconds;
        _ease = ease;
    }

    /// <summary>
    /// Advances by <paramref name="delta"/> seconds. Returns true while still alive;
    /// returns false the frame the tween completes (having fired <see cref="OnComplete"/>
    /// exactly once) and on every call after that.
    /// </summary>
    public bool Update(float delta)
    {
        if (!_alive)
            return false;

        _elapsed += delta > 0f ? delta : 0f;
        if (_elapsed >= _duration)
        {
            Finish();
            return false;
        }

        _setter(_from + (_to - _from) * Ease.Evaluate(_ease, _elapsed / _duration));
        return true;
    }

    /// <summary>Jumps to the target immediately: sets <c>to</c>, fires <see cref="OnComplete"/> once.</summary>
    public void Complete()
    {
        if (!_alive)
            return;
        Finish();
    }

    /// <summary>
    /// Stops the tween without completing: no <see cref="OnComplete"/>, setter keeps its
    /// last value. Further <see cref="Update"/> calls return false.
    /// </summary>
    public void Cancel() => _alive = false;

    void Finish()
    {
        _elapsed = _duration;
        _setter(_to);
        _alive = false;
        if (!_completed)
        {
            _completed = true;
            OnComplete?.Invoke();
        }
    }
}
