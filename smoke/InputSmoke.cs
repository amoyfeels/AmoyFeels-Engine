/*
 * InputSmoke
 *
 * Headless smoke test for AmoyFeels.Input: no window, no GLFW, no physical devices.
 * Everything runs through the injection seams (InputHub.Inject*) exactly like a
 * gamepad press would flow: hub snapshot -> ActionMap edges/axes -> FocusGraph nav.
 * Covers: gamepad/keyboard/mouse injection, action edges, axis signs + deadzones
 * (binding-level and hub radial), rebinding, SaveBindings/LoadBindings round-trip,
 * hotplug events, focus-graph wrap-around + grid movement, OR-merged sources,
 * one-shot Activate/Cancel consumption, hover, and the UiConsumesInput routing hint.
 */
#:project ../src/AmoyFeels.Input/AmoyFeels.Input.csproj

using AmoyFeels.Input;
using Brutal.GlfwApi;
using Brutal.Numerics;

var failures = 0;

void Check(bool condition, string name)
{
    Console.WriteLine($"{(condition ? "PASS" : "FAIL")}  {name}");
    if (!condition)
        failures++;
}

static GamepadState PadWith(GamepadButton button)
{
    var state = new GamepadState();
    state.SetButton(button, true);
    return state;
}

// ---- 1. Gamepad button -> action edges --------------------------------------
{
    using var hub = new InputHub();
    var map = new ActionMap();
    map.Bind("jump", Binding.ForGamepadButton(GamepadButton.A));
    map.Bind("jump", Binding.ForKey(GlfwKey.Space));

    map.Update(hub);
    Check(!map.IsDown("jump") && !map.IsPressed("jump"), "idle: jump is up, no edge");

    hub.InjectGamepad(0, PadWith(GamepadButton.A));
    map.Update(hub);
    Check(map.IsDown("jump") && map.IsPressed("jump"), "pad A held: jump down + edge");

    map.Update(hub);
    Check(map.IsDown("jump") && !map.IsPressed("jump"), "pad A still held: edge consumed");

    hub.InjectGamepad(0, default);
    map.Update(hub);
    Check(!map.IsDown("jump"), "pad A released: jump up");

    hub.InjectKey(GlfwKey.Space, true);
    map.Update(hub);
    Check(map.IsPressed("jump"), "keyboard binding on the same action: edge fires");

    hub.InjectGamepad(0, PadWith(GamepadButton.A));
    map.Update(hub);
    Check(map.IsDown("jump"), "second binding: any-of semantics");
}

// ---- 2. Axes: direction sign + binding deadzone -----------------------------
{
    using var hub = new InputHub();
    var map = new ActionMap();
    map.Bind("move_x", Binding.ForGamepadAxis(0, sign: 1f, deadzone: 0.15f));
    map.Bind("move_left", Binding.ForGamepadAxis(0, sign: -1f, deadzone: 0.15f));

    hub.InjectGamepad(0, new GamepadState { LeftStick = new float2(0.9f, 0f) });
    map.Update(hub);
    Check(map.IsDown("move_x") && !map.IsDown("move_left"), "stick right: move_x down, move_left up");
    Check(Math.Abs(map.GetAxis("move_x") - 0.882f) < 0.01f, "stick right: axis rescaled (~0.882)");
    Check(map.GetAxis("move_left") == 0f, "opposite direction contributes 0");

    hub.InjectGamepad(0, new GamepadState { LeftStick = new float2(-0.9f, 0f) });
    map.Update(hub);
    Check(map.IsDown("move_left") && !map.IsDown("move_x"), "stick left: move_left down");
    Check(Math.Abs(map.GetAxis("move_left") - 0.882f) < 0.01f, "stick left: sign flips to +");

    hub.InjectGamepad(0, new GamepadState { LeftStick = new float2(0.10f, 0f) });
    map.Update(hub);
    Check(!map.IsDown("move_x") && map.GetAxis("move_x") == 0f, "below deadzone: no axis");

    // Hub radial deadzone rescale: tiny stick -> exactly (0,0); large -> stretched.
    hub.InjectGamepad(0, new GamepadState { LeftStick = new float2(0.1f, 0.05f) });
    var dead = hub.GetGamepad(0).LeftStick;
    Check(dead.X == 0f && dead.Y == 0f, "hub radial deadzone zeroes tiny sticks");
    hub.InjectGamepad(0, new GamepadState { LeftStick = new float2(0.9f, 0f) });
    Check(Math.Abs(hub.GetGamepad(0).LeftStick.X - 0.882f) < 0.01f, "hub deadzone rescales large sticks");

    // Digital bindings contribute their AxisSign to GetAxis only while held.
    var map2 = new ActionMap();
    map2.Bind("strafe", new Binding { Kind = BindingKind.Key, Key = GlfwKey.A, AxisSign = -1f });
    map2.Update(hub);
    Check(map2.GetAxis("strafe") == 0f, "digital binding at rest contributes 0");
    hub.InjectKey(GlfwKey.A, true);
    map2.Update(hub);
    Check(map2.GetAxis("strafe") == -1f, "digital binding held contributes its sign");
}

// ---- 3. Mouse injection -----------------------------------------------------
{
    using var hub = new InputHub();
    hub.InjectMouse(0, true);
    hub.InjectMousePosition(new float2(12.5f, 40f));
    Check(hub.MouseDown(0) && !hub.MouseDown(1), "mouse button injection");
    Check(hub.MousePosition == new float2(12.5f, 40f), "mouse position injection");
}

