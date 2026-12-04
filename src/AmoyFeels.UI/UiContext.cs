using AmoyFeels.Input;
using AmoyFeels.Render;
using AmoyFeels.Text;
using Brutal.GlfwApi;
using Brutal.Numerics;

namespace AmoyFeels.UI;

/// <summary>
/// The per-frame hub of player-facing UI: input snapshot, focus mapping, hover/click
/// hit-testing and the draw helpers widgets use. This is the UI players see (menus,
/// dialogue boxes, HUDs) — not the ImGui dev-tools overlay.
///
/// Usage pattern (copy-paste this):
/// <code>
/// // once:
/// var ui = new UiContext(renderer, fontAtlas);   // or new UiContext(myIUiDraw) for tests
/// ui.ViewportSize = window.Size;                  // framebuffer px, update on resize
/// FocusGraph.BindUiDefaults(map);                 // ui_up/down/left/right/accept/cancel
///
/// // per frame, inside renderer.BeginFrame(...)/Begin2D(camera):
/// hub.Poll();
/// map.Update(hub);
/// focus.SetItems(totalInteractiveSlots);          // buttons + slider + list rows, see below
/// ui.BeginFrame(camera, hub, map, focus);
/// button.Update(ui);  button.Draw(ui);            // each widget once per frame, stable order
/// ...
/// ui.UpdateFocus(focus);                          // NOT focus.Update — widgets may have
///                                                 // consumed edges (sliders take left/right)
/// ui.EndFrame();
/// </code>
///
/// Focus slots: every interactive widget claims one slot per frame in first-touch order —
/// a button/slider is one slot, a <see cref="UiList"/> is one slot PER ROW. Widgets are
/// therefore registered 0..n-1 in the order their Update/Draw first runs; keep that order
/// stable across frames and tell <see cref="FocusGraph.SetItems"/> the total. The focused
/// slot is <see cref="FocusGraph.FocusedIndex"/>; hovering a widget moves focus to it.
///
/// <see cref="ViewportSize"/> and <see cref="InputHub.MousePosition"/> must be in the SAME
/// pixel space (framebuffer px; on Retina displays scale GLFW points by the framebuffer
/// ratio yourself).
/// </summary>
public sealed class UiContext
{
    readonly IUiDraw _draw;

    long _frame;
    int _nextSlot;
    int _hoveredSlot;
    InputHub _hub = null!;
    ActionMap _map = null!;
    FocusGraph _focus = null!;
    OrthoCamera2D _camera = null!;

    float2 _mouseWorld;
    bool _mouseDown;
    bool _prevMouseDown;
    bool _up, _down, _left, _right, _accept, _cancel;
    bool _prevUp, _prevDown, _prevLeft, _prevRight, _prevAccept, _prevCancel;

    /// <summary>Theme applied by the built-in widgets. Set freely before/inside a frame.</summary>
    public UiTheme Theme = UiTheme.Default();

    /// <summary>
    /// Window framebuffer size in pixels — used to convert mouse position to world space.
    /// Same units as <see cref="InputHub.MousePosition"/>.
    /// </summary>
    public int2 ViewportSize { get; set; } = new(1280, 720);

    /// <summary>True when a widget already consumed the accept edge this frame.</summary>
    public bool AcceptConsumed { get; set; }

    /// <summary>True when a widget (e.g. a focused slider) already consumed left/right this frame.</summary>
    public bool HorizontalConsumed { get; set; }

    /// <summary>True when a widget already consumed the cancel edge this frame.</summary>
    public bool CancelConsumed { get; set; }

    /// <summary>Slot hovered by the mouse this frame, or -1. Last hit-test wins (topmost).</summary>
    public int HoveredSlot => _hoveredSlot;

    /// <summary>Mouse position in world units (Y-up), valid between Begin/EndFrame.</summary>
    public float2 MouseWorld => _mouseWorld;

    /// <summary>Accept edge this frame (ui_accept or Enter/Space/A), regardless of consumption.</summary>
    public bool AcceptEdge => _accept;

    /// <summary>Cancel edge this frame (ui_cancel or Esc/B).</summary>
    public bool CancelEdge => _cancel;

    /// <summary>Left edge this frame (ui_left or Left/dpad/stick).</summary>
    public bool LeftEdge => _left;

    /// <summary>Right edge this frame (ui_right or Right/dpad/stick).</summary>
    public bool RightEdge => _right;

