using AmoyFeels.Input;
using AmoyFeels.Numerics;

namespace AmoyFeels.UI;

/// <summary>
/// A vertical navigable list — ONE FOCUS SLOT PER ROW (that is the wiring model: rows
/// participate in <see cref="FocusGraph"/> like separate buttons, so up/down navigates
/// rows with the graph's usual wrap-around and mixed menus work naturally).
/// <see cref="SelectedIndex"/> follows the focused or hovered row. Accept (or a mouse
/// click on a row) fires <see cref="OnActivated"/> with the row index and consumes the
/// accept edge.
/// </summary>
public sealed class UiList
{
    /// <summary>Row captions.</summary>
    public string[] Items = [];

    /// <summary>Index of the highlighted row (follows focus/hover; settable).</summary>
    public int SelectedIndex;

    /// <summary>World position of ROW 0's top-left corner (rows descend, Y-up).</summary>
    public float2 Position;

    /// <summary>World-space size of one row.</summary>
    public float2 ItemSize;

    /// <summary>Fired on activation with the activated row's index.</summary>
    public event Action<int>? OnActivated;

    long _rowsFrame;
    int _rowsBase = -1;

    public UiList(string[] items, float2 position, float2 itemSize)
    {
        Items = items;
        Position = position;
        ItemSize = itemSize;
    }

    /// <summary>Processes input for this frame: selection follows focus/hover, accept/click activates.</summary>
    public void Update(UiContext ui)
    {
        var baseSlot = RegisterRows(ui);
        for (var i = 0; i < Items.Length; i++)
        {
            var slot = baseSlot + i;
            var focused = ui.IsFocused(slot);
            var hovered = ui.HoveredSlot == slot;
            if (focused || hovered)
                SelectedIndex = i;
            if ((focused && ui.AcceptPressed(slot)) || (hovered && ui.MouseClicked))
            {
                ui.AcceptConsumed = true;
                SelectedIndex = i;
                OnActivated?.Invoke(i);
            }
        }
    }

    /// <summary>Draws the rows; the selected row gets the theme's focus bar.</summary>
    public void Draw(UiContext ui)
    {
        var baseSlot = RegisterRows(ui);
        for (var i = 0; i < Items.Length; i++)
        {
            var slot = baseSlot + i;
            var rowPos = RowPos(i);
            var focused = ui.IsFocused(slot);
            var hovered = ui.HoveredSlot == slot;
            var selected = i == SelectedIndex;

            if (selected || hovered)
            {
                var bar = ui.Theme.FocusColor;
                var alpha = focused ? 0.55f : 0.30f;
                ui.DrawQuad(rowPos, ItemSize, new float4(bar.X, bar.Y, bar.Z, alpha));
            }

            var pad = ui.Theme.Padding * 0.5f;
            ui.DrawText(Items[i], new float2(rowPos.X + pad, rowPos.Y - pad),
                ui.Theme.TextColor, ItemSize.X - pad * 2f);
        }
    }

    float2 RowPos(int i) => new(Position.X, Position.Y - i * ItemSize.Y);

    int RegisterRows(UiContext ui)
    {
        if (_rowsFrame != ui.Frame)
        {
            _rowsFrame = ui.Frame;
            if (Items.Length == 0)
            {
                _rowsBase = -1;
            }
            else
            {
                _rowsBase = ui.EnsureSlot(RowPos(0), ItemSize);
                for (var i = 1; i < Items.Length; i++)
                    ui.EnsureSlot(RowPos(i), ItemSize);
            }
        }
        return _rowsBase;
    }
}
