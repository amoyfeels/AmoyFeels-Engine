using System.Globalization;

namespace AmoyFeels.GameLink;

/// <summary>
/// Invariant-culture formatting and parsing for inspector values and verb output.
/// Lesson #10 (recorded in engine/ARCHITECTURE.md): agent-parsed strings must never
/// leak the host locale — "0.5", never "0,5". Everything the link emits goes through
/// here.
/// </summary>
public static class FieldText
{
    public static string Float(float v) => v.ToString(CultureInfo.InvariantCulture);

    public static string Int(long v) => v.ToString(CultureInfo.InvariantCulture);

    public static string Bool(bool v) => v ? "true" : "false";

    public static string Vec2(float x, float y) =>
        string.Create(CultureInfo.InvariantCulture, $"{x},{y}");

    public static bool TryFloat(string? s, out float v) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    public static bool TryInt(string? s, out long v) =>
        long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

    /// <summary>Parses "x,y" (invariant, separator is a literal comma).</summary>
    public static bool TryVec2(string? s, out float x, out float y)
    {
        x = 0;
        y = 0;
        var parts = (s ?? string.Empty).Split(',');
        return parts.Length == 2
            && TryFloat(parts[0].Trim(), out x)
            && TryFloat(parts[1].Trim(), out y);
    }
}
