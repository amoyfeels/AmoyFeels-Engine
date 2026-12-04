using System.Globalization;
using Brutal.GlfwApi;

namespace AmoyFeels.Input;

/// <summary>What a <see cref="Binding" /> listens to.</summary>
public enum BindingKind
{
    /// <summary>A keyboard key.</summary>
    Key,

    /// <summary>A mouse button (0 = left, 1 = right, 2 = middle).</summary>
    MouseButton,

    /// <summary>A <see cref="GamepadButton" /> on any connected gamepad.</summary>
    GamepadButton,

    /// <summary>
    /// A gamepad axis: 0 = left X, 1 = left Y, 2 = right X, 3 = right Y, 4 = left
    /// trigger, 5 = right trigger. Read from the first connected gamepad.
    /// </summary>
    GamepadAxis,
}

/// <summary>
/// One input binding. <see cref="AxisSign" /> has a dual role:
/// for <see cref="BindingKind.GamepadAxis" /> it is the direction multiplier
/// (0 is treated as +1); for digital kinds it is the binding's contribution to
/// <see cref="ActionMap.GetAxis" /> (0 = neutral there, but IsDown still works).
/// <see cref="Deadzone" /> is the axis activation threshold (0 = any movement).
/// </summary>
public struct Binding
{
    public BindingKind Kind;
    public GlfwKey Key;
    public int Button;
    public int Axis;
    public float AxisSign;
    public float Deadzone;

    /// <summary>Binding for a keyboard key.</summary>
    public static Binding ForKey(GlfwKey key) => new() { Kind = BindingKind.Key, Key = key };

    /// <summary>Binding for a mouse button (0 = left, 1 = right, 2 = middle).</summary>
    public static Binding ForMouseButton(int button) => new() { Kind = BindingKind.MouseButton, Button = button };

    /// <summary>Binding for a gamepad button on any connected pad.</summary>
    public static Binding ForGamepadButton(GamepadButton button) =>
        new() { Kind = BindingKind.GamepadButton, Button = (int)button };

    /// <summary>Binding for a gamepad axis with a direction sign and activation deadzone.</summary>
    public static Binding ForGamepadAxis(int axis, float sign = 1f, float deadzone = 0.15f) =>
        new() { Kind = BindingKind.GamepadAxis, Axis = axis, AxisSign = sign, Deadzone = deadzone };
}

/// <summary>
/// Named actions resolved from an <see cref="InputHub" /> snapshot: one action may carry
/// several bindings (any of them triggers it), with pressed/held/axis queries, runtime
/// rebinding and a hand-rolled, human-readable, AOT-safe bindings file.
///
/// Usage per frame: <c>hub.Poll(); map.Update(hub);</c> then query IsPressed/IsDown/GetAxis.
/// IsPressed is an edge snapshot valid until the next <see cref="Update" />.
/// </summary>
public sealed class ActionMap
{
    private readonly Dictionary<string, List<Binding>> _bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _down = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _prev = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _axes = new(StringComparer.Ordinal);

    /// <summary>Binds an input to an action. Actions may hold several bindings (any triggers).</summary>
    public void Bind(string action, Binding binding)
    {
        ArgumentException.ThrowIfNullOrEmpty(action);
        if (!_bindings.TryGetValue(action, out var list))
            _bindings[action] = list = [];
        list.Add(binding);
    }

    /// <summary>
    /// Replaces every binding of a known action with exactly this one (the rebind-UI
    /// operation). False when the action has never been bound.
    /// </summary>
    public bool Rebind(string action, Binding binding)
    {
        if (!_bindings.TryGetValue(action, out var list))
            return false;

        list.Clear();
        list.Add(binding);
        return true;
    }

    /// <summary>Removes all bindings of an action (the action stays known, reading false/0).</summary>
    public void ClearBindings(string action)
    {
        if (_bindings.TryGetValue(action, out var list))
            list.Clear();
    }

    /// <summary>True if the action has at least one binding.</summary>
    public bool HasAction(string action) =>
        _bindings.TryGetValue(action, out var list) && list.Count > 0;

    /// <summary>Resolves every action from the hub snapshot. Call once per frame after hub.Poll().</summary>
    public void Update(InputHub hub)
    {
        ArgumentNullException.ThrowIfNull(hub);
        foreach (var (action, list) in _bindings)
        {
            _prev[action] = _down.TryGetValue(action, out var was) && was;

            var down = false;
            var axis = 0f;
            GamepadState firstPad = default;
            var havePad = false;
            for (var slot = 0; slot < InputHub.MaxGamepads; slot++)
            {
                var pad = hub.GetGamepad(slot);
                if (!pad.Connected)
                    continue;
                if (!havePad)
                {
                    firstPad = pad;
                    havePad = true;
                }
            }

            foreach (var binding in list)
            {
                switch (binding.Kind)
                {
                    case BindingKind.Key:
                        if (hub.KeyDown(binding.Key))
                        {
                            down = true;
                            axis += binding.AxisSign;
                        }

                        break;
                    case BindingKind.MouseButton:
                        if (hub.MouseDown(binding.Button))
                        {
                            down = true;
                            axis += binding.AxisSign;
                        }

                        break;
                    case BindingKind.GamepadButton:
                        for (var slot = 0; slot < InputHub.MaxGamepads; slot++)
                        {
                            var pad = hub.GetGamepad(slot);
                            if (pad.Connected && pad.IsDown((GamepadButton)binding.Button))
                            {
                                down = true;
                                axis += binding.AxisSign;
                                break;
                            }
                        }

                        break;
                    case BindingKind.GamepadAxis:
                        if (!havePad)
                            break;
                        var sign = binding.AxisSign == 0f ? 1f : binding.AxisSign;
                        var value = AxisValue(firstPad, binding.Axis) * sign;
                        if (value > 0f && value >= binding.Deadzone)
                        {
                            down = true;
                            axis += value;
                        }

                        break;
                }
            }

            _down[action] = down;
            _axes[action] = Math.Clamp(axis, -1f, 1f);
        }
    }

