// AmoyFeels input vocabulary — the customer-facing key/button names.
//
// THE BOUNDARY LAW (docs/customer/NO-BRUTAL.md): customer code names AmoyFeels
// types only. The GlfwKey mapping lives here as ENGINE PLUMBING (internal), so
// the GLFW dependency never appears in a public signature.
namespace AmoyFeels;

/// <summary>
/// Keyboard keys. Mirrors exactly the keys the engine and its games use — the
/// vocabulary grows with real needs, never speculatively (less is better).
/// </summary>
public enum Key
{
    // letters
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,

    // digits
    Number0, Number1, Number2, Number3, Number4, Number5, Number6, Number7, Number8, Number9,

    // controls
    Escape, Enter, Tab, Backspace, Delete, Insert,
    Home, End, PageUp, PageDown,
    Space, Minus, Equal, GraveAccent, LeftBracket, RightBracket,
    LeftShift, RightShift,

    // arrows
    Left, Right, Up, Down,

    // function
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
}

/// <summary>Mouse buttons.</summary>
public enum MouseButton
{
    Left,
    Right,
    Middle,
}

/// <summary>ENGINE PLUMBING — the GLFW seam. Internal: customers never see GlfwKey.</summary>
internal static class KeyMap
{
    internal static Brutal.GlfwApi.GlfwKey ToGlfw(Key key) => key switch
    {
        Key.A => Brutal.GlfwApi.GlfwKey.A,
        Key.B => Brutal.GlfwApi.GlfwKey.B,
        Key.C => Brutal.GlfwApi.GlfwKey.C,
        Key.D => Brutal.GlfwApi.GlfwKey.D,
        Key.E => Brutal.GlfwApi.GlfwKey.E,
        Key.F => Brutal.GlfwApi.GlfwKey.F,
        Key.G => Brutal.GlfwApi.GlfwKey.G,
        Key.H => Brutal.GlfwApi.GlfwKey.H,
        Key.I => Brutal.GlfwApi.GlfwKey.I,
        Key.J => Brutal.GlfwApi.GlfwKey.J,
        Key.K => Brutal.GlfwApi.GlfwKey.K,
        Key.L => Brutal.GlfwApi.GlfwKey.L,
        Key.M => Brutal.GlfwApi.GlfwKey.M,
        Key.N => Brutal.GlfwApi.GlfwKey.N,
        Key.O => Brutal.GlfwApi.GlfwKey.O,
        Key.P => Brutal.GlfwApi.GlfwKey.P,
        Key.Q => Brutal.GlfwApi.GlfwKey.Q,
        Key.R => Brutal.GlfwApi.GlfwKey.R,
        Key.S => Brutal.GlfwApi.GlfwKey.S,
        Key.T => Brutal.GlfwApi.GlfwKey.T,
        Key.U => Brutal.GlfwApi.GlfwKey.U,
        Key.V => Brutal.GlfwApi.GlfwKey.V,
        Key.W => Brutal.GlfwApi.GlfwKey.W,
        Key.X => Brutal.GlfwApi.GlfwKey.X,
        Key.Y => Brutal.GlfwApi.GlfwKey.Y,
        Key.Z => Brutal.GlfwApi.GlfwKey.Z,
        Key.Number0 => Brutal.GlfwApi.GlfwKey.Number0,
        Key.Number1 => Brutal.GlfwApi.GlfwKey.Number1,
        Key.Number2 => Brutal.GlfwApi.GlfwKey.Number2,
        Key.Number3 => Brutal.GlfwApi.GlfwKey.Number3,
        Key.Number4 => Brutal.GlfwApi.GlfwKey.Number4,
        Key.Number5 => Brutal.GlfwApi.GlfwKey.Number5,
        Key.Number6 => Brutal.GlfwApi.GlfwKey.Number6,
        Key.Number7 => Brutal.GlfwApi.GlfwKey.Number7,
        Key.Number8 => Brutal.GlfwApi.GlfwKey.Number8,
        Key.Number9 => Brutal.GlfwApi.GlfwKey.Number9,
        Key.Escape => Brutal.GlfwApi.GlfwKey.Escape,
        Key.Enter => Brutal.GlfwApi.GlfwKey.Enter,
        Key.Tab => Brutal.GlfwApi.GlfwKey.Tab,
        Key.Backspace => Brutal.GlfwApi.GlfwKey.Backspace,
        Key.Delete => Brutal.GlfwApi.GlfwKey.Delete,
        Key.Insert => Brutal.GlfwApi.GlfwKey.Insert,
        Key.Home => Brutal.GlfwApi.GlfwKey.Home,
        Key.End => Brutal.GlfwApi.GlfwKey.End,
        Key.PageUp => Brutal.GlfwApi.GlfwKey.PageUp,
        Key.PageDown => Brutal.GlfwApi.GlfwKey.PageDown,
        Key.Space => Brutal.GlfwApi.GlfwKey.Space,
        Key.Minus => Brutal.GlfwApi.GlfwKey.Minus,
        Key.Equal => Brutal.GlfwApi.GlfwKey.Equal,
        Key.GraveAccent => Brutal.GlfwApi.GlfwKey.GraveAccent,
        Key.LeftBracket => Brutal.GlfwApi.GlfwKey.LeftBracket,
        Key.RightBracket => Brutal.GlfwApi.GlfwKey.RightBracket,
        Key.LeftShift => Brutal.GlfwApi.GlfwKey.LeftShift,
        Key.RightShift => Brutal.GlfwApi.GlfwKey.RightShift,
        Key.Left => Brutal.GlfwApi.GlfwKey.Left,
        Key.Right => Brutal.GlfwApi.GlfwKey.Right,
        Key.Up => Brutal.GlfwApi.GlfwKey.Up,
        Key.Down => Brutal.GlfwApi.GlfwKey.Down,
        Key.F1 => Brutal.GlfwApi.GlfwKey.F1,
        Key.F2 => Brutal.GlfwApi.GlfwKey.F2,
        Key.F3 => Brutal.GlfwApi.GlfwKey.F3,
        Key.F4 => Brutal.GlfwApi.GlfwKey.F4,
        Key.F5 => Brutal.GlfwApi.GlfwKey.F5,
        Key.F6 => Brutal.GlfwApi.GlfwKey.F6,
        Key.F7 => Brutal.GlfwApi.GlfwKey.F7,
        Key.F8 => Brutal.GlfwApi.GlfwKey.F8,
        Key.F9 => Brutal.GlfwApi.GlfwKey.F9,
        Key.F10 => Brutal.GlfwApi.GlfwKey.F10,
        Key.F11 => Brutal.GlfwApi.GlfwKey.F11,
        Key.F12 => Brutal.GlfwApi.GlfwKey.F12,
        _ => Brutal.GlfwApi.GlfwKey.Unknown,
    };