// ---- 4. Hotplug events ------------------------------------------------------
{
    using var hub = new InputHub();
    var connected = new List<int>();
    var disconnected = new List<int>();
    hub.OnGamepadConnected += i => connected.Add(i);
    hub.OnGamepadDisconnected += i => disconnected.Add(i);

    hub.InjectGamepad(2, PadWith(GamepadButton.Start));
    Check(connected.Count == 1 && connected[0] == 2 && hub.GamepadCount == 1, "hotplug: connect event + count");
    hub.InjectDisconnect(2);
    Check(disconnected.Count == 1 && disconnected[0] == 2 && hub.GamepadCount == 0, "hotplug: disconnect event + count");
    hub.ClearInjected();
}

// ---- 5. Rebind + SaveBindings/LoadBindings round-trip ------------------------
{
    using var hub = new InputHub();
    var map = new ActionMap();
    map.Bind("jump", Binding.ForKey(GlfwKey.Space));
    map.Bind("jump", Binding.ForGamepadButton(GamepadButton.A));
    map.Bind("jump", Binding.ForMouseButton(0));
    map.Bind("move_x", Binding.ForGamepadAxis(0, sign: 1f, deadzone: 0.15f));

    Check(map.Rebind("jump", Binding.ForKey(GlfwKey.Enter)), "rebind: known action accepted");
    Check(!map.Rebind("nope", Binding.ForKey(GlfwKey.Enter)), "rebind: unknown action rejected");
    hub.InjectKey(GlfwKey.Space, true);
    map.Update(hub);
    Check(!map.IsDown("jump"), "rebind replaced the old binding");
    hub.InjectKey(GlfwKey.Enter, true);
    map.Update(hub);
    Check(map.IsDown("jump"), "rebound key triggers");

    var path = Path.Combine(Path.GetTempPath(), "amoyfeels-input-smoke.bind");
    map.SaveBindings(path);
    var loaded = new ActionMap();
    loaded.LoadBindings(path);
    loaded.Update(hub);
    Check(loaded.IsDown("jump"), "bindings round-trip: key preserved");
    hub.InjectKey(GlfwKey.Enter, false);
    hub.InjectGamepad(0, new GamepadState { LeftStick = new float2(0.9f, 0f) });
    loaded.Update(hub);
    Check(loaded.IsDown("move_x") && Math.Abs(loaded.GetAxis("move_x") - 0.882f) < 0.01f,
        "bindings round-trip: axis sign + deadzone preserved");

    loaded.ClearBindings("jump");
    loaded.Update(hub);
    Check(!loaded.IsDown("jump"), "clearbindings drops the action");
    File.Delete(path);
}

// ---- 6. FocusGraph: wrap, grid, OR-merge, one-shot, hover, routing ----------
{
    using var hub = new InputHub();
    var map = new ActionMap();
    FocusGraph.BindUiDefaults(map);
    var graph = new FocusGraph();
    graph.SetItems(5);

    Check(graph.UiConsumesInput, "focus: UiConsumesInput while items exist");
    Check(graph.MoveNext() && graph.MoveNext() && graph.FocusedIndex == 2, "focus: MoveNext");
    Check(graph.MoveNext() && graph.MoveNext() && graph.MoveNext() && graph.FocusedIndex == 0,
        "focus: MoveNext wraps at the end");
    Check(graph.MovePrev() && graph.FocusedIndex == 4, "focus: MovePrev wraps at the start");

    graph.Columns = 2;
    graph.SetItems(5);
    graph.SetHoveredIndex(0);
    Check(graph.FocusedIndex == 0, "focus: hover selects");
    graph.MoveVertical(1);
    Check(graph.FocusedIndex == 2, "focus: grid down steps by Columns");
    graph.MoveVertical(1);
    Check(graph.FocusedIndex == 4, "focus: grid down again");
    graph.MoveVertical(1);
    Check(graph.FocusedIndex == 1, "focus: grid wraps diagonally (4+2 -> 1)");
    graph.Columns = 1;

    // Input-driven: same physical press via map AND raw devices must move ONCE.
    graph.SetHoveredIndex(0);
    hub.InjectKey(GlfwKey.Down, true);
    hub.InjectGamepad(0, PadWith(GamepadButton.DpadDown));
    map.Update(hub);
    graph.Update(hub, map);
    Check(graph.FocusedIndex == 1, "focus: dpad+key OR-merged into ONE move");

    map.Update(hub);
    graph.Update(hub, map);
    Check(graph.FocusedIndex == 1, "focus: held input does not auto-repeat");

    // Raw fallback with an EMPTY map (no bindings at all).
    var emptyMap = new ActionMap();
    hub.InjectKey(GlfwKey.Down, false);
    hub.InjectGamepad(0, default);
    hub.InjectKey(GlfwKey.Up, true);
    emptyMap.Update(hub);
    graph.Update(hub, emptyMap);
    Check(graph.FocusedIndex == 0, "focus: raw arrow works without any bindings");

    // One-shot accept/cancel consumption.
    hub.InjectGamepad(0, PadWith(GamepadButton.A));
    map.Update(hub);
    graph.Update(hub, map);
    Check(graph.Activate() && !graph.Activate(), "focus: Activate consumes once");
    map.Update(hub);
    graph.Update(hub, map);
    Check(!graph.Activate(), "focus: held accept does not re-fire");

    hub.InjectKey(GlfwKey.Escape, true);
    map.Update(hub);
    graph.Update(hub, map);
    Check(graph.Cancel() && !graph.Cancel(), "focus: Cancel consumes once");

    graph.SetItems(0);
    Check(!graph.UiConsumesInput, "focus: routing hint off with no items");
}

Console.WriteLine(failures == 0 ? "InputSmoke OK" : $"InputSmoke FAILED ({failures} checks)");
return failures == 0 ? 0 : 1;
