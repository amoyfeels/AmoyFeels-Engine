using Brutal.GlfwApi;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// GLFW window with no graphics API attached (GLFW_NO_API) — rendering backends create
/// their own surface from <see cref="Native" />. Owns the GLFW lifetime: the first
/// window initializes GLFW and the last one disposed terminates it.
/// </summary>
public sealed class AppWindow : IDisposable
{
    private static int s_liveWindows;
    private static int s_nextIndex;

    private readonly int _index;
    private readonly GlfwWindow _window;
    private bool _disposed;
    private int2? _hostedSize;
    private Action? _hostedClose;

    /// <param name="title">Window title.</param>
    /// <param name="size">Initial content size in pixels.</param>
    /// <param name="resizable">True to let the user resize the window (the renderer then
    /// rebuilds its swapchain when the framebuffer size changes).</param>
    /// <param name="appName">App name for the auto-attached crash reports (defaults to the
    /// process name). See <see cref="CrashReporter.AutoAttach"/>.</param>
    /// <param name="appVersion">App version written into crash reports and the heartbeat
    /// marker.</param>
    public AppWindow(string title, int2 size, bool resizable = false, string? appName = null, string? appVersion = null)
    {
        // Auto-attached diagnostics (opt out: AMOYFEELS_CRASHLOG=0): crash reports,
        // breadcrumbs and unclean-shutdown detection with zero game-side wiring. A
        // manually installed CrashReporter created before this ctor always wins.
        CrashReporter.AutoAttach(appName, version: appVersion);

        if (Interlocked.Increment(ref s_liveWindows) == 1 && !Glfw.Init())
        {
            var errorCode = Glfw.GetError(out var errorMessage);
            Interlocked.Decrement(ref s_liveWindows);
            throw new InvalidOperationException($"Failed to initialize GLFW: {errorCode}, {errorMessage}");
        }

        _index = s_nextIndex++;

        // No graphics API: the renderer (OpenGL/Vulkan) owns the client API decision.
        Glfw.WindowHint(GlfwWindowHint.ClientApi, Glfw.Constants.GLFW_NO_API);
        Glfw.WindowHint(GlfwWindowHint.Resizable, resizable ? Glfw.Constants.GLFW_TRUE : Glfw.Constants.GLFW_FALSE);

        _window = Glfw.CreateWindow(
            new GlfwWindow.CreateInfo
            {
                Title = title,
                Size = size,
                Monitor = GlfwMonitor.Null, // Windowed mode.
                Share = null, // No shared context.
            }
        );

        _window.OnKey += HandleKey;
        InputState.Attach(_window);
    }

    /// <summary>True when the user asked to close the window.</summary>
    public bool ShouldClose => _window.ShouldClose;

    /// <summary>Requests the window to close (or notifies the active editor host when embedded).</summary>
    public void RequestClose()
    {
        if (_hostedClose is { } close)
            close();
        else
            _window.ShouldClose = true;
    }

    /// <summary>Shows or hides the window (no-op while an editor host owns the window).</summary>
    public void SetVisible(bool visible)
    {
        if (_hostedSize is null)
            _window.Visible = visible;
    }

    /// <summary>Framebuffer size in pixels (differs from <see cref="Size"/> on HiDPI).</summary>
    public int2 FramebufferSize => _hostedSize ?? _window.FramebufferSize;

    /// <summary>Content size in pixels (or the active embedded viewport size while hosted).</summary>
    public int2 Size => _hostedSize ?? _window.Size;

    /// <summary>
    /// Temporarily overrides <see cref="Size"/>, <see cref="FramebufferSize"/>, and
    /// <see cref="RequestClose"/> while an external editor hosts a game inside an offscreen
    /// viewport. Pass <c>null</c> to restore normal OS window reporting.
    /// </summary>
    public void SetHostedViewport(int2? size, Action? onCloseRequest = null)
    {
        _hostedSize = size;
        _hostedClose = onCloseRequest;
    }

    /// <summary>The underlying Brutal.Glfw window — ENGINE PLUMBING (internal): game code
    /// never sees the GLFW type (boundary law, docs/guides/NO-BRUTAL.md). Engine
    /// assemblies unwrap it via InternalsVisibleTo.</summary>
    internal GlfwWindow Native => _window;

    /// <summary>
    /// Key events, forwarded from GLFW as
    /// (key, scancode, action, mods, windowIndex) where action and mods are the raw
    /// GLFW ints (1 = press, 0 = release, 2 = repeat; mods are modifier bits).
    /// </summary>
    public event Action<Key, int, int, int, int>? OnKey;

