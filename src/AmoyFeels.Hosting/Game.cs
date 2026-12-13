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
/// <c>Draw</c> keeps running. In hosted editor mode (<see cref="AttachEditorHost"/>),
/// the editor drives <see cref="UpdateHosted"/> before <c>BeginFrame</c> and
/// <see cref="DrawHosted"/> inside <c>BeginFrame</c>/<c>EndFrame</c> into an offscreen
/// <see cref="RenderTarget2D"/> so both Edit-mode first-frame preview and live Play run
/// zero-copy inside the editor viewport.
/// </remarks>
public abstract class Game : IDisposable
{
    private static readonly Key[] s_allKeys = Enum.GetValues<Key>();
    private static readonly MouseButton[] s_allMouseButtons = Enum.GetValues<MouseButton>();

    private readonly string _title;
    private readonly int _width;
    private readonly int _height;
    private readonly bool _resizable;
    private readonly FixedStepAccumulator _fixed = new(1f / 60f, 8);
    private AppWindow? _window;
    private Renderer? _renderer;
    private GameConfig _config = new();
    private SettingsScreen? _settings;
    private SdfFont? _font;
    private GameLinkHost? _linkHost;
    private bool _hostedMode;
    private Action? _hostedCloseHandler;
    private bool _editAudioMuted;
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

    /// <summary>The game's declared window/project title.</summary>
    public string Title => _title;

    /// <summary>Default design width passed to the <see cref="Game"/> constructor.</summary>
    public int DefaultWidth => _width;

    /// <summary>Default design height passed to the <see cref="Game"/> constructor.</summary>
    public int DefaultHeight => _height;

    /// <summary>Monotonic update frame count.</summary>
    public int CurrentFrame => _frame;

    /// <summary>True when the gameplay clock is paused (live-editable by hosts/inspectors).</summary>
    public bool IsGameplayPaused
    {
        get => Gameplay.Paused;
        set => Gameplay.Paused = value;
    }

    /// <summary>Gameplay clock time scale (live-editable by hosts/inspectors).</summary>
    public float GameplayTimeScale
    {
        get => Gameplay.TimeScale;
        set => Gameplay.TimeScale = value;
    }

    /// <summary>The active audio mixer if the game has touched <see cref="Audio"/>; otherwise null.</summary>
    public Audio? ActiveAudio => _audio;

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

            VulkanBootstrap.EnsureLoaded();

            game._window = new AppWindow(
                game._title,
                new int2(game._config.Width, game._config.Height),
                game._resizable,
                appName: game._title);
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

    // ------------------------------------------------------------------ hosted editor lifecycle

    /// <summary>
    /// Attaches an external editor host (such as AmoyFeels Editor) to drive this game
    /// using the host's shared <paramref name="window"/> and <paramref name="renderer"/>
    /// without creating a second OS window. Call before <see cref="InitializeHosted"/>.
    /// </summary>
    public void AttachEditorHost(AppWindow window, Renderer renderer, Action? onRequestClose = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(renderer);
        _hostedMode = true;
        _window = window;
        _renderer = renderer;
        _hostedCloseHandler = onRequestClose;
        _config = new GameConfig
        {
            WindowMode = WindowMode.Windowed,
            Width = _width,
            Height = _height,
            Vsync = true,
        };
        Input.AttachWindow(window);
    }

    /// <summary>
    /// Runs <see cref="Initialize"/> once under an editor host (must be called OUTSIDE
    /// <c>Renderer.BeginFrame</c>/<c>EndFrame</c>). <paramref name="viewportSize"/> sets
    /// what <see cref="Window"/> reports as <c>Size</c> during initialization.
    /// </summary>
    public void InitializeHosted(int2 viewportSize, string[]? args = null)
    {
        if (!_hostedMode || _window is null)
            throw new InvalidOperationException("Call AttachEditorHost before InitializeHosted.");
        Args = args ?? [];
        _window.SetHostedViewport(viewportSize, _hostedCloseHandler);
        try
        {
            EnsureInitialized();
            // Keep audio silent until the user presses Play so Edit-mode first-frame preview stays quiet.
            if (_audio is not null && !_audio.Master.Mute)
            {
                _audio.Master.Mute = true;
                _editAudioMuted = true;
            }
        }
        finally
        {
            _window.SetHostedViewport(null);
        }
    }