    /// <summary>True on the frame the primary mouse button was pressed.</summary>
    public bool MouseClicked => _mouseDown && !_prevMouseDown;

    /// <summary>True while the primary mouse button is held.</summary>
    public bool MouseDown => _mouseDown;

    /// <summary>Frame counter — widgets use it to register a focus slot once per frame.</summary>
    public long Frame => _frame;

    /// <summary>Creates a UI context over the production renderer/font backend.</summary>
    public UiContext(Renderer renderer, FontAtlas font)
        : this(new RendererUiDraw(renderer, font))
    {
    }

    /// <summary>
    /// Creates a UI context over any <see cref="IUiDraw"/> backend — the test seam.
    /// See <c>engine/smoke/UISmoke.cs</c> for a fake used to drive menus headlessly.
    /// </summary>
    public UiContext(IUiDraw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        _draw = draw;
    }

    /// <summary>
    /// Begins a UI frame: snapshots input (call after <c>hub.Poll()</c> and
    /// <c>map.Update(hub)</c>), converts the mouse to world space and resets slot order.
    /// </summary>
    public void BeginFrame(in OrthoCamera2D camera, InputHub hub, ActionMap map, FocusGraph focus)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(focus);
        _camera = camera;
        _hub = hub;
        _map = map;
        _focus = focus;
        _frame++;
        _nextSlot = 0;
        _hoveredSlot = -1;
        AcceptConsumed = false;
        HorizontalConsumed = false;
        CancelConsumed = false;

        // Mouse: level state + click edge + world position (Y-up camera, y-down screen px).
        _prevMouseDown = _mouseDown;
        _mouseDown = hub.MouseDown(0);
        var zoom = camera.PixelPerfect ? MathF.Max(1, MathF.Round(camera.Zoom)) : camera.Zoom;
        var size = ViewportSize;
        var scaleX = size.X * zoom / camera.ViewSize.X;
        var scaleY = size.Y * zoom / camera.ViewSize.Y;
        var screen = hub.MousePosition;
        _mouseWorld = new float2(
            camera.Position.X + (screen.X - size.X * 0.5f) / scaleX,
            camera.Position.Y + (size.Y * 0.5f - screen.Y) / scaleY);

