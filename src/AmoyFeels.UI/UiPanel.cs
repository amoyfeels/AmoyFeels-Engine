using AmoyFeels.Numerics;

namespace AmoyFeels.UI;

/// <summary>A non-interactive panel: filled rectangle with a border. Not a focus slot.</summary>
public sealed class UiPanel
{
    /// <summary>World position of the panel's top-left corner (Y-up).</summary>
    public float2 Position;

    /// <summary>World-space size.</summary>
    public float2 Size;

    public UiPanel(float2 position, float2 size)
    {
        Position = position;
        Size = size;
    }

    /// <summary>Draws the panel with the theme's panel colours.</summary>
    public void Draw(UiContext ui) => ui.DrawPanel(Position, Size, focused: false);
}
