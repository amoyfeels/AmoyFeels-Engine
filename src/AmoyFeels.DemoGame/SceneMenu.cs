// SceneMenu — the main menu: the first screen a player sees. Gamepad-first
// navigation through FocusGraph/UiContext (AmoyFeels.UI), mouse hover + click
// included. Buttons: Continue (muted when no valid save), New Game, Sandbox, Quit.

using AmoyFeels.Input;
using AmoyFeels.Render;
using AmoyFeels.Text;
using AmoyFeels.UI;
using AmoyFeels.Numerics;

namespace AmoyFeels.DemoGame;

sealed class SceneMenu : IDemoScene
{
    const float ButtonW = 340f;
    const float ButtonH = 64f;
    const float ButtonX = 640f - ButtonW / 2;   // centred on the 1280-wide view

    readonly InputHub _hub;
    readonly ActionMap _map;
    readonly FocusGraph _focus = new();
    readonly UiContext _ui;

    readonly UiButton _continue;
    readonly UiButton _newGame;
    readonly UiButton _sandbox;
    readonly UiButton _quit;

    readonly OrthoCamera2D _camera = new()
    {
        Position = new float2(640, 360),
        Zoom = 1,
        PixelPerfect = false,
        ViewSize = new float2(1280, 720),
    };

    readonly Action _onNewGame;
    readonly Action _onSandbox;
    readonly Action _onContinue;
    readonly Action _onQuit;
    readonly Func<bool> _canContinue;

    public SceneMenu(Renderer renderer, InputHub hub, ActionMap map, FontAtlas font,
        Action onNewGame, Action onSandbox, Action onContinue, Action onQuit, Func<bool> canContinue)
    {
        _hub = hub;
        _map = map;
        _onNewGame = onNewGame;
        _onSandbox = onSandbox;
        _onContinue = onContinue;
        _onQuit = onQuit;
        _canContinue = canContinue;

        _ui = new UiContext(renderer, font);
        _ui.Theme = UiTheme.Default();

        // Top-left anchored rows descending from y=500 (Y-up world).
        _continue = new UiButton("Continue", new float2(ButtonX, 500), new float2(ButtonW, ButtonH));
        _newGame = new UiButton("New Game", new float2(ButtonX, 420), new float2(ButtonW, ButtonH));
        _sandbox = new UiButton("Sandbox", new float2(ButtonX, 340), new float2(ButtonW, ButtonH));
        _quit = new UiButton("Quit", new float2(ButtonX, 260), new float2(ButtonW, ButtonH));

        _continue.OnActivated += () => { if (_canContinue()) { _onContinue(); } };
        _newGame.OnActivated += _onNewGame;
        _sandbox.OnActivated += _onSandbox;
        _quit.OnActivated += _onQuit;
    }

    public string Status => "main menu";

    /// <summary>Which button currently holds UI focus (0=Continue, 1=New Game, 2=Sandbox, 3=Quit) — selftest seam.</summary>
    public int FocusedIndex => _focus.FocusedIndex;

    public void Enter()
    {
        _focus.SetItems(0); // documented FocusGraph reset: parks the focus back at the top
    }

    public void Update(float dt)
    {
        // Menus are immediate-mode: input happens in Draw inside the UI frame.
    }

    public void Draw(Renderer renderer, bool acceptInput)
    {
        renderer.Begin2D(_camera);

        // Backdrop: dark veil + accent bar so the menu reads as its own screen.
        _ui.DrawQuad(new float2(0, 720), new float2(1280, 720), new float4(0.05f, 0.06f, 0.10f, 1f));
        _ui.DrawQuad(new float2(0, 720), new float2(1280, 6), new float4(0.95f, 0.72f, 0.28f, 1f));

        _focus.SetItems(4);
        _ui.ViewportSize = new int2(1280, 720); // the menu camera maps 1:1 to the design grid
        _ui.BeginFrame(_camera, _hub, _map, _focus);

        _ui.DrawText("AmoyFeels Engine Demo", new float2(395, 630), new float4(0.98f, 0.93f, 0.80f, 1f), 640);
        _ui.DrawText("offline 2D — every art style — gamepad-first", new float2(415, 585), new float4(0.62f, 0.64f, 0.72f, 1f), 640);

        if (acceptInput)
        {
            _continue.Update(_ui);
            _newGame.Update(_ui);
            _sandbox.Update(_ui);
            _quit.Update(_ui);
        }

        // Continue is muted and inert without a valid save, but keeps its focus slot
        // so the menu layout never shifts under the player's thumb.
        if (_canContinue())
        {
            _continue.Draw(_ui);
        }
        else
        {
            var t = _ui.Theme;
            var muted = t;
            muted.ButtonColor = new float4(0.10f, 0.11f, 0.14f, 0.8f);
            muted.ButtonFocusColor = new float4(0.13f, 0.14f, 0.18f, 0.8f);
            muted.TextColor = new float4(0.45f, 0.46f, 0.50f, 1f);
            _ui.Theme = muted;
            _continue.Draw(_ui);
            _ui.Theme = t;
        }

        _newGame.Draw(_ui);
        _sandbox.Draw(_ui);
        _quit.Draw(_ui);

        _ui.DrawText("Continue loads the newest save  ·  keys 1/2 jump straight into a scene",
            new float2(345, 175), new float4(0.55f, 0.56f, 0.62f, 1f), 700);

        if (acceptInput)
            _ui.UpdateFocus(_focus);
        _ui.EndFrame();
        renderer.End2D();
    }
}
