using AmoyFeels.Numerics;

namespace AmoyFeels.UI;

/// <summary>
/// Colours and spacing for player-facing UI. Values are straight-alpha RGBA (0..1);
/// <see cref="Padding"/> and <see cref="Spacing"/> are WORLD UNITS — scale them to your
/// camera (e.g. smaller values for a pixel-art virtual resolution).
/// </summary>
public struct UiTheme
{
    /// <summary>Panel/dialogue-box fill.</summary>
    public float4 PanelColor;

    /// <summary>Panel border when not focused.</summary>
    public float4 PanelBorderColor;

    /// <summary>Default text colour.</summary>
    public float4 TextColor;

    /// <summary>Highlight for the focused widget (border/selection bar).</summary>
    public float4 FocusColor;

    /// <summary>Button fill when not focused.</summary>
    public float4 ButtonColor;

    /// <summary>Button fill when focused.</summary>
    public float4 ButtonFocusColor;

    /// <summary>Inner padding for text inside widgets (world units).</summary>
    public float Padding;

    /// <summary>Gap between widgets (world units).</summary>
    public float Spacing;

    /// <summary>A dark, readable default suitable for both hi-res and pixel-art scenes.</summary>
    public static UiTheme Default() => new()
    {
        PanelColor = new float4(0.10f, 0.11f, 0.14f, 0.92f),
        PanelBorderColor = new float4(0.35f, 0.38f, 0.45f, 1f),
        TextColor = new float4(0.92f, 0.93f, 0.95f, 1f),
        FocusColor = new float4(1.00f, 0.78f, 0.20f, 1f),
        ButtonColor = new float4(0.18f, 0.20f, 0.26f, 1f),
        ButtonFocusColor = new float4(0.30f, 0.34f, 0.45f, 1f),
        Padding = 10f,
        Spacing = 6f,
    };
}
