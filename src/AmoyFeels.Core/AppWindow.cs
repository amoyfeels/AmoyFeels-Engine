using Brutal.GlfwApi;
using Brutal.Numerics;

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

    /// <param name="title">Window title.</param>
    /// <param name="size">Initial content size in pixels.</param>
    /// <param name="resizable">True to let the user resize the window (the renderer then
    /// rebuilds its swapchain when the framebuffer size changes).</param>
    public AppWindow(string title, int2 size, bool resizable = false)
    {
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

    /// <summary>Content size in pixels.</summary>
    public int2 Size => _window.Size;

    /// <summary>The underlying Brutal.Glfw window, e.g. for Vulkan surface creation.</summary>
    public GlfwWindow Native => _window;

    /// <summary>
    /// Key events, forwarded from GLFW as
    /// (key, scancode, action, mods, windowIndex) where action and mods are the raw
    /// GLFW ints (1 = press, 0 = release, 2 = repeat; mods are modifier bits).
    /// </summary>
    public event Action<GlfwKey, int, int, int, int>? OnKey;

    /// <summary>Polls OS events and refreshes <see cref="InputState" /> state. Call once per frame.</summary>
    public void PollEvents()
    {
        Glfw.PollEvents();
        InputState.Refresh(_window);
    }

    private void HandleKey(GlfwWindow window, GlfwKey key, int scancode, GlfwKeyAction action, GlfwModifier mods)
        => OnKey?.Invoke(key, scancode, (int)action, (int)mods, _index);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _window.Dispose();
        if (Interlocked.Decrement(ref s_liveWindows) == 0)
            Glfw.Terminate();
    }
}
