namespace AmoyFeels;

/// <summary>
/// A color in the surface vocabulary — the way customer code names a color
/// (never <c>float4</c> in a color role). Four floats 0..1 (red, green, blue,
/// alpha), hex parsing and an honest <c>#RRGGBBAA</c> string form.
/// </summary>
/// <remarks>
/// THE NAMING LAW (see docs/customer/ARCHITECTURE.md): <c>float2/float3/float4</c>
/// are math (lowercase names — the deliberate math-notation exception, HLSL and
/// Unity.Mathematics heritage); <see cref="Color"/> is color. Only three presets
/// ship (White, Black, Transparent) — games keep their own palettes game-side.
/// The implicit conversions to/from <c>float4</c> mean every existing
/// <c>float4</c> color parameter accepts a <see cref="Color"/> with zero churn.
/// </remarks>
public struct Color : IEquatable<Color>
{
    /// <summary>Red, 0..1.</summary>
    public float R;

    /// <summary>Green, 0..1.</summary>
    public float G;

    /// <summary>Blue, 0..1.</summary>
    public float B;

    /// <summary>Alpha, 0..1.</summary>
    public float A;

    /// <summary>Creates a color from floats 0..1 (alpha defaults to opaque).</summary>
    public Color(float r, float g, float b, float a = 1f)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// <summary>Opaque white (1, 1, 1, 1).</summary>
    public static Color White => new(1f, 1f, 1f);

    /// <summary>Opaque black (0, 0, 0, 1).</summary>
    public static Color Black => new(0f, 0f, 0f);

    /// <summary>Fully transparent (0, 0, 0, 0).</summary>
    public static Color Transparent => new(0f, 0f, 0f, 0f);

    /// <summary>
    /// Parses <c>#RRGGBB</c> (alpha 1) or <c>#RRGGBBAA</c> (leading '#' optional,
    /// case-insensitive). Throws <see cref="FormatException"/> on anything else.
    /// </summary>
    public static Color FromHex(string hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hex);
        var s = hex.StartsWith('#') ? hex[1..] : hex;
        if (s.Length is not (6 or 8))
            throw new FormatException($"'{hex}' is not #RRGGBB or #RRGGBBAA.");
        byte ByteAt(int i) => Convert.ToByte(s.Substring(i, 2), 16);
        float C(int i) => ByteAt(i) / 255f;
        return s.Length == 6
            ? new Color(C(0), C(2), C(4))
            : new Color(C(0), C(2), C(4), C(6));
    }

    /// <summary>The color as <c>#RRGGBBAA</c> (rounds to the nearest 8-bit value).</summary>
    public override string ToString()
    {
        static byte B8(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        return $"#{B8(R):X2}{B8(G):X2}{B8(B):X2}{B8(A):X2}";
    }

    /// <summary>Value equality.</summary>
    public bool Equals(Color other) => R == other.R && G == other.G && B == other.B && A == other.A;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Color c && Equals(c);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(R, G, B, A);

    /// <summary>Value equality.</summary>
    public static bool operator ==(Color left, Color right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(Color left, Color right) => !left.Equals(right);

    /// <summary>Color as raw math components (R,G,B,A map to X,Y,Z,W).</summary>
    public static implicit operator float4(Color c) => new(c.R, c.G, c.B, c.A);

    /// <summary>Raw math components as a color (X,Y,Z,W map to R,G,B,A).</summary>
    public static implicit operator Color(float4 v) => new(v.X, v.Y, v.Z, v.W);
}
