namespace AmoyFeels.GameLink;

/// <summary>Point-in-time view of a game clock, reported by the <c>time</c> verb.</summary>
public struct TimeState
{
    /// <summary>True when gameplay updates are frozen.</summary>
    public bool Paused;

    /// <summary>Clock scale (1 = real time, 0.5 = slow-mo).</summary>
    public float Scale;

    /// <summary>Completed game updates (the game's own update counter).</summary>
    public long Updates;

    /// <summary>Scaled game seconds.</summary>
    public float Total;

    /// <summary>Real seconds elapsed (keeps running while paused).</summary>
    public float TotalUnscaled;
}

/// <summary>
/// Delegates connecting <see cref="TimeVerbs"/> to the game's real clock and loop.
/// The verbs stay pure BCL (GameLink has no engine references), so any game — and
/// the headless smoke — can wire them to whatever drives its updates.
/// </summary>
public sealed class TimeControl
{
    public Func<TimeState> State { get; set; } = static () => default;

    /// <summary>Freeze/unfreeze gameplay updates (UI and link keep running).</summary>
    public Action<bool> SetPaused { get; set; } = static _ => { };

    /// <summary>Set the gameplay clock scale (0.5 = half speed).</summary>
    public Action<float> SetScale { get; set; } = static _ => { };

    /// <summary>Advance exactly n game updates while paused (frame-advance).</summary>
    public Action<int> Step { get; set; } = static _ => { };
}

/// <summary>
/// Time-control verbs for the console, <c>POST /console</c> and agents alike:
/// <c>pause</c>, <c>resume</c>, <c>step [n]</c>, <c>timescale &lt;x&gt;</c>, <c>time</c>.
/// All parsing and formatting is invariant-culture (lesson #10: "0.5", never "0,5").
/// </summary>
public static class TimeVerbs
{
    /// <summary>Registers the five verbs. Duplicate names throw (VerbRegistry policy).</summary>
    public static void Register(VerbRegistry verbs, TimeControl control)
    {
        ArgumentNullException.ThrowIfNull(verbs);
        ArgumentNullException.ThrowIfNull(control);

        verbs.Register("pause", "pause", "Freeze gameplay updates (UI keeps running)", _ =>
        {
            control.SetPaused(true);
            var s = control.State();
            return $"time: paused (updates {FieldText.Int(s.Updates)})";
        });

        verbs.Register("resume", "resume", "Resume gameplay updates", _ =>
        {
            control.SetPaused(false);
            var s = control.State();
            return $"time: running (scale {FieldText.Float(s.Scale)})";
        });

        verbs.Register("step", "step [n]", "Advance exactly n updates while paused", a =>
        {
            long n = 1;
            if (a.Length > 0 && (!FieldText.TryInt(a, out n) || n < 1 || n > 100_000))
                return "step: n must be 1..100000";
            var s = control.State();
            if (!s.Paused)
                return "step: not paused (use 'pause' first)";
            control.Step((int)n);
            s = control.State();
            return $"time: stepped {FieldText.Int(n)} update(s) (updates {FieldText.Int(s.Updates)})";
        });

        verbs.Register("timescale", "timescale <x>", "Set gameplay time scale (0.5 = slow-mo)", a =>
        {
            if (!FieldText.TryFloat(a, out var x) || x < 0 || x > 1000)
                return "timescale: x must be a number 0..1000 (invariant, e.g. 0.5)";
            control.SetScale(x);
            return $"time: scale = {FieldText.Float(x)}";
        });

        verbs.Register("time", "time", "Report clock state (running/paused, scale, frame, elapsed)", _ =>
        {
            var s = control.State();
            return "time: " + (s.Paused ? "paused" : "running")
                + " | updates = " + FieldText.Int(s.Updates)
                + " | scale = " + FieldText.Float(s.Scale)
                + " | total = " + FieldText.Float(s.Total) + "s"
                + " | unscaled = " + FieldText.Float(s.TotalUnscaled) + "s";
        });
    }
}