    /// <summary>Polls OS events and refreshes <see cref="InputState" /> state. Call once per frame.</summary>
    public void PollEvents()
    {
        Glfw.PollEvents();
        InputState.Refresh(_window);
    }

    /// <summary>Standard mouse-cursor shapes for interactive feedback (GLFW standard
    /// cursors) — e.g. the hand over clickable game regions.</summary>
    public enum CursorShape
    {
        /// <summary>The system default arrow (also restores the default cursor).</summary>
        Default,
        /// <summary>Text insertion beam.</summary>
        Text,
        /// <summary>Crosshair for precise targeting.</summary>
        Crosshair,
        /// <summary>Pointing hand over clickable regions.</summary>
        Hand,
        /// <summary>Move/pan cursor.</summary>
        Move,
        /// <summary>Horizontal resize.</summary>
        ResizeHorizontal,
        /// <summary>Vertical resize.</summary>
        ResizeVertical,
        /// <summary>Diagonal resize (north-west / south-east).</summary>
        ResizeDiagonal,
        /// <summary>Action-not-allowed feedback.</summary>
        NotAllowed,
    }

    private readonly Dictionary<CursorShape, GlfwCursor> _cursors = new();
    private CursorShape _cursorShape = CursorShape.Default;
    private int2 _windowedPos;
    private int2 _windowedSize;
    private bool _isFullscreen;

    /// <summary>True while the window is borderless-fullscreen on its monitor.</summary>
    public bool IsFullscreen => _isFullscreen;

    /// <summary>
    /// Borderless-fullscreen toggle on the primary monitor (or back to windowed at the
    /// saved position/size). GLFW rule: main thread only. Windowed state is captured
    /// before entering fullscreen and restored on the way out.
    /// </summary>
    public unsafe void SetFullscreen(bool enable, int2? size = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (enable == _isFullscreen)
            return;

        if (enable)
        {
            _windowedPos = _window.Position;
            _windowedSize = Size;
            var monitor = Glfw.PInvoke.GetPrimaryMonitor();
            var mode = Glfw.PInvoke.GetVideoMode(monitor);
            var refreshRate = mode == null ? 60 : mode->RefreshRate;
            _window.SetFullscreen(monitor, size ?? _windowedSize, refreshRate);
        }
        else
        {
            _window.SetWindowed(_windowedPos, _windowedSize);
        }

        _isFullscreen = enable;
    }

    /// <summary>Sets the window content size in pixels (windowed mode; a no-op while
    /// borderless-fullscreen). GLFW rule: main thread only. The saved windowed size
    /// follows, so leaving fullscreen restores to this size.</summary>
    public void SetSize(int2 size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _window.Size = size;
        _windowedSize = size;
    }

    /// <summary>Sets the mouse cursor shape (cached; the default shape restores the
    /// system cursor). Call when hover state over interactive regions changes.</summary>
    public void SetCursor(CursorShape shape)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (shape == _cursorShape)
            return;

        if (shape == CursorShape.Default)
        {
            Glfw.PInvoke.SetCursor(_window, default);
        }
        else
        {
            if (!_cursors.TryGetValue(shape, out var cursor))
            {
                cursor = Glfw.CreateCursor(ToStandard(shape));
                _cursors[shape] = cursor;
            }

            Glfw.PInvoke.SetCursor(_window, cursor);
        }

        _cursorShape = shape;
    }

    private static GlfwStandardCursor ToStandard(CursorShape shape) => shape switch
    {
        CursorShape.Text => GlfwStandardCursor.IBeam,
        CursorShape.Crosshair => GlfwStandardCursor.Crosshair,
        CursorShape.Hand => GlfwStandardCursor.PointingHand,
        CursorShape.Move => GlfwStandardCursor.ResizeAll,
        CursorShape.ResizeHorizontal => GlfwStandardCursor.ResizeEw,
        CursorShape.ResizeVertical => GlfwStandardCursor.ResizeNs,
        CursorShape.ResizeDiagonal => GlfwStandardCursor.ResizeNwse,
        CursorShape.NotAllowed => GlfwStandardCursor.NotAllowed,
        _ => GlfwStandardCursor.Arrow,
    };

    private void HandleKey(GlfwWindow window, GlfwKey key, int scancode, GlfwKeyAction action, GlfwModifier mods)
        => OnKey?.Invoke(KeyMap.FromGlfw(key), scancode, (int)action, (int)mods, _index);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var cursor in _cursors.Values)
            Glfw.PInvoke.DestroyCursor(cursor);
        _cursors.Clear();
        _window.Dispose();
        if (Interlocked.Decrement(ref s_liveWindows) == 0)
            Glfw.Terminate();
    }
}
