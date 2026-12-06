
using AmoyFeels;
namespace AmoyFeels.UI;

/// <summary>
/// A push button — one focus slot. Activates on the accept edge while focused (gamepad A,
/// Enter, Space — or whatever <c>ui_accept</c> is bound to) or on a mouse click while
/// hovered. Consumes the accept edge when it fires (<see cref="UiContext.AcceptConsumed"/>).
/// </summary>
public sealed class UiButton
{
    /// <summary>Button caption.</summary>
    public string Text = "";

    /// <summary>World position of the button's top-left corner (Y-up).</summary>
    public float2 Position;

    /// <summary>World-space size.</summary>
    public float2 Size;

    /// <summary>Fired once per activation (accept edge or hover + mouse click).</summary>
    public event Action? OnActivated;

    int _slot;
    long _slotFrame;

    public UiButton(string text, float2 position, float2 size)
    {
        Text = text;
        Position = position;
        Size = size;
    }

    /// <summary>
    /// Makes the button a toggle: every activation flips the bound value, and the value
    /// notifies its own listeners — the button needs no refresh code.
    /// </summary>
    public IDisposable BindToggle(Value<bool> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Action flip = () => value.Current = !value.Current;
        OnActivated += flip;
        return new EventSubscription(() => OnActivated -= flip);
    }

    /// <summary>
    /// Binds the caption to a <see cref="Value{T}"/>: pulls the current text once, then
    /// updates itself on every change.
    /// </summary>
    public IDisposable BindText(Value<string> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Text = value.Current;
        return value.Changed(v => Text = v);
    }

    sealed class EventSubscription(Action onDispose) : IDisposable
    {
        bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            onDispose();
        }
    }

    /// <summary>Processes input for this frame: fires <see cref="OnActivated"/> when activated.</summary>
    public void Update(UiContext ui)
    {
        var slot = Slot(ui);
        var hovered = ui.HoveredSlot == slot;
        if (!ui.AcceptPressed(slot) && !(hovered && ui.MouseClicked))
            return;
        ui.AcceptConsumed = true;
        OnActivated?.Invoke();
    }

    /// <summary>Draws the button. Returns true when the mouse is hovering it.</summary>
    public bool Draw(UiContext ui)
    {
        var slot = Slot(ui);
        var focused = ui.IsFocused(slot);
        var hovered = ui.HoveredSlot == slot;

        // Focused buttons fill brighter; hovered-but-not-focused still lights up.
        var fill = focused || hovered ? ui.Theme.ButtonFocusColor : ui.Theme.ButtonColor;
        ui.DrawBox(Position, Size, fill, focused ? ui.Theme.FocusColor : ui.Theme.PanelBorderColor);

        var textSize = ui.MeasureText(Text, Size.X - ui.Theme.Padding * 2f);
        var textPos = new float2(
            Position.X + (Size.X - textSize.X) * 0.5f,
            Position.Y - (Size.Y - textSize.Y) * 0.5f);
        ui.DrawText(Text, textPos, ui.Theme.TextColor, Size.X - ui.Theme.Padding * 2f);
        return hovered;
    }

    int Slot(UiContext ui)
    {
        if (_slotFrame != ui.Frame)
        {
            _slot = ui.EnsureSlot(Position, Size);
            _slotFrame = ui.Frame;
        }
        return _slot;
    }
}
