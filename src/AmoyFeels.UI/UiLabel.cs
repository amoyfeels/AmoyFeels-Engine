using AmoyFeels.Numerics;

namespace AmoyFeels.UI;

/// <summary>Static text. Not a focus slot.</summary>
public sealed class UiLabel
{
    /// <summary>The text to draw (word-wrapped to <see cref="MaxWidth"/>).</summary>
    public string Text = "";

    /// <summary>World position of the text block's top-left corner (Y-up).</summary>
    public float2 Position;

    /// <summary>Wrap width in world units (0 or less = no wrapping).</summary>
    public float MaxWidth;

    /// <summary>Text colour; null uses <see cref="UiTheme.TextColor"/>.</summary>
    public float4? Color;

    public UiLabel(string text, float2 position, float maxWidth = 0f)
    {
        Text = text;
        Position = position;
        MaxWidth = maxWidth;
    }

    /// <summary>Draws the label.</summary>
    public void Draw(UiContext ui) => ui.DrawText(Text, Position, Color ?? ui.Theme.TextColor, MaxWidth);
}