    /// <summary>True only on the frame the action transitioned to held (edge, valid until next Update).</summary>
    public bool IsPressed(string action) =>
        _down.TryGetValue(action, out var down) && down &&
        (!_prev.TryGetValue(action, out var prev) || !prev);

    /// <summary>True while the action is held.</summary>
    public bool IsDown(string action) => _down.TryGetValue(action, out var down) && down;

    /// <summary>
    /// Axis value in -1..1: axis bindings contribute their deadzoned value × sign,
    /// digital bindings contribute their <see cref="Binding.AxisSign" /> while held.
    /// </summary>
    public float GetAxis(string action) => _axes.TryGetValue(action, out var axis) ? axis : 0f;

    /// <summary>
    /// Saves every action's bindings to a human-readable text file (invariant culture):
    /// one line per binding, <c>action kind value [sign=f] [dz=f]</c>. No reflection —
    /// safe under NativeAOT.
    /// </summary>
    public void SaveBindings(string path)
    {
        using var writer = new StreamWriter(path);
        writer.WriteLine("# amoyfeels-bindings v1");
        foreach (var (action, list) in _bindings)
        {
            foreach (var binding in list)
            {
                writer.Write(action);
                writer.Write(' ');
                writer.Write(KindToken(binding.Kind));
                writer.Write(' ');
                writer.Write(ValueToken(binding));
                if (binding.AxisSign != 0f)
                {
                    writer.Write(" sign=");
                    writer.Write(binding.AxisSign.ToString(CultureInfo.InvariantCulture));
                }

                if (binding.Deadzone != 0f)
                {
                    writer.Write(" dz=");
                    writer.Write(binding.Deadzone.ToString(CultureInfo.InvariantCulture));
                }

                writer.WriteLine();
            }
        }
    }

    /// <summary>
    /// Loads bindings from a file written by <see cref="SaveBindings" />, REPLACING the
    /// map's current contents. Unknown lines/keys are skipped with no throw; malformed
    /// numbers fall back to defaults. The file format is culture-invariant text.
    /// </summary>
    public void LoadBindings(string path)
    {
        _bindings.Clear();
        _down.Clear();
        _prev.Clear();
        _axes.Clear();

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 3)
                continue;

            var action = parts[0];
            if (!TryParseKind(parts[1], out var kind))
                continue;

