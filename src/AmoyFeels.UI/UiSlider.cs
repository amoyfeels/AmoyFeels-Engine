
using AmoyFeels;
namespace AmoyFeels.UI;

/// <summary>
/// A horizontal slider — one focus slot. While focused it claims the left/right edges
/// (dpad/stick/arrows or <c>ui_left</c>/<c>ui_right</c>) to adjust <see cref="Value"/> by
/// <see cref="Step"/>, setting <see cref="UiContext.HorizontalConsumed"/> so focus does
/// not slide off the widget. Dragging the mouse across the track sets the value directly.
/// </summary>
public sealed class UiSlider
{
    /// <summary>World position of the slider's top-left corner (Y-up).</summary>
    public float2 Position;

    /// <summary>World-space size (the track spans the full width).</summary>
    public float2 Size;

    /// <summary>Current value, clamped to [<see cref="Min"/>, <see cref="Max"/>]; setting a NEW value fires <see cref="OnValueChanged"/>.</summary>
    float _value;
    public float Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Min, Max);
            if (clamped == _value)
                return;
            _value = clamped;
            OnValueChanged?.Invoke(clamped);
        }
    }

    /// <summary>Fired when <see cref="Value"/> changes — equal writes never fire it.</summary>
    public Action<float>? OnValueChanged;

    /// <summary>Inclusive lower bound.</summary>
    public float Min;

    /// <summary>Inclusive upper bound.</summary>
    public float Max;

    /// <summary>Increment used by left/right; mouse input snaps to the same grid.</summary>
    public float Step = 1f;

    int _slot;
    long _slotFrame;

    public UiSlider(float2 position, float2 size, float min, float max, float step, float initial)
    {
        Position = position;
        Size = size;
        Min = min;
        Max = max;
        Step = step;
        Value = Math.Clamp(initial, min, max);
    }

    /// <summary>
    /// Two-way binding to a <see cref="Value{T}"/>: slider edits write to the value and
    /// value changes move the slider — the equal-value rule stops any loop by itself.
    /// The value's current state is pulled into the slider at bind time (the bound value
    /// wins, matching <see cref="UiLabel.BindText"/>), clamped to the slider's range.</summary>
    public IDisposable BindValue(Value<float> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value.Current;
        Action<float> push = v => value.Current = v;
        OnValueChanged += push;
        var pull = value.Changed(v => Value = v);
        return new EventSubscription(() =>
        {
            OnValueChanged -= push;
            pull.Dispose();
        });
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

    /// <summary>Processes input for this frame: left/right steps, mouse drag snaps.</summary>
    public void Update(UiContext ui)
    {
        var slot = Slot(ui);
        if (ui.IsFocused(slot))
        {
            if (ui.LeftEdge && !ui.HorizontalConsumed)
            {
                Value = Math.Clamp(Value - Step, Min, Max);
                ui.HorizontalConsumed = true;
            }
            if (ui.RightEdge && !ui.HorizontalConsumed)
            {
                Value = Math.Clamp(Value + Step, Min, Max);
                ui.HorizontalConsumed = true;
            }
        }

        if (ui.MouseDown && ui.MouseInside(Position, Size))
        {
            var t = Math.Clamp((ui.MouseWorld.X - Position.X) / Size.X, 0f, 1f);
            var raw = Min + t * (Max - Min);
            Value = Math.Clamp(Snap(raw), Min, Max);
        }
    }

    /// <summary>Draws the track and knob. Returns true when the mouse is hovering it.</summary>
    public bool Draw(UiContext ui)
    {
        var slot = Slot(ui);
        var focused = ui.IsFocused(slot);
        var hovered = ui.HoveredSlot == slot;

        // Track: full width, a slim bar centred vertically.
        var trackHeight = MathF.Max(2f, Size.Y * 0.3f);
        var trackPos = new float2(Position.X, Position.Y - (Size.Y - trackHeight) * 0.5f);
        ui.DrawBox(trackPos, new float2(Size.X, trackHeight), ui.Theme.PanelColor,
            focused ? ui.Theme.FocusColor : ui.Theme.PanelBorderColor);

        // Knob: square-ish, travels the track's inner width.
        var t = Max > Min ? Math.Clamp((Value - Min) / (Max - Min), 0f, 1f) : 0f;
        var knobSize = MathF.Min(Size.Y, MathF.Max(4f, trackHeight * 2f));
        var knobX = Position.X + t * (Size.X - knobSize);
        var knobPos = new float2(knobX, Position.Y - (Size.Y - knobSize) * 0.5f);
        ui.DrawBox(knobPos, new float2(knobSize, knobSize),
            focused || hovered ? ui.Theme.ButtonFocusColor : ui.Theme.ButtonColor,
            focused ? ui.Theme.FocusColor : ui.Theme.PanelBorderColor);
        return hovered;
    }

    float Snap(float raw) => Step > 0 ? MathF.Round((raw - Min) / Step) * Step + Min : raw;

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
