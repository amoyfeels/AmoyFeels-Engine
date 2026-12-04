namespace AmoyFeels.Time;

/// <summary>
/// The engine's time manager: the master "real" clock plus any number of independent game
/// clocks ("spawn another time"), all advanced with one <see cref="Tick"/> per frame.
/// Every clock clamps and scales the same real delta on its own, so gameplay can slow,
/// pause or freeze while UI and animation keep running.
/// </summary>
/// <remarks>
/// Recipes (all standard in offline games):
/// <list type="bullet">
/// <item>
/// <b>Pause gameplay, keep the UI alive:</b> <c>time.Get("gameplay").Paused = true;</c>
/// — the "ui" clock keeps ticking so menus animate while the world is frozen.
/// </item>
/// <item>
/// <b>Slow motion:</b> <c>time.Get("gameplay").TimeScale = 0.2f;</c>
/// </item>
/// <item>
/// <b>Hit-stop (freeze frames):</b> drive <c>TimeScale = 0</c> from real time —
/// <c>var until = time.Real.TotalUnscaled + 0.1f;</c> then restore
/// <c>TimeScale = 1</c> once <c>time.Real.TotalUnscaled &gt;= until</c>.
/// The unscaled totals keep advancing precisely so effects like this can be timed.
/// </item>
/// </list>
/// </remarks>
public sealed class TimeSystem
{
    private readonly List<GameClock> _clocks = [];
    private readonly List<GameClock> _created = [];

    /// <summary>
    /// Creates the system with its master "real" clock (name "real", scale 1, MaxDelta 0.25).
    /// The master clock cannot be paused — real time never stops.
    /// </summary>
    public TimeSystem()
    {
        Real = new GameClock("real", 1f, 0.25f, pausable: false);
        _clocks.Add(Real);
    }

    /// <summary>The master "real" clock. Cannot be paused; its scale only affects itself.</summary>
    public GameClock Real { get; }

    /// <summary>
    /// Spawns an independent clock. Names are unique across the system (including "real");
    /// duplicates throw <see cref="ArgumentException"/>.
    /// </summary>
    public GameClock Create(string name, float timeScale = 1f)
    {
        foreach (var clock in _clocks)
        {
            if (clock.Name == name)
                throw new ArgumentException($"A clock named '{name}' already exists.", nameof(name));
        }

        var created = new GameClock(name, timeScale);
        _created.Add(created);
        _clocks.Add(created);
        return created;
    }

    /// <summary>
    /// Looks up a clock by name. Throws <see cref="ArgumentException"/> when unknown.
    /// </summary>
    public GameClock Get(string name)
    {
        foreach (var clock in _clocks)
        {
            if (clock.Name == name)
                return clock;
        }

        throw new ArgumentException($"No clock named '{name}'.", nameof(name));
    }

    /// <summary>All clocks: the master "real" first, then every created clock in creation order.</summary>
    public IReadOnlyList<GameClock> Clocks => _clocks;

    /// <summary>
    /// Advances the master "real" clock first, then every created clock with the SAME real
    /// delta — each clamps and scales it independently (see <see cref="GameClock.Tick"/>).
    /// </summary>
    public void Tick(float realDelta)
    {
        Real.Tick(realDelta);
        foreach (var clock in _created)
            clock.Tick(realDelta);
    }
}
