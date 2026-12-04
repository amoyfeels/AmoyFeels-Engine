using Brutal.GlfwApi;

namespace AmoyFeels.Input;

/// <summary>
/// Device-agnostic focus management for player-facing menus (the UI navigation core).
/// A menu registers its item count, then <see cref="Update" /> moves focus from the
/// gamepad dpad/stick, keyboard arrows or an <see cref="ActionMap" />'s <c>ui_*</c>
/// actions — whichever fires first (merged, never doubled). Mouse hover enters through
/// <see cref="SetHoveredIndex" />.
///
/// Convention actions: <c>ui_up</c>, <c>ui_down</c>, <c>ui_left</c>, <c>ui_right</c>,
/// <c>ui_accept</c>, <c>ui_cancel</c> (see <see cref="BindUiDefaults" />). Raw devices
/// work even without any bindings.
///
/// Movement wraps around at list edges. <see cref="Activate" /> / <see cref="Cancel" />
/// are one-shot: they return true exactly once per press (consume semantics) until the
/// next press. <see cref="UiConsumesInput" /> is the routing hint: while the graph has
/// items (menu open) gameplay should skip the inputs the UI owns.
/// </summary>
public sealed class FocusGraph
{
    private int _count;
    private int _focus;
    private int _columns = 1;
    private bool _acceptPressed;
    private bool _cancelPressed;
    private RawState _prevRaw;

    /// <summary>
    /// Grid width for <see cref="MoveVertical" /> (1 = plain list; 2 = two-column grid,
    /// vertical moves step by 2). Wrap-around applies on both axes.
    /// </summary>
    public int Columns
    {
        get => _columns;
        set => _columns = Math.Max(1, value);
    }

    /// <summary>The focused item index (0 when there are no items).</summary>
    public int FocusedIndex => _count == 0 ? 0 : _focus;

    /// <summary>
    /// True while UI navigation is active (the graph has items) — the routing hint for
    /// gameplay input. Call <see cref="SetItems" /> with 0 when the menu closes.
    /// </summary>
    public bool UiConsumesInput => _count > 0;

    /// <summary>Sets the number of focusable items and clamps the focus into range.</summary>
    public void SetItems(int count)
    {
        _count = Math.Max(0, count);
        if (_count == 0)
            _focus = 0;
        else if (_focus >= _count)
            _focus = _count - 1;
    }

    /// <summary>Moves focus to the next item, wrapping at the end. False when empty.</summary>
    public bool MoveNext() => Move(1);

    /// <summary>Moves focus to the previous item, wrapping at the start. False when empty.</summary>
    public bool MovePrev() => Move(-1);

    /// <summary>
    /// Moves focus one grid row: positive = down (<see cref="Columns" /> items forward),
    /// negative = up. Wraps. With <see cref="Columns" /> = 1 this matches
    /// <see cref="MoveNext" /> / <see cref="MovePrev" />.
    /// </summary>
    public bool MoveVertical(int direction) => Move(direction >= 0 ? Columns : -Columns);

    /// <summary>
    /// Consumes the accept edge: true exactly once per <c>ui_accept</c>/A/Enter press.
    /// </summary>
    public bool Activate()
    {
        if (!_acceptPressed)
            return false;
        _acceptPressed = false;
        return true;
    }

    /// <summary>
    /// Consumes the cancel edge: true exactly once per <c>ui_cancel</c>/B/Esc press.
    /// </summary>
    public bool Cancel()
    {
        if (!_cancelPressed)
            return false;
        _cancelPressed = false;
        return true;
    }

    /// <summary>Moves focus to the hovered item (mouse hover selection). Ignores out-of-range.</summary>
    public void SetHoveredIndex(int index)
    {
        if (_count > 0 && index >= 0 && index < _count)
            _focus = index;
    }

    /// <summary>
    /// Drives focus from this frame's input. Call after <c>hub.Poll()</c> and
    /// <c>map.Update(hub)</c>. Sources are OR-merged per direction, so the same physical
    /// press coming through both the map and raw devices moves focus exactly once.
    /// One move per direction per frame (no auto-repeat yet — games can call
    /// <see cref="MoveVertical" /> on their own repeat timer).
    /// </summary>
    public void Update(InputHub hub, ActionMap map)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(map);

        var raw = SampleRaw(hub);