    internal static Key FromGlfw(Brutal.GlfwApi.GlfwKey key) => key switch
    {
        Brutal.GlfwApi.GlfwKey.A => Key.A,
        Brutal.GlfwApi.GlfwKey.B => Key.B,
        Brutal.GlfwApi.GlfwKey.C => Key.C,
        Brutal.GlfwApi.GlfwKey.D => Key.D,
        Brutal.GlfwApi.GlfwKey.E => Key.E,
        Brutal.GlfwApi.GlfwKey.F => Key.F,
        Brutal.GlfwApi.GlfwKey.G => Key.G,
        Brutal.GlfwApi.GlfwKey.H => Key.H,
        Brutal.GlfwApi.GlfwKey.I => Key.I,
        Brutal.GlfwApi.GlfwKey.J => Key.J,
        Brutal.GlfwApi.GlfwKey.K => Key.K,
        Brutal.GlfwApi.GlfwKey.L => Key.L,
        Brutal.GlfwApi.GlfwKey.M => Key.M,
        Brutal.GlfwApi.GlfwKey.N => Key.N,
        Brutal.GlfwApi.GlfwKey.O => Key.O,
        Brutal.GlfwApi.GlfwKey.P => Key.P,
        Brutal.GlfwApi.GlfwKey.Q => Key.Q,
        Brutal.GlfwApi.GlfwKey.R => Key.R,
        Brutal.GlfwApi.GlfwKey.S => Key.S,
        Brutal.GlfwApi.GlfwKey.T => Key.T,
        Brutal.GlfwApi.GlfwKey.U => Key.U,
        Brutal.GlfwApi.GlfwKey.V => Key.V,
        Brutal.GlfwApi.GlfwKey.W => Key.W,
        Brutal.GlfwApi.GlfwKey.X => Key.X,
        Brutal.GlfwApi.GlfwKey.Y => Key.Y,
        Brutal.GlfwApi.GlfwKey.Z => Key.Z,
        Brutal.GlfwApi.GlfwKey.Number0 => Key.Number0,
        Brutal.GlfwApi.GlfwKey.Number1 => Key.Number1,
        Brutal.GlfwApi.GlfwKey.Number2 => Key.Number2,
        Brutal.GlfwApi.GlfwKey.Number3 => Key.Number3,
        Brutal.GlfwApi.GlfwKey.Number4 => Key.Number4,
        Brutal.GlfwApi.GlfwKey.Number5 => Key.Number5,
        Brutal.GlfwApi.GlfwKey.Number6 => Key.Number6,
        Brutal.GlfwApi.GlfwKey.Number7 => Key.Number7,
        Brutal.GlfwApi.GlfwKey.Number8 => Key.Number8,
        Brutal.GlfwApi.GlfwKey.Number9 => Key.Number9,
        Brutal.GlfwApi.GlfwKey.Escape => Key.Escape,
        Brutal.GlfwApi.GlfwKey.Enter => Key.Enter,
        Brutal.GlfwApi.GlfwKey.Tab => Key.Tab,
        Brutal.GlfwApi.GlfwKey.Backspace => Key.Backspace,
        Brutal.GlfwApi.GlfwKey.Delete => Key.Delete,
        Brutal.GlfwApi.GlfwKey.Insert => Key.Insert,
        Brutal.GlfwApi.GlfwKey.Home => Key.Home,
        Brutal.GlfwApi.GlfwKey.End => Key.End,
        Brutal.GlfwApi.GlfwKey.PageUp => Key.PageUp,
        Brutal.GlfwApi.GlfwKey.PageDown => Key.PageDown,
        Brutal.GlfwApi.GlfwKey.Space => Key.Space,
        Brutal.GlfwApi.GlfwKey.Minus => Key.Minus,
        Brutal.GlfwApi.GlfwKey.Equal => Key.Equal,
        Brutal.GlfwApi.GlfwKey.GraveAccent => Key.GraveAccent,
        Brutal.GlfwApi.GlfwKey.LeftBracket => Key.LeftBracket,
        Brutal.GlfwApi.GlfwKey.RightBracket => Key.RightBracket,
        Brutal.GlfwApi.GlfwKey.LeftShift => Key.LeftShift,
        Brutal.GlfwApi.GlfwKey.RightShift => Key.RightShift,
        Brutal.GlfwApi.GlfwKey.Left => Key.Left,
        Brutal.GlfwApi.GlfwKey.Right => Key.Right,
        Brutal.GlfwApi.GlfwKey.Up => Key.Up,
        Brutal.GlfwApi.GlfwKey.Down => Key.Down,
        Brutal.GlfwApi.GlfwKey.F1 => Key.F1,
        Brutal.GlfwApi.GlfwKey.F2 => Key.F2,
        Brutal.GlfwApi.GlfwKey.F3 => Key.F3,
        Brutal.GlfwApi.GlfwKey.F4 => Key.F4,
        Brutal.GlfwApi.GlfwKey.F5 => Key.F5,
        Brutal.GlfwApi.GlfwKey.F6 => Key.F6,
        Brutal.GlfwApi.GlfwKey.F7 => Key.F7,
        Brutal.GlfwApi.GlfwKey.F8 => Key.F8,
        Brutal.GlfwApi.GlfwKey.F9 => Key.F9,
        Brutal.GlfwApi.GlfwKey.F10 => Key.F10,
        Brutal.GlfwApi.GlfwKey.F11 => Key.F11,
        Brutal.GlfwApi.GlfwKey.F12 => Key.F12,
        _ => Key.A, // unmapped: callers only ask about keys in the enum
    };
}
