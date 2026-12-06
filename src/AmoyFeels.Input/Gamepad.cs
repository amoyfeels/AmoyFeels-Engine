using AmoyFeels.Numerics;

namespace AmoyFeels.Input;

/// <summary>Gamepad buttons in AmoyFeels numbering (used as bit index in <see cref="GamepadState" />).</summary>
public enum GamepadButton
{
    A,
    B,
    X,
    Y,
    LeftBumper,
    RightBumper,
    Back,
    Start,
    Guide,
    DpadUp,
    DpadDown,
    DpadLeft,
    DpadRight,
    LeftStick,
    RightStick,
}

/// <summary>
/// One frame of gamepad state: two sticks, two triggers and a 15-button bitmask.
/// Construct/modify via the public fields and <see cref="SetButton" /> (the injection
/// seam used for headless tests and synthetic input).
/// </summary>
public struct GamepadState
{
    /// <summary>True when a gamepad occupies this slot.</summary>
    public bool Connected;

    /// <summary>Left stick, X right / Y up after the hub's radial deadzone. Range -1..1.</summary>
    public float2 LeftStick;

    /// <summary>Right stick, X right / Y up after the hub's radial deadzone. Range -1..1.</summary>
    public float2 RightStick;

    /// <summary>Left trigger, 0 (released) .. 1 (pulled).</summary>
    public float LeftTrigger;

    /// <summary>Right trigger, 0 (released) .. 1 (pulled).</summary>
    public float RightTrigger;

    private ushort _buttons;

    /// <summary>True while the button is held.</summary>
    public readonly bool IsDown(GamepadButton button) => (_buttons >> (int)button & 1) != 0;

    /// <summary>
    /// Sets a button in the bitmask. This is the capture/injection seam: GLFW capture and
    /// synthetic test input both go through here, so both paths stay bit-identical.
    /// </summary>
    public void SetButton(GamepadButton button, bool down)
    {
        var bit = (ushort)(1 << (int)button);
        if (down)
            _buttons |= bit;
        else
            _buttons &= (ushort)~bit;
    }
}
