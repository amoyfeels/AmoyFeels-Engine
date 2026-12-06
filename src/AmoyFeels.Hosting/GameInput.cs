using AmoyFeels.Input;
using Brutal.GlfwApi;
using Brutal.Numerics;

namespace AmoyFeels;

/// <summary>
/// The game's input: what is held now and what changed this frame. One press
/// fires <see cref="Pressed"/> exactly once per key-down cycle — the edge
/// bookkeeping is the engine's, not the game's.
/// </summary>
public sealed class GameInput
{
    private readonly HashSet<GlfwKey> _held = [];
    private readonly HashSet<GlfwKey> _pressed = [];
    private readonly HashSet<GlfwKey> _released = [];
    private readonly HashSet<int> _mouseHeld = [];
    private readonly HashSet<int> _mousePressed = [];
    private readonly HashSet<int> _mouseReleased = [];

    /// <summary>
    /// The wrapped low-level hub — exposed for gamepad reads and for tests that
    /// inject input (see InputHub.InjectKey). Everyday code uses this class.
    /// </summary>
    public InputHub Hub { get; } = new();

    /// <summary>True while the key is down.</summary>
    public bool Held(GlfwKey key) => _held.Contains(key);

    /// <summary>True only on the frame the key went down.</summary>
    public bool Pressed(GlfwKey key) => _pressed.Contains(key);

    /// <summary>True only on the frame the key went up.</summary>
    public bool Released(GlfwKey key) => _released.Contains(key);

    /// <summary>True while the mouse button is down (0 = left, 1 = right, 2 = middle).</summary>
    public bool MouseHeld(int button) => _mouseHeld.Contains(button);

    /// <summary>True only on the frame the button went down.</summary>
    public bool MousePressed(int button) => _mousePressed.Contains(button);

    /// <summary>True only on the frame the button went up.</summary>
    public bool MouseReleased(int button) => _mouseReleased.Contains(button);

    /// <summary>Mouse position in window pixels.</summary>
    public float2 MousePosition => InputState.MousePosition;

    /// <summary>Advances one frame of edge state (the engine calls this once per frame).</summary>
    public void Poll()
    {
        Hub.Poll();
        _pressed.Clear();
        _released.Clear();
        _mousePressed.Clear();
        _mouseReleased.Clear();

        foreach (GlfwKey key in Enum.GetValues<GlfwKey>())
        {
            var down = Hub.KeyDown(key);
            if (down && _held.Add(key))
                _pressed.Add(key);
            else if (!down && _held.Remove(key))
                _released.Add(key);
        }

        for (var button = 0; button <= 2; button++)
        {
            var down = Hub.MouseDown(button);
            if (down && _mouseHeld.Add(button))
                _mousePressed.Add(button);
            else if (!down && _mouseHeld.Remove(button))
                _mouseReleased.Add(button);
        }
    }
}