        // UI action edges, OR-merged from the map and raw devices (same convention as
        // FocusGraph.Update: one physical press counts once).
        SampleEdges(hub, map);
    }

    /// <summary>Ends the UI frame. Reserved for future batching; safe to call always.</summary>
    public void EndFrame()
    {
    }

    /// <summary>
    /// Consumption-aware replacement for <c>FocusGraph.Update</c>: moves focus from
    /// ui_up/down/left/right, but skips left/right when a widget (a focused slider)
    /// consumed them via <see cref="HorizontalConsumed"/>. Accept/cancel one-shots on
    /// the graph are left for the caller unless a widget consumed the edge.
    /// Call EXACTLY ONE of this or <c>focus.Update(hub, map)</c> per frame, never both.
    /// </summary>
    public void UpdateFocus(FocusGraph focus)
    {
        ArgumentNullException.ThrowIfNull(focus);
        if (_up)
            focus.MoveVertical(-1);
        if (_down)
            focus.MoveVertical(1);
        if (_left && !HorizontalConsumed)
            focus.MovePrev();
        if (_right && !HorizontalConsumed)
            focus.MoveNext();
    }

    /// <summary>
    /// Registers one interactive region for this frame and returns its focus slot
    /// (sequential, first-touch order). If the mouse is inside the region the focus
    /// graph's hovered index is set (topmost region wins: later registrations override).
    /// Widgets call this at most once per frame via their own frame-stamp guard.
    /// </summary>
    public int EnsureSlot(float2 position, float2 size)
    {
        var slot = _nextSlot++;
        if (MouseInside(position, size))
        {
            _hoveredSlot = slot;
            _focus?.SetHoveredIndex(slot);
        }
        return slot;
    }

    /// <summary>True when <paramref name="slot"/> holds focus this frame.</summary>
    public bool IsFocused(int slot) => _focus is { } focus && focus.FocusedIndex == slot;

    /// <summary>True when the accept edge hits the focused slot and nobody consumed it yet.</summary>
    public bool AcceptPressed(int slot) => _accept && !AcceptConsumed && IsFocused(slot);

    /// <summary>True when the cancel edge hits the focused slot and nobody consumed it yet.</summary>
    public bool CancelPressed(int slot) => _cancel && !CancelConsumed && IsFocused(slot);

    /// <summary>True when the mouse is inside the region (top-left anchor, Y-up).</summary>
    public bool MouseInside(float2 position, float2 size) =>
        _mouseWorld.X >= position.X && _mouseWorld.X <= position.X + size.X &&
        _mouseWorld.Y <= position.Y && _mouseWorld.Y >= position.Y - size.Y;

    // ---- draw helpers: used by the built-in widgets; public so customers can build their own ----

    /// <summary>Draws a solid quad whose top-left is at <paramref name="position"/>.</summary>
    public void DrawQuad(float2 position, float2 size, float4 color) => _draw.Quad(position, size, color);

    /// <summary>Draws a filled box with a border of <paramref name="borderColor"/>.</summary>
    public void DrawBox(float2 position, float2 size, float4 fill, float4 borderColor)
    {
        var thickness = MathF.Max(1f, Theme.Padding * 0.2f);
        _draw.Quad(position, size, fill);
        _draw.Quad(position, new float2(size.X, thickness), borderColor);                                    // top
        _draw.Quad(new float2(position.X, position.Y - size.Y + thickness), new float2(size.X, thickness), borderColor); // bottom
        _draw.Quad(position, new float2(thickness, size.Y), borderColor);                                     // left
        _draw.Quad(new float2(position.X + size.X - thickness, position.Y), new float2(thickness, size.Y), borderColor); // right
    }

    /// <summary>Draws a themed panel (fill + border, focus colour when <paramref name="focused"/>).</summary>
    public void DrawPanel(float2 position, float2 size, bool focused) =>
        DrawBox(position, size, Theme.PanelColor, focused ? Theme.FocusColor : Theme.PanelBorderColor);

    /// <summary>Draws text with its top-left at <paramref name="position"/>.</summary>
    public void DrawText(string text, float2 position, float4 color, float maxWidth) =>
        _draw.Text(text, position, maxWidth, color);

    /// <summary>Draws a textured quad (UV semantics as <see cref="Sprite2D"/>).</summary>
    public void DrawTextured(Texture2D texture, float2 position, float2 size, float4 color, float2 uvMin, float2 uvMax) =>
        _draw.Textured(texture, position, size, color, uvMin, uvMax);

    /// <summary>Measures a text block with the same wrapping as <see cref="DrawText"/>.</summary>
    public float2 MeasureText(string text, float maxWidth) => _draw.MeasureText(text, maxWidth);

    void SampleEdges(InputHub hub, ActionMap map)
    {
        var pad = hub.GetGamepad(0);

        var upDown = map.IsDown("ui_up") || hub.KeyDown(GlfwKey.Up) || pad.IsDown(GamepadButton.DpadUp) || pad.LeftStick.Y > 0.5f;
        var downDown = map.IsDown("ui_down") || hub.KeyDown(GlfwKey.Down) || pad.IsDown(GamepadButton.DpadDown) || pad.LeftStick.Y < -0.5f;
        var leftDown = map.IsDown("ui_left") || hub.KeyDown(GlfwKey.Left) || pad.IsDown(GamepadButton.DpadLeft) || pad.LeftStick.X < -0.5f;
        var rightDown = map.IsDown("ui_right") || hub.KeyDown(GlfwKey.Right) || pad.IsDown(GamepadButton.DpadRight) || pad.LeftStick.X > 0.5f;
        var acceptDown = map.IsDown("ui_accept") || hub.KeyDown(GlfwKey.Enter) || hub.KeyDown(GlfwKey.Space) || pad.IsDown(GamepadButton.A);
        var cancelDown = map.IsDown("ui_cancel") || hub.KeyDown(GlfwKey.Escape) || pad.IsDown(GamepadButton.B);

        _up = upDown && !_prevUp;
        _down = downDown && !_prevDown;
        _left = leftDown && !_prevLeft;
        _right = rightDown && !_prevRight;
        _accept = acceptDown && !_prevAccept;
        _cancel = cancelDown && !_prevCancel;

        _prevUp = upDown;
        _prevDown = downDown;
        _prevLeft = leftDown;
        _prevRight = rightDown;
        _prevAccept = acceptDown;
        _prevCancel = cancelDown;
    }
}
