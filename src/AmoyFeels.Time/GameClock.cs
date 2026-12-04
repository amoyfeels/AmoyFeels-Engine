namespace AmoyFeels.Time;

/// <summary>
/// An independent clock: real time in, scaled game time out. Each clock clamps, scales
/// and pauses on its own, so several of them run side by side — "spawn another time"
/// (see <see cref="TimeSystem.Create"/>).
/// </summary>
/// <remarks>
/// Semantics of <see cref="Tick"/>: the incoming real delta is clamped to
/// <see cref="MaxDelta"/> FIRST (spiral-of-death guard), then scaled by
/// <see cref="TimeScale"/>. While <see cref="Paused"/>, <see cref="Delta"/> is 0 and
/// <see cref="Total"/> is frozen, but <see cref="UnscaledDelta"/>, <see cref="TotalUnscaled"/>
/// and <see cref="Frame"/> keep advancing — a paused game still knows how much real
/// time has passed.
/// </remarks>
public sealed class GameClock
{
    private readonly bool _pausable;
    private bool _paused;
    private float _timeScale;
    private float _maxDelta;

    /// <summary>Creates a pausable clock. For the master "real" clock use <see cref="TimeSystem"/>.</summary>
    /// <param name="name">Unique name, e.g. "gameplay", "ui", "physics".</param>
    /// <param name="timeScale">Multiplier on the clamped real delta: 1 = real time, 0.2 = slow-mo, 0 = hit-stop.</param>
    /// <param name="maxDelta">Clamp applied to the incoming real delta BEFORE scaling (spiral-of-death guard).</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">timeScale is negative, or maxDelta is not positive.</exception>
    public GameClock(string name, float timeScale = 1f, float maxDelta = 0.25f)
        : this(name, timeScale, maxDelta, pausable: true)
    {
    }

    internal GameClock(string name, float timeScale, float maxDelta, bool pausable)
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("Clock name must be non-empty.", nameof(name));
        ValidateScale(timeScale);
        ValidateMaxDelta(maxDelta);
        Name = name;
        _timeScale = timeScale;
        _maxDelta = maxDelta;
        _pausable = pausable;
    }

    /// <summary>The clock's unique name.</summary>
    public string Name { get; }

    /// <summary>
    /// Scaled-time multiplier applied after the <see cref="MaxDelta"/> clamp.
    /// 1 = real time, 0.2 = slow motion, 0 = hit-stop. Negative values throw.
    /// </summary>
    public float TimeScale
    {
        get => _timeScale;
        set
        {
            ValidateScale(value);
            _timeScale = value;
        }
    }

    /// <summary>
    /// While true, <see cref="Delta"/> is 0 and <see cref="Total"/> is frozen;
    /// <see cref="TotalUnscaled"/> and <see cref="Frame"/> still advance.
    /// Setting it on a non-pausable clock (the master "real" clock) throws
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (value && !_pausable)
                throw new InvalidOperationException($"Clock '{Name}' cannot be paused.");
            _paused = value;
        }
    }

    /// <summary>
    /// Clamp applied to the incoming real delta BEFORE scaling, in real seconds.
    /// Spikes (breakpoint hits, window drags, GC pauses) collapse to this instead of
    /// making the simulation spiral. Must stay positive.
    /// </summary>
    public float MaxDelta
    {
        get => _maxDelta;
        set
        {
            ValidateMaxDelta(value);
            _maxDelta = value;
        }
    }

    /// <summary>Scaled delta of the last <see cref="Tick"/> (0 while paused).</summary>
    public float Delta { get; private set; }

    /// <summary>Clamped, unscaled delta of the last <see cref="Tick"/> (advances even while paused).</summary>
    public float UnscaledDelta { get; private set; }

    /// <summary>Scaled accumulated time. Frozen while paused.</summary>
    public float Total { get; private set; }

    /// <summary>Real accumulated time — always advances, paused or not.</summary>
    public float TotalUnscaled { get; private set; }

    /// <summary>Number of <see cref="Tick"/> calls — advances every tick, even while paused.</summary>
    public long Frame { get; private set; }

    /// <summary>
    /// Advances the clock by one real-time delta: clamp to <see cref="MaxDelta"/>, then
    /// scale by <see cref="TimeScale"/>. See the remarks on <see cref="GameClock"/> for the
    /// paused behaviour.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="realDelta"/> is negative.</exception>
    public void Tick(float realDelta)
    {
        if (realDelta < 0)
            throw new ArgumentOutOfRangeException(nameof(realDelta), realDelta, "Real delta must be >= 0.");

        var clamped = MathF.Min(realDelta, _maxDelta);
        Frame++;
        UnscaledDelta = clamped;
        TotalUnscaled += clamped;

        if (_paused)
        {
            Delta = 0f;
            return;
        }

        Delta = clamped * _timeScale;
        Total += Delta;
    }

    /// <summary>Zeroes <see cref="Delta"/>, <see cref="UnscaledDelta"/>, both totals and <see cref="Frame"/>.</summary>
    public void Reset()
    {
        Delta = 0f;
        UnscaledDelta = 0f;
        Total = 0f;
        TotalUnscaled = 0f;
        Frame = 0;
    }

    private static void ValidateScale(float value)
    {
        if (float.IsNaN(value) || value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "TimeScale must be >= 0 (0 = hit-stop).");
    }

    private static void ValidateMaxDelta(float value)
    {
        if (float.IsNaN(value) || value <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "MaxDelta must be > 0.");
    }
}