        if (map.IsPressed("ui_up") || (raw.Up && !_prevRaw.Up))
            MoveVertical(-1);
        if (map.IsPressed("ui_down") || (raw.Down && !_prevRaw.Down))
            MoveVertical(1);
        if (map.IsPressed("ui_left") || (raw.Left && !_prevRaw.Left))
            MovePrev();
        if (map.IsPressed("ui_right") || (raw.Right && !_prevRaw.Right))
            MoveNext();

        if (map.IsPressed("ui_accept") || (raw.Accept && !_prevRaw.Accept))
            _acceptPressed = true;
        if (map.IsPressed("ui_cancel") || (raw.Cancel && !_prevRaw.Cancel))
            _cancelPressed = true;

        _prevRaw = raw;
    }

    /// <summary>
    /// Binds the conventional <c>ui_*</c> actions to the default devices:
    /// arrows + dpad + left stick for movement, A/Enter/Space to accept, B/Esc to cancel.
    /// Optional — raw device fallback works without it — but it makes the actions
    /// queryable and rebindable like any other.
    /// </summary>
    public static void BindUiDefaults(ActionMap map)
    {
        ArgumentNullException.ThrowIfNull(map);

        map.Bind("ui_up", Binding.ForKey(GlfwKey.Up));
        map.Bind("ui_up", Binding.ForGamepadButton(GamepadButton.DpadUp));
        map.Bind("ui_up", Binding.ForGamepadAxis(1, sign: -1f, deadzone: 0.5f));
        map.Bind("ui_down", Binding.ForKey(GlfwKey.Down));
        map.Bind("ui_down", Binding.ForGamepadButton(GamepadButton.DpadDown));
        map.Bind("ui_down", Binding.ForGamepadAxis(1, sign: 1f, deadzone: 0.5f));
        map.Bind("ui_left", Binding.ForKey(GlfwKey.Left));
        map.Bind("ui_left", Binding.ForGamepadButton(GamepadButton.DpadLeft));
        map.Bind("ui_left", Binding.ForGamepadAxis(0, sign: -1f, deadzone: 0.5f));
        map.Bind("ui_right", Binding.ForKey(GlfwKey.Right));
        map.Bind("ui_right", Binding.ForGamepadButton(GamepadButton.DpadRight));
        map.Bind("ui_right", Binding.ForGamepadAxis(0, sign: 1f, deadzone: 0.5f));
        map.Bind("ui_accept", Binding.ForGamepadButton(GamepadButton.A));
        map.Bind("ui_accept", Binding.ForKey(GlfwKey.Enter));
        map.Bind("ui_accept", Binding.ForKey(GlfwKey.Space));
        map.Bind("ui_cancel", Binding.ForGamepadButton(GamepadButton.B));
        map.Bind("ui_cancel", Binding.ForKey(GlfwKey.Escape));
    }

    private bool Move(int step)
    {
        if (_count == 0)
            return false;
        _focus = (((_focus + step) % _count) + _count) % _count;
        return true;
    }

    private readonly record struct RawState(bool Up, bool Down, bool Left, bool Right, bool Accept, bool Cancel);

    private static RawState SampleRaw(InputHub hub)
    {
        var up = hub.KeyDown(GlfwKey.Up);
        var down = hub.KeyDown(GlfwKey.Down);
        var left = hub.KeyDown(GlfwKey.Left);
        var right = hub.KeyDown(GlfwKey.Right);
        var accept = hub.KeyDown(GlfwKey.Enter);
        var cancel = hub.KeyDown(GlfwKey.Escape);
        GamepadState firstPad = default;
        var havePad = false;

        for (var slot = 0; slot < InputHub.MaxGamepads; slot++)
        {
            var pad = hub.GetGamepad(slot);
            if (!pad.Connected)
                continue;

            up |= pad.IsDown(GamepadButton.DpadUp);
            down |= pad.IsDown(GamepadButton.DpadDown);
            left |= pad.IsDown(GamepadButton.DpadLeft);
            right |= pad.IsDown(GamepadButton.DpadRight);
            accept |= pad.IsDown(GamepadButton.A);
            cancel |= pad.IsDown(GamepadButton.B);
            if (!havePad)
            {
                firstPad = pad;
                havePad = true;
            }
        }

        if (havePad)
        {
            up |= firstPad.LeftStick.Y <= -0.5f;
            down |= firstPad.LeftStick.Y >= 0.5f;
            left |= firstPad.LeftStick.X <= -0.5f;
            right |= firstPad.LeftStick.X >= 0.5f;
        }

        return new RawState(up, down, left, right, accept, cancel);
    }
}
