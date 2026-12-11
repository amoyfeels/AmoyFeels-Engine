
using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// The game's input: what is held now and what changed this frame. One press
/// fires <see cref="Pressed"/> exactly once per key-down cycle — the edge
/// bookkeeping is the engine's, not the game's.
/// </summary>
public sealed class GameInput
{
    private readonly HashSet<Key> _held = [];
    private readonly HashSet<Key> _pressed = [];
    private readonly HashSet<Key> _released = [];
    private readonly HashSet<MouseButton> _mouseHeld = [];
    private readonly HashSet<MouseButton> _mousePressed = [];
    private readonly HashSet<MouseButton> _mouseReleased = [];

    /// <summary>
    /// The wrapped low-level hub — exposed for gamepad reads and for tests that
    /// inject input (see InputHub.InjectKey). Everyday code uses this class.
    /// </summary>
    public InputHub Hub { get; private set; } = new();

    /// <summary>Attaches this input to a real window. The engine calls this after
    /// creating the window and before the first poll; custom loops can do the same.
    /// The previous hub is disposed, so attach before injecting test state.</summary>
    public void AttachWindow(AppWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        Hub.Dispose();
        Hub = new InputHub(window);
        _held.Clear();
        _pressed.Clear();
        _released.Clear();
        _mouseHeld.Clear();
        _mousePressed.Clear();
        _mouseReleased.Clear();
    }

    /// <summary>True while the key is down.</summary>
    public bool Held(Key key) => _held.Contains(key);

    /// <summary>True only on the frame the key went down.</summary>
    public bool Pressed(Key key) => _pressed.Contains(key);

    /// <summary>True only on the frame the key went up.</summary>
    public bool Released(Key key) => _released.Contains(key);

    /// <summary>True while the mouse button is down.</summary>
    public bool MouseHeld(MouseButton button) => _mouseHeld.Contains(button);

    /// <summary>True only on the frame the button went down.</summary>
    public bool MousePressed(MouseButton button) => _mousePressed.Contains(button);

    /// <summary>True only on the frame the button went up.</summary>
    public bool MouseReleased(MouseButton button) => _mouseReleased.Contains(button);

    private static readonly Key[] s_keys = Enum.GetValues<Key>();
    private static readonly MouseButton[] s_mouseButtons = Enum.GetValues<MouseButton>();

    /// <summary>Mouse position in window pixels.</summary>
    public float2 MousePosition => Hub.MousePosition;

    /// <summary>Advances one frame of edge state (the engine calls this once per frame).</summary>
    public void Poll()
    {
        Hub.Poll();
        _pressed.Clear();
        _released.Clear();
        _mousePressed.Clear();
        _mouseReleased.Clear();

        foreach (Key key in s_keys)
        {
            var down = Hub.KeyDown(key);
            if (down && _held.Add(key))
                _pressed.Add(key);
            else if (!down && _held.Remove(key))
                _released.Add(key);
        }

        foreach (MouseButton button in s_mouseButtons)
        {
            var down = Hub.MouseDown(button);
            if (down && _mouseHeld.Add(button))
                _mousePressed.Add(button);
            else if (!down && _mouseHeld.Remove(button))
                _mouseReleased.Add(button);
        }
    }
}