            var binding = new Binding { Kind = kind };
            switch (kind)
            {
                case BindingKind.Key:
                    if (!KeyNames.TryParse(parts[2], out var key))
                        continue;
                    binding.Key = key;
                    break;
                case BindingKind.MouseButton:
                case BindingKind.GamepadButton:
                    if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var button))
                        continue;
                    binding.Button = button;
                    break;
                case BindingKind.GamepadAxis:
                    if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var axis))
                        continue;
                    binding.Axis = axis;
                    break;
            }

            for (var i = 3; i < parts.Length; i++)
            {
                var option = parts[i];
                if (option.StartsWith("sign=", StringComparison.Ordinal))
                {
                    if (float.TryParse(option.AsSpan(5), NumberStyles.Float, CultureInfo.InvariantCulture, out var sign))
                        binding.AxisSign = sign;
                }
                else if (option.StartsWith("dz=", StringComparison.Ordinal))
                {
                    if (float.TryParse(option.AsSpan(3), NumberStyles.Float, CultureInfo.InvariantCulture, out var dz))
                        binding.Deadzone = dz;
                }
            }

            Bind(action, binding);
        }
    }

    private static float AxisValue(in GamepadState pad, int axis) => axis switch
    {
        0 => pad.LeftStick.X,
        1 => pad.LeftStick.Y,
        2 => pad.RightStick.X,
        3 => pad.RightStick.Y,
        4 => pad.LeftTrigger,
        5 => pad.RightTrigger,
        _ => 0f,
    };

    private static string KindToken(BindingKind kind) => kind switch
    {
        BindingKind.Key => "key",
        BindingKind.MouseButton => "mousebutton",
        BindingKind.GamepadButton => "gamepadbutton",
        BindingKind.GamepadAxis => "gamepadaxis",
        _ => "key",
    };

    private static bool TryParseKind(string token, out BindingKind kind)
    {
        switch (token)
        {
            case "key":
                kind = BindingKind.Key;
                return true;
            case "mousebutton":
                kind = BindingKind.MouseButton;
                return true;
            case "gamepadbutton":
                kind = BindingKind.GamepadButton;
                return true;
            case "gamepadaxis":
                kind = BindingKind.GamepadAxis;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    private static string ValueToken(in Binding binding) => binding.Kind switch
    {
        BindingKind.Key => KeyNames.ToName(binding.Key),
        BindingKind.MouseButton => binding.Button.ToString(CultureInfo.InvariantCulture),
        BindingKind.GamepadButton => binding.Button.ToString(CultureInfo.InvariantCulture),
        BindingKind.GamepadAxis => binding.Axis.ToString(CultureInfo.InvariantCulture),
        _ => "0",
    };
}

/// <summary>
/// GlfwKey ↔ name mapping for the bindings file, hand-rolled (zero reflection —
/// Enum.Parse/GetName are avoided on purpose for NativeAOT). Unknown keys round-trip
/// as <c>code:N</c>. Names use GLFW's published keycode values.
/// </summary>
internal static class KeyNames
{
    public static string ToName(GlfwKey key)
    {
        var k = (int)key;
        if (k is >= 65 and <= 90)
            return ((char)('A' + k - 65)).ToString();
        if (k is >= 48 and <= 57)
            return ((char)('0' + k - 48)).ToString();
        if (k is >= 290 and <= 301)
            return "F" + (k - 289).ToString(CultureInfo.InvariantCulture);
        if (k is >= 320 and <= 329)
            return "KP" + (k - 320).ToString(CultureInfo.InvariantCulture);

        return k switch
        {
            32 => "Space", 256 => "Escape", 257 => "Enter", 258 => "Tab", 259 => "Backspace",
            260 => "Insert", 261 => "Delete", 262 => "Right", 263 => "Left", 264 => "Down", 265 => "Up",
            266 => "PageUp", 267 => "PageDown", 268 => "Home", 269 => "End",
            280 => "CapsLock", 281 => "ScrollLock", 282 => "NumLock", 283 => "PrintScreen", 284 => "Pause",
            340 => "LeftShift", 341 => "LeftControl", 342 => "LeftAlt", 343 => "LeftSuper",
            344 => "RightShift", 345 => "RightControl", 346 => "RightAlt", 347 => "RightSuper", 348 => "Menu",
            96 => "GraveAccent", 45 => "Minus", 61 => "Equal", 91 => "LeftBracket", 93 => "RightBracket",
            92 => "Backslash", 59 => "Semicolon", 39 => "Apostrophe", 44 => "Comma", 46 => "Period", 47 => "Slash",
            _ => "code:" + k.ToString(CultureInfo.InvariantCulture),
        };
    }

    public static bool TryParse(string name, out GlfwKey key)
    {
        key = default;
        if (name.StartsWith("code:", StringComparison.Ordinal) &&
            int.TryParse(name.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
        {
            key = (GlfwKey)code;
            return true;
        }

        if (name.Length == 1)
        {
            var c = char.ToUpperInvariant(name[0]);
            if (c is >= 'A' and <= 'Z')
            {
                key = (GlfwKey)(65 + c - 'A');
                return true;
            }

            if (c is >= '0' and <= '9')
            {
                key = (GlfwKey)(48 + c - '0');
                return true;
            }
        }

        if (name.Length >= 2 && name[0] == 'F' &&
            int.TryParse(name.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fn) &&
            fn is >= 1 and <= 12)
        {
            key = (GlfwKey)(289 + fn);
            return true;
        }

        if (name.Length >= 3 && name.StartsWith("KP", StringComparison.Ordinal) &&
            int.TryParse(name.AsSpan(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var kp) &&
            kp is >= 0 and <= 9)
        {
            key = (GlfwKey)(320 + kp);
            return true;
        }

        var code2 = name switch
        {
            "Space" => 32, "Escape" => 256, "Enter" => 257, "Tab" => 258, "Backspace" => 259,
            "Insert" => 260, "Delete" => 261, "Right" => 262, "Left" => 263, "Down" => 264, "Up" => 265,
            "PageUp" => 266, "PageDown" => 267, "Home" => 268, "End" => 269,
            "CapsLock" => 280, "ScrollLock" => 281, "NumLock" => 282, "PrintScreen" => 283, "Pause" => 284,
            "LeftShift" => 340, "LeftControl" => 341, "LeftAlt" => 342, "LeftSuper" => 343,
            "RightShift" => 344, "RightControl" => 345, "RightAlt" => 346, "RightSuper" => 347, "Menu" => 348,
            "GraveAccent" => 96, "Minus" => 45, "Equal" => 61, "LeftBracket" => 91, "RightBracket" => 93,
            "Backslash" => 92, "Semicolon" => 59, "Apostrophe" => 39, "Comma" => 44, "Period" => 46, "Slash" => 47,
            _ => -1,
        };
        if (code2 < 0)
            return false;

        key = (GlfwKey)code2;
        return true;
    }
}
