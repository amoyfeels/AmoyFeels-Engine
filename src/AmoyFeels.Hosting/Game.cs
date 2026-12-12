using System.Diagnostics;
using AmoyFeels.UI;

using AmoyFeels;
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
    private SettingsScreen? _settings;
    private FontAtlas? _font;
    private GameLinkHost? _linkHost;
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

            // The Vulkan runtime must exist before any window/surface: find the
            // shipped KosmicKrisp runtime and preload the loader (dotnet run works
            // out of the box — no env recipe). No-op off macOS / when overridden.
            VulkanBootstrap.EnsureLoaded();

            game._window = new AppWindow(
                game._title,
                new int2(game._config.Width, game._config.Height),
                game._resizable,
                appName: game._title);   // the game's identity in crash reports
            game.Input.AttachWindow(game._window);

            if (game._config.WindowMode == WindowMode.BorderlessFullscreen)
                game._window.SetFullscreen(true);
            game._renderer = new Renderer(game._window);
            if (!game._config.Vsync)
                game._renderer.SetVsync(false);

            game.EnsureInitialized();

            // Start the dev-time GameLink seam after Initialize() so headless --smoke
            // exits inside Initialize() never open a localhost socket.
            game._linkHost = new GameLinkHost(game, game._title);
            game._linkHost.Start();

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
            game._linkHost?.Dispose();
            game.Dispose();
            game.Input.Hub.Dispose();
            game._audio?.Dispose();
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

    Audio? _audio;

    /// <summary>
    /// The mixer — the gain authority for this game's audio: <see cref="Audio.Master"/>
    /// is the base, <see cref="Audio.CreateBus"/> hangs the game's own buses under it,
    /// and every <see cref="Audio.Play"/> lands on one of them. Created on first access;
    /// a machine without an output device runs silently (the tree still behaves exactly
    /// the same — headless-friendly).
    /// </summary>
    protected Audio Audio => _audio ??= new Audio();

    /// <summary>The active platform config (window mode, size, vsync).</summary>
    protected GameConfig Config => _config;

    /// <summary>
    /// The engine's player settings screen — the whole integration is one line:
    /// <code>if (Input.Pressed(Key.P)) Settings.Toggle();</code>
    /// The loop drives it (update + draw as an overlay over the game's Draw output)
    /// whenever <see cref="SettingsScreen.Visible"/>; while it is open the game's
    /// Update keeps running — check <see cref="SettingsScreen.Visible"/> to pause
    /// gameplay. Created on first access (safe at Update time; never mid-frame).
    /// </summary>
    public SettingsScreen Settings => _settings ??= CreateSettingsScreen();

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

    /// <summary>
    /// Called once per frame AFTER the game's <see cref="Draw"/> and the settings
    /// overlay — the frame's last word: debug HUDs, capture triggers, anything that
    /// must sit over everything else.
    /// </summary>
    protected virtual void DrawOverlay()
    {
    }

    /// <summary>
    /// Optional dev-time hook: register custom console verbs or live-editable Inspector
    /// components for AmoyFeels Hub. Only called when GameLink is enabled.
    /// </summary>
    protected virtual void ConfigureGameLink(VerbRegistry verbs, InspectRegistry inspect)
    {
    }

    /// <summary>
    /// Optional dev-time hook: append custom scene objects or ECS entities to the Hub
    /// Hierarchy panel (parent id 1 is the root Game node).
    /// </summary>
    protected virtual void PopulateHierarchy(List<EntityInfo> entities)
    {
    }

    /// <summary>Writes a log entry to the live GameLink log stream (no-op in Release builds).</summary>
    protected void LogToHub(string level, string message) => _linkHost?.Log(level, message);

    /// <summary>Game teardown, called on the way out.</summary>
    public virtual void Dispose()
    {
    }

    /// <summary>Engine-package seam: runs once per frame after the input poll and
    /// before the clocks (hot reload, queued verbs). Not game vocabulary.</summary>
    internal Action? Housekeeping { get; set; }

    // Internal accessors used by GameLinkHost without widening public surface.
    internal AppWindow? WindowOrNull => _window;
    internal Renderer? RendererOrNull => _renderer;
    internal Audio? AudioOrNull => _audio;
    internal GameClock GameplayClock => Gameplay;
    internal GameConfig ConfigCurrent => _config;
    internal void InvokeConfigureGameLink(VerbRegistry verbs, InspectRegistry inspect) => ConfigureGameLink(verbs, inspect);
    internal void InvokePopulateHierarchy(List<EntityInfo> entities) => PopulateHierarchy(entities);

    internal void RequestCloseFromLink() => _window?.RequestClose();

    internal bool SetVsyncFromLink(bool enable)
    {
        _config.Vsync = enable;
        return _renderer?.SetVsync(enable) ?? false;
    }

    internal void SetFullscreenFromLink(bool enable)
    {
        _config.WindowMode = enable ? WindowMode.BorderlessFullscreen : WindowMode.Windowed;
        _window?.SetFullscreen(enable);
    }

    internal void StepFromLink(int steps)
    {
        const float fixedStep = 1f / 60f;
        for (var i = 0; i < steps; i++)
        {
            FixedUpdate(fixedStep);
            Update(new TimeInfo
            {
                Delta = fixedStep,
                Total = Gameplay.Total + fixedStep * (i + 1),
                Frame = ++_frame,
            });
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized)
            return;
        _initialized = true;
        Initialize();
    }

    private SettingsScreen CreateSettingsScreen()
    {
        // Headless runs have no renderer: a no-op draw keeps the API uniform.
        if (_renderer is not { } renderer)
            return new SettingsScreen(new UiContext(NullDraw.Instance), _title, _config, audio: Audio);

        // Textures may not be created inside an open frame — this runs before any.
        _font ??= new FontAtlas(SystemFont.FindSystemFont() ?? string.Empty, 16);
        return new SettingsScreen(new UiContext(renderer, _font), _title, _config, c => _pendingSettingsApply = c, audio: Audio);
    }

    private GameConfig? _pendingSettingsApply;

    private void ApplySettings(GameConfig config)
    {
        if (_window is not { } window)
            return;
        window.SetFullscreen(config.WindowMode == WindowMode.BorderlessFullscreen);
        if (config.WindowMode == WindowMode.Windowed)
            window.SetSize(new int2(config.Width, config.Height));
        _renderer?.SetVsync(config.Vsync);
    }

    /// <summary>No-op UI backend for headless runs (the screen stays toggleable).</summary>
    private sealed class NullDraw : IUiDraw
    {
        public static readonly NullDraw Instance = new();
        public void Quad(float2 position, float2 size, float4 color) { }
        public void Text(string text, float2 topLeft, float maxWidth, float4 color) { }
        public void Textured(Texture2D texture, float2 position, float2 size, float4 color, float2 uvMin, float2 uvMax) { }
        public float2 MeasureText(string text, float maxWidth) => new(0f, 0f);
    }

    private void Frame(float realDelta)
    {
        var frameStart = Stopwatch.GetTimestamp();
        _window?.PollEvents();
        Input.Poll();
        Housekeeping?.Invoke();
        _linkHost?.Pump();
        _audio?.Update(realDelta);   // duck rules follow playback (harmless when silent)
        Time.Tick(realDelta);
        _fixed.Advance(Gameplay, FixedUpdate);
        var advanced = !Gameplay.Paused;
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
            if (_settings is { Visible: true } screen && _window is { } win)
            {
                // The overlay lives in its own 2D block AFTER the game's draw — the
                // game's output sits under it (the settings-screen contract).
                // Use logical window size so UiContext matches Input.Hub.MousePosition on HiDPI/Retina.
                var sz = win.Size;
                var cam = new OrthoCamera2D
                {
                    Position = new float2(sz.X * 0.5f, sz.Y * 0.5f),
                    ViewSize = new float2(sz.X, sz.Y),
                    Zoom = 1f,
                };
                renderer.Begin2D(cam);
                screen.Frame(cam, Input.Hub, sz);
                renderer.End2D();
            }
            DrawOverlay();
            _linkHost?.ArmCapture(renderer);
            renderer.EndFrame();
            _linkHost?.FinishCapture();

            if (_pendingSettingsApply is { } pending)
            {
                _pendingSettingsApply = null;
                ApplySettings(pending);
            }
        }
        else
        {
            Draw();
        }

        var frameMs = (Stopwatch.GetTimestamp() - frameStart) * 1000.0 / Stopwatch.Frequency;
        _linkHost?.RecordFrame(realDelta, frameMs, advanced);
    }
}
