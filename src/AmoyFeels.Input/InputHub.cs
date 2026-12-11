using Brutal.GlfwApi;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Device-complete input hub: gamepads (first-class), keyboard and mouse.
///
/// Two modes, mixed freely per device slot:
/// <list type="bullet">
///   <item><b>Live</b> — constructed with a window, <see cref="Poll" /> samples GLFW once
///   per frame (call after the window's event poll). Requires GLFW to be initialized
///   (an <c>AmoyFeels.AppWindow</c> does that).</item>
///   <item><b>Injected</b> — the <c>Inject*</c> methods push synthetic device state and
///   work with no window and no GLFW at all (the headless test seam). An injected gamepad
///   slot overrides live capture for that slot; injected keys/mouse override the window.
///   Injected sticks go through the same deadzone policy as live capture.</item>
/// </list>
///
/// Deadzone policy: sticks get a radial inner deadzone of 0.15 with rescaling
/// (below the radius → (0,0); above → stretched back to the full -1..1 range).
/// Triggers pass through unchanged.
/// </summary>
public sealed class InputHub : IDisposable
{
    /// <summary>Radial inner deadzone applied to sticks at capture/injection time.</summary>
    public const float StickDeadzone = 0.15f;

    /// <summary>Number of gamepad slots (GLFW joystick range).</summary>
    public const int MaxGamepads = 16;

    private static readonly GamepadButton[] GlfwButtonMap =
    [
        GamepadButton.A, GamepadButton.B, GamepadButton.X, GamepadButton.Y,
        GamepadButton.LeftBumper, GamepadButton.RightBumper,
        GamepadButton.Back, GamepadButton.Start, GamepadButton.Guide,
        GamepadButton.LeftStick, GamepadButton.RightStick,
        GamepadButton.DpadUp, GamepadButton.DpadRight, GamepadButton.DpadDown, GamepadButton.DpadLeft,
    ];

    private readonly AppWindow? _window;
    private readonly GamepadState[] _live = new GamepadState[MaxGamepads];
    private readonly GamepadState[] _injected = new GamepadState[MaxGamepads];
    private readonly bool[] _injectedSlot = new bool[MaxGamepads];
    private readonly bool[] _reportedConnected = new bool[MaxGamepads];
    private readonly Dictionary<Key, bool> _injectedKeys = [];
    private readonly Dictionary<MouseButton, bool> _injectedMouse = [];
    private float2 _injectedMousePosition;
    private bool _hasInjectedMousePosition;
    private bool _disposed;

    /// <summary>
    /// Creates a hub. Pass the <see cref="AppWindow"/> for live keyboard/mouse
    /// polling; omit it for an injection-only hub (headless tests).
    /// </summary>
    public InputHub(AppWindow? window = null) => _window = window;

    /// <summary>Raised with the slot index when a gamepad appears (live or injected).</summary>
    public event Action<int>? OnGamepadConnected;

    /// <summary>Raised with the slot index when a gamepad disappears (live or injected).</summary>
    public event Action<int>? OnGamepadDisconnected;

