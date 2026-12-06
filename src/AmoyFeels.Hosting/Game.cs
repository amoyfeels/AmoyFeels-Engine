using System.Diagnostics;
using AmoyFeels.Numerics;
using AmoyFeels.Render;
using AmoyFeels.Time;

namespace AmoyFeels;

/// <summary>
/// The base class of every game. A game is a class: derive, override the
/// lifecycle methods, and run it with <see cref="Run{TGame}"/> — the engine owns
/// the loop and <c>Main</c> is generated for you.
/// <code>
/// public class MyGame : Game("My Game")
/// {
///     protected override void Update(TimeInfo time) { /* every frame */ }
///     protected override void Draw() { /* all rendering */ }
/// }
/// </code>
/// </summary>
/// <remarks>
/// The execution order is fixed and identical in every game:
/// <c>FixedUpdate</c> (0..n fixed steps) → <c>Update</c> (once) → <c>Draw</c> (once).
/// Pausing the "gameplay" clock zeroes <c>FixedUpdate</c>/<c>Update</c> while
/// <c>Draw</c> keeps running. Custom cadences are plain C# — an accumulator
/// inside <c>Update</c>; there is deliberately nothing to register.
/// </remarks>
public abstract class Game : IDisposable
{
    private readonly string _title;
    private readonly int _width;
    private readonly int _height;
    private readonly bool _resizable;
    private readonly FixedStepAccumulator _fixed = new(1f / 60f, 8);
    private AppWindow? _window;
    private Renderer? _renderer;
    private GameConfig _config = new();
    private bool _initialized;
    private int _frame;

    /// <param name="title">Window title (also the settings file's identity).</param>
    /// <param name="width">Default window width — ship defaults; the settings file
    /// (<c>game_config.ini</c>) overrides them from the first run on.</param>
    /// <param name="height">Default window height.</param>
    /// <param name="resizable">Whether the window is user-resizable.</param>
    protected Game(string title, int width = 1280, int height = 720, bool resizable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        _title = title;
        _width = width;
        _height = height;
        _resizable = resizable;
        Time = new TimeSystem();
        Gameplay = Time.Create("gameplay");
    }

    /// <summary>The command-line arguments given to <c>Run</c> — mode flags like
    /// <c>--smoke</c> are read here (typically in <c>Initialize</c>).</summary>
    protected string[] Args { get; private set; } = [];

    /// <summary>
    /// Boots a game and owns its loop until the window closes: settings load and
    /// apply first, then each frame runs the fixed pipeline (poll → input edges →
    /// clocks → fixed steps → <c>Update</c> → <c>Draw</c> → present). Returns the
    /// process exit code.
    /// </summary>
    public static int Run<TGame>(string[] args) where TGame : Game, new()
    {
        ArgumentNullException.ThrowIfNull(args);
        var game = new TGame();
        game.Args = args;
        try
        {
            game._config = GameConfigStore.Load(game._title, new GameConfig
            {
                WindowMode = WindowMode.Windowed,
                Width = game._width,
                Height = game._height,
                Vsync = true,
            });

            game._window = new AppWindow(
                game._title,
                new int2(game._config.Width, game._config.Height),
                game._resizable,
                appName: game._title);   // the game's identity in crash reports
            if (game._config.WindowMode == WindowMode.BorderlessFullscreen)
                game._window.SetFullscreen(true);
            game._renderer = new Renderer(game._window);
            if (!game._config.Vsync)
                game._renderer.SetVsync(false);

            game.EnsureInitialized();

            var clock = Stopwatch.StartNew();
            while (!game._window.ShouldClose)
            {
                var realDelta = (float)clock.Elapsed.TotalSeconds;
                clock.Restart();
                game.Frame(realDelta);
            }

            return 0;
        }
        finally
        {
            game.Dispose();
            game._renderer?.Dispose();
            game._window?.Dispose();
        }
    }

    /// <summary>
    /// The deterministic test seam: runs <paramref name="frameCount"/> frames with
    /// a synthetic real delta and no window — the same pipeline, headlessly.
    /// </summary>
    public void RunFrames(int frameCount, float syntheticDeltaSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);
        EnsureInitialized();
        for (var i = 0; i < frameCount; i++)
            Frame(syntheticDeltaSeconds);
    }

    /// <summary>The window. Throws in headless test runs (no window exists there).</summary>
    protected AppWindow Window =>
        _window ?? throw new InvalidOperationException("No window in a headless test run.");

    /// <summary>The renderer. Throws in headless test runs (no renderer exists there).</summary>
    protected Renderer Renderer =>
        _renderer ?? throw new InvalidOperationException("No renderer in a headless test run.");

    /// <summary>The time manager: the "real" clock plus the "gameplay" clock this
    /// game's <c>FixedUpdate</c>/<c>Update</c> consume.</summary>
    protected TimeSystem Time { get; }

    /// <summary>The "gameplay" clock — pause it to freeze the game while the UI lives.</summary>
    protected GameClock Gameplay { get; }

    /// <summary>Input: held state and one-press-one-action edges.</summary>
    protected GameInput Input { get; } = new();

    /// <summary>The active platform config (window mode, size, vsync).</summary>
    protected GameConfig Config => _config;

    /// <summary>Called once, after the window, renderer and settings are ready.</summary>
    protected virtual void Initialize()
    {
    }

    /// <summary>Called every frame with the gameplay clock's scaled time.</summary>
    protected virtual void Update(TimeInfo time)
    {
    }

    /// <summary>Called 0..n times per frame with the fixed step length (60 Hz by
    /// default, spiral-of-death capped).</summary>
    protected virtual void FixedUpdate(float step)
    {
    }

    /// <summary>Called once per frame inside the render frame — all drawing lives here.</summary>
    protected virtual void Draw()
    {
    }

    /// <summary>Game teardown, called on the way out.</summary>
    public virtual void Dispose()
    {
    }

    /// <summary>Engine-package seam: runs once per frame after the input poll and
    /// before the clocks (hot reload, queued verbs). Not game vocabulary.</summary>
    internal Action? Housekeeping { get; set; }

    private void EnsureInitialized()
    {
        if (_initialized)
            return;
        _initialized = true;
        Initialize();
    }

    private void Frame(float realDelta)
    {
        _window?.PollEvents();
        Input.Poll();
        Housekeeping?.Invoke();
        Time.Tick(realDelta);
        _fixed.Advance(Gameplay, FixedUpdate);
        Update(new TimeInfo
        {
            Delta = Gameplay.Delta,
            Total = Gameplay.Total,
            Frame = ++_frame,
        });

        if (_renderer is { } renderer)
        {
            renderer.BeginFrame(float4x4.Identity, float4x4.Identity); // 2D default
            Draw();
            renderer.EndFrame();
        }
        else
        {
            Draw();
        }
    }
}
