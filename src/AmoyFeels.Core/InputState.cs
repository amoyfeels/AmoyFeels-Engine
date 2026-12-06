using AmoyFeels.Numerics;
using Brutal.GlfwApi;

namespace AmoyFeels;

/// <summary>
/// Keyboard and mouse state, backed by the most recently created <see cref="AppWindow" />.
/// State is refreshed by <see cref="AppWindow.PollEvents" />; key queries go to GLFW's
/// own per-window state, so call PollEvents once per frame before reading.
/// </summary>
public static class InputState
{
    private static GlfwWindow? s_window;
    private static float2 s_mouse;

    internal static void Attach(GlfwWindow window) => s_window = window;

    internal static void Refresh(GlfwWindow window)
    {
        if (!ReferenceEquals(s_window, window))
            return;

        var pos = window.CursorPos;
        s_mouse = new float2((float)pos.X, (float)pos.Y);
        // (constructed field-by-field: boundary types carry no Glfw types)
    }

    /// <summary>True while the key is held down (press or auto-repeat).</summary>
    public static bool IsKeyDown(Key key)
        => s_window is { } window && window.GetKey(KeyMap.ToGlfw(key)) is GlfwKeyAction.Press or GlfwKeyAction.Repeat;

    /// <summary>Cursor position in window content coordinates, top-left origin.</summary>
    public static float2 MousePosition => s_mouse;
}
