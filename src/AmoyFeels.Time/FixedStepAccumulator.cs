namespace AmoyFeels.Time;

/// <summary>
/// Runs fixed-rate simulation steps (physics, deterministic logic) from a
/// <see cref="GameClock"/>'s scaled delta, and exposes <see cref="Alpha"/> so rendering can
/// interpolate between the last two physics states.
/// Because it consumes the clock's already-scaled <see cref="GameClock.Delta"/>,
/// <see cref="GameClock.TimeScale"/> slows physics automatically, and a paused clock
/// simply produces zero steps.
/// </summary>
public sealed class FixedStepAccumulator
{
    private float _accumulator;

    /// <summary>
    /// Creates an accumulator.
    /// </summary>
    /// <param name="stepSeconds">Fixed step length in seconds, e.g. 1/60.</param>
    /// <param name="maxStepsPerTick">Catch-up cap per <see cref="Advance"/> call; see its remarks.</param>
    /// <exception cref="ArgumentOutOfRangeException">stepSeconds is not positive, or maxStepsPerTick is below 1.</exception>
    public FixedStepAccumulator(float stepSeconds = 1f / 60f, int maxStepsPerTick = 8)
    {
        if (float.IsNaN(stepSeconds) || stepSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepSeconds), stepSeconds, "Step length must be > 0.");
        if (maxStepsPerTick < 1)
            throw new ArgumentOutOfRangeException(nameof(maxStepsPerTick), maxStepsPerTick, "At least one step per tick is required.");

        StepSeconds = stepSeconds;
        MaxStepsPerTick = maxStepsPerTick;
    }

    /// <summary>The fixed step length in seconds.</summary>
    public float StepSeconds { get; }

    /// <summary>Upper bound on steps run per <see cref="Advance"/> call.</summary>
    public int MaxStepsPerTick { get; }

    /// <summary>
    /// Fraction of a step left in the accumulator, 0..1 — the blend factor for render
    /// interpolation between the previous and current physics state.
    /// </summary>
    public float Alpha => _accumulator / StepSeconds;

    /// <summary>
    /// Adds the clock's scaled delta and runs <paramref name="step"/> with the fixed
    /// <see cref="StepSeconds"/> as many times as fit, at most <see cref="MaxStepsPerTick"/>.
    /// Returns the number of steps run (the callback receives <see cref="StepSeconds"/> each time).
    /// </summary>
    /// <remarks>
    /// Spiral-of-death guard: when the cap is hit with steps still pending, the pending
    /// WHOLE steps are dropped (the accumulator is reduced modulo <see cref="StepSeconds"/>;
    /// the fractional part is kept so <see cref="Alpha"/> stays continuous). The trade-off
    /// is deliberate: under heavy load the simulation slows down instead of freezing the
    /// app in an ever-growing catch-up spiral.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="clock"/> or <paramref name="step"/> is null.</exception>
    public int Advance(GameClock clock, Action<float> step)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(step);

        _accumulator += clock.Delta;
        var steps = 0;
        while (_accumulator >= StepSeconds && steps < MaxStepsPerTick)
        {
            _accumulator -= StepSeconds;
            steps++;
            step(StepSeconds);
        }

        if (steps == MaxStepsPerTick && _accumulator >= StepSeconds)
            _accumulator %= StepSeconds;

        return steps;
    }
}