    /// <summary>
    /// Advances one hosted frame BEFORE <c>Renderer.BeginFrame</c>.
    /// When <paramref name="simulate"/> is <c>false</c> (Edit-mode preview), gameplay updates
    /// stay frozen while <see cref="DrawHosted"/> still renders the live first frame of the scene.
    /// When <paramref name="simulate"/> is <c>true</c> (Play mode), runs <c>FixedUpdate</c>
    /// and <c>Update</c> with remapped viewport input.
    /// </summary>
    public void UpdateHosted(
        float realDelta,
        int2 viewportSize,
        bool simulate,
        bool acceptInput,
        float2? remappedMousePosition = null)
    {
        if (!_hostedMode || _window is null)
            return;

        _window.SetHostedViewport(viewportSize, _hostedCloseHandler);
        try
        {
            if (simulate)
            {
                if (_editAudioMuted && _audio is not null)
                {
                    _audio.Master.Mute = false;
                    _editAudioMuted = false;
                }

                // Route input only when the Game View panel has focus.
                if (acceptInput)
                {
                    Input.Hub.ClearInjected();
                    if (remappedMousePosition is { } pos)
                        Input.Hub.InjectMousePosition(pos);
                }
                else
                {
                    SuppressHostedInput(remappedMousePosition);
                }

                Input.Poll();
                Housekeeping?.Invoke();
                _audio?.Update(realDelta);
                Time.Tick(realDelta);
                _fixed.Advance(Gameplay, FixedUpdate);
                Update(new TimeInfo
                {
                    Delta = Gameplay.Delta,
                    Total = Gameplay.Total,
                    Frame = ++_frame,
                });
            }
            else
            {
                if (_audio is not null && !_audio.Master.Mute)
                {
                    _audio.Master.Mute = true;
                    _editAudioMuted = true;
                }
                SuppressHostedInput(remappedMousePosition);
                Input.Poll();
            }
        }
        finally
        {
            _window.SetHostedViewport(null);
        }
    }

    /// <summary>
    /// Advances exactly <paramref name="steps"/> fixed 60 Hz gameplay steps while paused in Play mode.
    /// Call outside <c>Renderer.BeginFrame</c>/<c>EndFrame</c>.
    /// </summary>
    public void StepHosted(int steps, int2 viewportSize)
    {
        if (!_hostedMode || _window is null || steps <= 0)
            return;

        _window.SetHostedViewport(viewportSize, _hostedCloseHandler);
        try
        {
            StepFromLink(steps);
        }
        finally
        {
            _window.SetHostedViewport(null);
        }
    }

    /// <summary>
    /// Renders one hosted frame directly into <paramref name="viewportTarget"/> (zero-copy)
    /// INSIDE an open <c>Renderer.BeginFrame</c>/<c>EndFrame</c> pair.
    /// </summary>
    public void DrawHosted(RenderTarget2D viewportTarget, float4? clearColor = null)
    {
        if (!_hostedMode || _window is null || _renderer is null)
            return;
        ArgumentNullException.ThrowIfNull(viewportTarget);

        var size = new int2(viewportTarget.Width, viewportTarget.Height);
        _window.SetHostedViewport(size, _hostedCloseHandler);
        try
        {
            _renderer.BeginDefaultTarget(viewportTarget, clear: true, clearColor: clearColor);
            try
            {
                Draw();
                if (_settings is { Visible: true } screen)
                {
                    var cam = new OrthoCamera2D
                    {
                        Position = new float2(size.X * 0.5f, size.Y * 0.5f),
                        ViewSize = new float2(size.X, size.Y),
                        Zoom = 1f,
                    };
                    _renderer.Begin2D(cam);
                    screen.Frame(cam, Input.Hub, size);
                    _renderer.End2D();
                }
                DrawOverlay();
            }
            finally
            {
                _renderer.EndDefaultTarget();
            }
        }
        finally
        {
            _window.SetHostedViewport(null);
        }
    }

    /// <summary>
    /// Tears down a hosted game cleanly without disposing the editor's shared window or renderer.
    /// </summary>
    public void DetachEditorHost()
    {
        if (!_hostedMode)
            return;
        try { Dispose(); } catch { /* isolate user teardown faults from the editor */ }
        try { Input.Hub.Dispose(); } catch { }
        try { _audio?.Dispose(); } catch { }
        _audio = null;
        _settings = null;
        _font = null;
        _window?.SetHostedViewport(null);
        _window = null;
        _renderer = null;
        _hostedCloseHandler = null;
        _hostedMode = false;
        _initialized = false;
    }

    private void SuppressHostedInput(float2? mousePos)
    {
        foreach (var k in s_allKeys)
            Input.Hub.InjectKey(k, false);
        foreach (var b in s_allMouseButtons)
            Input.Hub.InjectMouse(b, false);
        if (mousePos is { } pos)
            Input.Hub.InjectMousePosition(pos);
    }

    // ------------------------------------------------------------------ headless test seam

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
    /// components for GameLink / AI agents.
    /// </summary>
    protected virtual void ConfigureGameLink(VerbRegistry verbs, InspectRegistry inspect)
    {
    }

    /// <summary>
    /// Optional dev-time hook: append custom scene objects or ECS entities to the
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
        if (_renderer is not { } renderer)
            return new SettingsScreen(new UiContext(NullDraw.Instance), _title, _config, audio: Audio);

        _font ??= new SdfFont(renderer, SystemFont.FindSystemFont() ?? string.Empty, 16,
            SystemFont.FindEmojiFont());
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
        _audio?.Update(realDelta);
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
            renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
            Draw();
            if (_settings is { Visible: true } screen && _window is { } win)
            {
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
