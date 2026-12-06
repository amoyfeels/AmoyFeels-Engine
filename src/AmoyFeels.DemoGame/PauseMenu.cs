// PauseMenu — the in-game pause overlay (player-facing, AmoyFeels.UI).
// Modes: Main (Resume / Save Game / Load Game / Quit to Menu / Quit Game) and a
// slot-picker for save or load (3 slots with titles + timestamps). Drawn over the
// frozen scene in its own 2D pass with a fixed 1280x720 camera.

using AmoyFeels.Input;
using AmoyFeels.Render;
using AmoyFeels.Save;
using AmoyFeels.Text;
using AmoyFeels.UI;
using AmoyFeels.Numerics;

namespace AmoyFeels.DemoGame;

sealed class PauseMenu
{
    enum Mode
    {
        Main,
        PickSaveSlot,
        PickLoadSlot,
    }

    const float PanelX = 390f;
    const float PanelTop = 640f;
    const float ButtonW = 430f;
    const float ButtonH = 58f;

    readonly InputHub _hub;
    readonly ActionMap _map;
    readonly FocusGraph _focus = new();
    readonly UiContext _ui;
    readonly Action _onResume;
    readonly Func<int, SaveSlotInfo> _probeSlot;

    readonly UiButton _resume;
    readonly UiButton _save;
    readonly UiButton _load;
    readonly UiButton _toMenu;
    readonly UiButton _quit;
    readonly UiButton _back;
    readonly UiList _slots;

    readonly OrthoCamera2D _camera = new()
    {
        Position = new float2(640, 360),
        Zoom = 1,
        PixelPerfect = false,
        ViewSize = new float2(1280, 720),
    };

    Mode _mode = Mode.Main;
    bool _justOpened;
    string _message = "";
    float _uiTime; // animated on the ui clock: the menu lives while gameplay is frozen

    public PauseMenu(Renderer renderer, InputHub hub, ActionMap map, FontAtlas font,
        Func<int, SaveSlotInfo> probeSlot,
        Action onResume, Action<int> onSaveSlot, Action<int> onLoadSlot,
        Action onQuitToMenu, Action onQuitGame)
    {
        _hub = hub;
        _map = map;
        _probeSlot = probeSlot;
        _onResume = onResume;

        _ui = new UiContext(renderer, font);
        _ui.Theme = UiTheme.Default();

        _resume = new UiButton("Resume", new float2(PanelX, 545), new float2(ButtonW, ButtonH));
        _save = new UiButton("Save Game", new float2(PanelX, 471), new float2(ButtonW, ButtonH));
        _load = new UiButton("Load Game", new float2(PanelX, 397), new float2(ButtonW, ButtonH));
        _toMenu = new UiButton("Quit to Menu", new float2(PanelX, 323), new float2(ButtonW, ButtonH));
        _quit = new UiButton("Quit Game", new float2(PanelX, 249), new float2(ButtonW, ButtonH));
        _back = new UiButton("Back", new float2(PanelX, 323), new float2(ButtonW, ButtonH));
        _slots = new UiList(BuildSlotLabels(), new float2(PanelX, 533), new float2(ButtonW, 62));

        _resume.OnActivated += onResume;
        _save.OnActivated += () => { _mode = Mode.PickSaveSlot; _message = "pick a slot to save into"; };
        _load.OnActivated += () => { _mode = Mode.PickLoadSlot; _message = "pick a slot to load"; };
        _toMenu.OnActivated += onQuitToMenu;
        _quit.OnActivated += onQuitGame;
        _back.OnActivated += () => { _mode = Mode.Main; _message = ""; };
        _slots.OnActivated += index =>
        {
            if (_mode == Mode.PickSaveSlot)
                onSaveSlot(index);
            else
                onLoadSlot(index);
        };
    }

    /// <summary>True while the pause overlay owns the screen.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Opens the pause overlay in its main mode.</summary>
    public void Open()
    {
        IsOpen = true;
        _mode = Mode.Main;
        _message = "";
        _justOpened = true; // the cancel edge that opened us must not also close us
    }

    /// <summary>Closes the overlay.</summary>
    public void Close() => IsOpen = false;

    /// <summary>Returns to the main mode with a status line (e.g. "Saved to slot 1").</summary>
    public void SetMessage(string message)
    {
        _message = message;
        _mode = Mode.Main;
    }

    /// <summary>Advances menu-local animation on the UI clock (call every frame while open).</summary>
    public void Update(float dt) => _uiTime += dt;

    /// <summary>Draws the overlay in its own 2D pass. Call only while <see cref="IsOpen"/>.</summary>
    public void Draw(Renderer renderer)
    {
        renderer.Begin2D(_camera);

        _ui.DrawQuad(new float2(0, 720), new float2(1280, 720), new float4(0f, 0f, 0f, 0.55f));
        _ui.DrawPanel(new float2(PanelX - 35, PanelTop), new float2(ButtonW + 70, 520), false);

        var slotCount = _mode == Mode.Main ? 5 : SaveState.SlotCount + 1;
        _focus.SetItems(slotCount);
        _ui.ViewportSize = new int2(1280, 720);
        _ui.BeginFrame(_camera, _hub, _map, _focus);

        _ui.DrawText($"Paused{new string('.', (int)(_uiTime * 2f) % 4)}", new float2(PanelX, PanelTop - 52), new float4(0.98f, 0.93f, 0.80f, 1f), 500);
        if (_message.Length > 0)
            _ui.DrawText(_message, new float2(PanelX, PanelTop - 88), new float4(0.72f, 0.74f, 0.80f, 1f), 500);

        if (!_justOpened)
        {
            if (_mode == Mode.Main)
            {
                _resume.Update(_ui);
                _save.Update(_ui);
                _load.Update(_ui);
                _toMenu.Update(_ui);
                _quit.Update(_ui);
            }
            else
            {
                _slots.Items = BuildSlotLabels();
                _slots.Update(_ui);
                _back.Update(_ui);
            }

            // Cancel returns one level back (or closes from the main mode).
            if (_ui.CancelEdge && !_ui.CancelConsumed)
            {
                if (_mode == Mode.Main)
                    _onResume(); // closes via the game's Resume path (single source of truth)
                else
                {
                    _mode = Mode.Main;
                    _message = "";
                }
            }
        }

        if (_mode == Mode.Main)
        {
            _resume.Draw(_ui);
            _save.Draw(_ui);
            _load.Draw(_ui);
            _toMenu.Draw(_ui);
            _quit.Draw(_ui);
        }
        else
        {
            _slots.Draw(_ui);
            _back.Draw(_ui);
        }

        _ui.DrawText("Esc/B: back", new float2(PanelX, 175), new float4(0.55f, 0.56f, 0.62f, 1f), 500);

        if (!_justOpened)
            _ui.UpdateFocus(_focus);
        _justOpened = false;
        _ui.EndFrame();
        renderer.End2D();
    }

    string[] BuildSlotLabels()
    {
        var labels = new string[SaveState.SlotCount];
        for (var i = 0; i < labels.Length; i++)
        {
            var info = _probeSlot(i);
            if (!info.Exists)
                labels[i] = $"Slot {i}: (empty)";
            else if (!info.Valid)
                labels[i] = $"Slot {i}: (corrupt)";
            else
            {
                var when = DateTimeOffset.FromUnixTimeSeconds(info.TimestampUnix).ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                labels[i] = $"Slot {i}: {info.Title}   {when}";
            }
        }

        return labels;
    }
}
