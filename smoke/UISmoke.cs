// UISmoke — headless verification of AmoyFeels.UI (no window, no GPU, no devices).
//
// Drives real UiContext + widgets through a FAKE IUiDraw backend and an injected
// InputHub: focus cycling with wrap, accept/click activation, slider clamping and
// horizontal-edge consumption, per-row list navigation, hover-to-focus.
//
// Run from the repo root:  dotnet run engine/smoke/UISmoke.cs
// (content bump: M7 materials & effects — busts the runfile stale-build cache)

#:project ../src/AmoyFeels.UI/AmoyFeels.UI.csproj

using AmoyFeels.Input;
using AmoyFeels.Render;
using AmoyFeels.UI;
using Brutal.GlfwApi;
using Brutal.Numerics;

RunChecks();

static void RunChecks()
{
    var failed = 0;

    void Check(bool ok, string name)
    {
        Console.WriteLine($"check: {name} — {(ok ? "ok" : "FAIL")}");
        if (!ok)
        {
            failed++;
            Environment.ExitCode = 1;
        }
    }

    var draw = new FakeDraw();
    var ui = new UiContext(draw) { ViewportSize = new int2(1280, 720) };
    using var hub = new InputHub();                 // null window = pure injection mode
    var map = new ActionMap();
    FocusGraph.BindUiDefaults(map);
    var focus = new FocusGraph();

    // Camera: 1 world unit = 1 screen px, origin centre. Screen (px, py) <-> world
    // (px - 640, 360 - py). Simple rects keep the hit-test math auditable.
    var camera = new OrthoCamera2D { Position = new float2(0, 0), Zoom = 1, ViewSize = new float2(1280, 720) };

    var b0Activations = 0;
    var b1Activations = 0;
    var b2Activations = 0;
    var listActivations = -1;

    var button0 = new UiButton("New Game", new float2(-600, 300), new float2(200, 60));
    var button1 = new UiButton("Continue", new float2(-600, 220), new float2(200, 60));
    var button2 = new UiButton("Quit", new float2(-600, 140), new float2(200, 60));
    button0.OnActivated += () => b0Activations++;
    button1.OnActivated += () => b1Activations++;
    button2.OnActivated += () => b2Activations++;

    var slider = new UiSlider(new float2(-600, 40), new float2(300, 40), min: 0, max: 10, step: 1, initial: 5);

    var list = new UiList(["Slot A", "Slot B", "Slot C"], new float2(-600, -40), new float2(300, 40));
    list.OnActivated += i => listActivations = i;

    // Slots per frame, in call order: 0..2 buttons, 3 slider, 4..6 list rows = 7 total.
    const int totalSlots = 7;

    void Step()
    {
        hub.Poll();
        map.Update(hub);
        focus.SetItems(totalSlots);
        ui.BeginFrame(camera, hub, map, focus);
        button0.Update(ui); button0.Draw(ui);
        button1.Update(ui); button1.Draw(ui);
        button2.Update(ui); button2.Draw(ui);
        slider.Update(ui); slider.Draw(ui);
        list.Update(ui); list.Draw(ui);
        ui.UpdateFocus(focus);
        ui.EndFrame();
    }

    void Press(GlfwKey key)
    {
        hub.InjectKey(key, true);
        Step();
        hub.InjectKey(key, false);
        Step();
    }

    // ---- 1. focus cycles with wrap ----------------------------------------------------
    Step();
    Check(focus.FocusedIndex == 0, "focus starts at slot 0");
    for (var i = 1; i <= 6; i++)
    {
        Press(GlfwKey.Down);
        Check(focus.FocusedIndex == i, $"Down x{i} -> slot {i}");
    }
    Press(GlfwKey.Down);
    Check(focus.FocusedIndex == 0, "Down x7 wraps back to slot 0");

    // ---- 2. accept activates the focused button exactly once ---------------------------
    Press(GlfwKey.Down);
    Press(GlfwKey.Down); // -> slot 2 (Quit)
    Check(focus.FocusedIndex == 2, "navigate to button 2");
    Press(GlfwKey.Enter);
    Check(b2Activations == 1, "accept activates button 2 exactly once");
    Check(b0Activations == 0 && b1Activations == 0, "no sibling button fired");

    // ---- 3. slider claims horizontal edges and clamps ---------------------------------
    Press(GlfwKey.Down); // slot 2 -> slot 3 (the slider)
    Check(focus.FocusedIndex == 3, "navigate to slider");

    for (var i = 0; i < 10; i++)
        Press(GlfwKey.Left);
    Check(slider.Value == slider.Min, $"slider clamps at Min ({slider.Value})");
    Check(focus.FocusedIndex == 3, "slider consumed left/right: focus stayed put");
    for (var i = 0; i < 20; i++)
        Press(GlfwKey.Right);
    Check(slider.Value == slider.Max, $"slider clamps at Max ({slider.Value})");
    Check(focus.FocusedIndex == 3, "focus still on slider after right presses");

    // ---- 4. list rows navigate with wrap and activate ---------------------------------
    Press(GlfwKey.Down); // -> row 0
    Check(focus.FocusedIndex == 4 && list.SelectedIndex == 0, "list row 0 focused, selection follows");
    Press(GlfwKey.Down);
    Check(focus.FocusedIndex == 5 && list.SelectedIndex == 1, "list row 1 focused");
    Press(GlfwKey.Down);
    Check(focus.FocusedIndex == 6 && list.SelectedIndex == 2, "list row 2 focused");
    Press(GlfwKey.Down);
    Check(focus.FocusedIndex == 0, "list wraps past last row back to slot 0");
    Press(GlfwKey.Down); // -> 1
    Press(GlfwKey.Down); // -> 2
    Press(GlfwKey.Down); // -> 3
    Press(GlfwKey.Down); // -> row 0
    Press(GlfwKey.Down); // -> row 1
    Check(focus.FocusedIndex == 5, "navigate back to list row 1");
    Press(GlfwKey.Enter);
    Check(listActivations == 1 && list.SelectedIndex == 1, "accept activates list row 1");

    // ---- 5. hover moves focus ---------------------------------------------------------
    // Button 1 centre in world = (-500, 190) -> screen (140, 170) under this camera.
    hub.InjectMousePosition(new float2(140, 170));
    Step();
    Check(focus.FocusedIndex == 1, "hovering button 1 moves focus to slot 1");
    Check(ui.HoveredSlot == 1, "hovered slot is button 1");

    // ---- 6. mouse click activates the hovered widget ----------------------------------
    hub.InjectMouse(0, true);
    Step();
    hub.InjectMouse(0, false);
    Step();
    Check(b1Activations == 1, "mouse click activates hovered button 1 exactly once");

    // ---- 7. draw sink actually saw widgets ---------------------------------------------
    Check(draw.Quads > 0, $"fake backend received quads ({draw.Quads})");
    Check(draw.Texts > 0, $"fake backend received text ({draw.Texts})");

    if (failed == 0)
        Console.WriteLine("UISmoke OK");
    else
        Console.WriteLine($"UISmoke FAILED ({failed} checks)");
}

/// <summary>Counting IUiDraw backend — proves widgets emit without a GPU.</summary>
sealed class FakeDraw : IUiDraw
{
    public int Quads;
    public int Texts;
    public int TexturedQuads;

    public void Quad(float2 position, float2 size, float4 color) => Quads++;

    public void Text(string text, float2 topLeft, float maxWidth, float4 color) => Texts++;

    public void Textured(Texture2D texture, float2 position, float2 size, float4 color, float2 uvMin, float2 uvMax) => TexturedQuads++;

    public float2 MeasureText(string text, float maxWidth) => new(text.Length * 8f, 16f);
}
