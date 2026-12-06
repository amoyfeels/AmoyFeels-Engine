using AmoyFeels.Numerics;

namespace AmoyFeels.Tween;

/// <summary>Small interpolation helpers used by tween callers.</summary>
public static class TweenMath
{
    /// <summary>Linear interpolation; <paramref name="t"/> is not clamped.</summary>
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    /// <summary>Component-wise linear interpolation; <paramref name="t"/> is not clamped.</summary>
    public static float2 Lerp(float2 a, float2 b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    /// <summary>Component-wise linear interpolation; <paramref name="t"/> is not clamped.</summary>
    public static float3 Lerp(float3 a, float3 b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

    /// <summary>Component-wise linear interpolation; <paramref name="t"/> is not clamped.</summary>
    public static float4 Lerp(float4 a, float4 b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t);

    /// <summary>
    /// Linearly maps <paramref name="v"/> from range [a0, a1] into [b0, b1]. No clamping —
    /// values outside the input range extrapolate. Equal input endpoints throw.
    /// </summary>
    public static float Remap(float v, float a0, float a1, float b0, float b1)
    {
        if (a0 == a1)
            throw new ArgumentException("Input range endpoints must differ.", nameof(a1));
        return b0 + (v - a0) * (b1 - b0) / (a1 - a0);
    }
}