    /// <summary>Number of connected gamepads across live + injected slots.</summary>
    public int GamepadCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < MaxGamepads; i++)
            {
                if (Effective(i).Connected)
                    count++;
            }

            return count;
        }
    }

    /// <summary>
    /// Samples live GLFW devices into the hub (once per frame, after the window's event
    /// poll). With no window attached this is a no-op — injected state is untouched.
    /// </summary>
    public void Poll()
    {
        if (_disposed || _window is null)
            return;

        for (var slot = 0; slot < MaxGamepads; slot++)
        {
            var live = default(GamepadState);
            if (Glfw.JoystickPresent(slot) && Glfw.JoystickIsGamepad(slot) &&
                Glfw.GetGamepadState(slot, out var gs))
            {
                unsafe
                {
                    for (var b = 0; b < GlfwButtonMap.Length; b++)
                    {
                        if (gs.Buttons[b] != 0)
                            live.SetButton(GlfwButtonMap[b], true);
                    }
                }

                live.Connected = true;
                unsafe
                {
                    live.LeftStick = Normalize(new float2(gs.Axes[0], gs.Axes[1]));
                    live.RightStick = Normalize(new float2(gs.Axes[2], gs.Axes[3]));
                    live.LeftTrigger = Math.Clamp((gs.Axes[4] + 1f) * 0.5f, 0f, 1f);
                    live.RightTrigger = Math.Clamp((gs.Axes[5] + 1f) * 0.5f, 0f, 1f);
                }
            }

            _live[slot] = live;
            UpdateConnectedState(slot);
        }
    }

    /// <summary>
    /// The effective state of a slot: injected state if present, otherwise the live capture.
    /// Out-of-range indexes return a disconnected state.
    /// </summary>
    public GamepadState GetGamepad(int index) =>
        index is >= 0 and < MaxGamepads ? Effective(index) : default;

    /// <summary>
    /// True while the key is held (injected state overrides the window). Without a window
    /// or injection the key reads as released.
    /// </summary>
    public bool KeyDown(Key key)
    {
        if (_injectedKeys.TryGetValue(key, out var down))
            return down;

        return _window is { } window && window.Native.GetKey(KeyMap.ToGlfw(key)) != GlfwKeyAction.Release;
    }

    /// <summary>
    /// Cursor position in window content coordinates, top-left origin
    /// (injected position overrides the window).
    /// </summary>
    public float2 MousePosition
    {
        get
        {
            if (_hasInjectedMousePosition)
                return _injectedMousePosition;

            if (_window is { } window)
            {
                var pos = window.Native.CursorPos;
                return new float2((float)pos.X, (float)pos.Y);
            }

            return default;
        }
    }

    /// <summary>True while the mouse button is held.</summary>
    public bool MouseDown(MouseButton button)
    {
        if (_injectedMouse.TryGetValue(button, out var down))
            return down;

        return _window is { } window &&
               window.Native.GetMouseButton(ToGlfw(button)) != GlfwButtonAction.Release;
    }

    private static GlfwMouseButton ToGlfw(MouseButton button) => button switch
    {
        MouseButton.Left => GlfwMouseButton.Left,
        MouseButton.Right => GlfwMouseButton.Right,
        _ => GlfwMouseButton.Middle,
    };

    /// <summary>
    /// Injects raw gamepad state into a slot (the headless seam). Sticks are treated as
    /// raw device values and go through the same <see cref="StickDeadzone" /> policy as
    /// live capture. <see cref="GamepadState.Connected" /> is forced true. Raises
    /// <see cref="OnGamepadConnected" /> on the disconnected→connected transition.
    /// </summary>
    public void InjectGamepad(int index, GamepadState state)
    {
        if (index is < 0 or >= MaxGamepads)
            throw new ArgumentOutOfRangeException(nameof(index));

        state.Connected = true;
        state.LeftStick = Normalize(state.LeftStick);
        state.RightStick = Normalize(state.RightStick);
        state.LeftTrigger = Math.Clamp(state.LeftTrigger, 0f, 1f);
        state.RightTrigger = Math.Clamp(state.RightTrigger, 0f, 1f);
        _injected[index] = state;
        _injectedSlot[index] = true;
        UpdateConnectedState(index);
    }

    /// <summary>
    /// Disconnects an injected slot. Raises <see cref="OnGamepadDisconnected" /> on the
    /// connected→disconnected transition. Live capture is unaffected.
    /// </summary>
    public void InjectDisconnect(int index)
    {
        if (index is < 0 or >= MaxGamepads)
            throw new ArgumentOutOfRangeException(nameof(index));

        _injected[index] = default;
        _injectedSlot[index] = true; // explicit "disconnected" still overrides live
        UpdateConnectedState(index);
    }

    /// <summary>Injects a keyboard key state (true = held).</summary>
    public void InjectKey(Key key, bool down) => _injectedKeys[key] = down;

    /// <summary>Injects a mouse button state.</summary>
    public void InjectMouse(MouseButton button, bool down) => _injectedMouse[button] = down;

    /// <summary>Injects the cursor position (window content coordinates, top-left origin).</summary>
    public void InjectMousePosition(float2 position)
    {
        _injectedMousePosition = position;
        _hasInjectedMousePosition = true;
    }

    /// <summary>
    /// Clears every injected override (gamepads, keys, mouse). Transition events fire for
    /// slots that were connected. Live capture is unaffected.
    /// </summary>
    public void ClearInjected()
    {
        for (var slot = 0; slot < MaxGamepads; slot++)
        {
            if (!_injectedSlot[slot])
                continue;

            _injected[slot] = default;
            _injectedSlot[slot] = false;
            UpdateConnectedState(slot);
        }

        _injectedKeys.Clear();
        _injectedMouse.Clear();
        _hasInjectedMousePosition = false;
        _injectedMousePosition = default;
    }

    /// <summary>
    /// Releases the hub. The hub does not own the window; disposing only detaches events
    /// and blocks further polling.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        OnGamepadConnected = null;
        OnGamepadDisconnected = null;
    }

    private GamepadState Effective(int slot) => _injectedSlot[slot] ? _injected[slot] : _live[slot];

    private void UpdateConnectedState(int slot)
    {
        var connected = Effective(slot).Connected;
        if (connected == _reportedConnected[slot])
            return;

        _reportedConnected[slot] = connected;
        if (connected)
            OnGamepadConnected?.Invoke(slot);
        else
            OnGamepadDisconnected?.Invoke(slot);
    }

    /// <summary>Radial inner deadzone with rescaling; below the radius the result is (0,0).</summary>
    private static float2 Normalize(float2 stick)
    {
        var length = MathF.Sqrt(stick.X * stick.X + stick.Y * stick.Y);
        if (length < StickDeadzone)
            return default;
        if (length <= 1f)
        {
            var rescale = (length - StickDeadzone) / (1f - StickDeadzone) / length;
            return new float2(stick.X * rescale, stick.Y * rescale);
        }

        return stick / length;
    }
}
