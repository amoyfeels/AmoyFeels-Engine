namespace AmoyFeels.Tween;

/// <summary>
/// Easing curves — the easings.net set (Penner-style) plus <see cref="Linear"/>:
/// Sine/Quad/Cubic/Quart/Quint/Expo/Circ/Back/Elastic/Bounce × In/Out/InOut.
/// </summary>
public enum EaseKind
{
    Linear,
    InSine, OutSine, InOutSine,
    InQuad, OutQuad, InOutQuad,
    InCubic, OutCubic, InOutCubic,
    InQuart, OutQuart, InOutQuart,
    InQuint, OutQuint, InOutQuint,
    InExpo, OutExpo, InOutExpo,
    InCirc, OutCirc, InOutCirc,
    InBack, OutBack, InOutBack,
    InElastic, OutElastic, InOutElastic,
    InBounce, OutBounce, InOutBounce,
}

/// <summary>
/// Curve evaluation. Formulas follow https://easings.net/ exactly (sine/pow/sqrt with the
/// standard constants: Back s = 1.70158, Elastic period 2π/3, Bounce n1 = 7.5625 / d1 = 2.75).
/// <paramref name="t"/> is clamped to [0, 1]; t ≤ 0 returns exactly 0 and t ≥ 1 exactly 1
/// (the published curves all have those endpoints; snapping avoids float drift at the ends).
/// Back and Elastic overshoot OUTSIDE [0, 1] in the middle of the curve — that is the point
/// of those curves (e.g. OutBack(0.5) ≈ 1.0877, InBack(0.5) ≈ −0.0877).
/// </summary>
public static class Ease
{
    const float BackS = 1.70158f;

    public static float Evaluate(EaseKind kind, float t)
    {
        if (t <= 0f)
            return 0f;
        if (t >= 1f)
            return 1f;

        switch (kind)
        {
            case EaseKind.Linear:
                return t;

            case EaseKind.InSine:
                return 1f - MathF.Cos(t * MathF.PI / 2f);
            case EaseKind.OutSine:
                return MathF.Sin(t * MathF.PI / 2f);
            case EaseKind.InOutSine:
                return -(MathF.Cos(MathF.PI * t) - 1f) / 2f;

            case EaseKind.InQuad:
                return t * t;
            case EaseKind.OutQuad:
            {
                var u = 1f - t;
                return 1f - u * u;
            }
            case EaseKind.InOutQuad:
                return t < 0.5f ? 2f * t * t : 1f - MathF.Pow(-2f * t + 2f, 2f) / 2f;

            case EaseKind.InCubic:
                return t * t * t;
            case EaseKind.OutCubic:
            {
                var u = 1f - t;
                return 1f - u * u * u;
            }
            case EaseKind.InOutCubic:
                return t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 3f) / 2f;

            case EaseKind.InQuart:
                return t * t * t * t;
            case EaseKind.OutQuart:
            {
                var u = 1f - t;
                return 1f - u * u * u * u;
            }
            case EaseKind.InOutQuart:
                return t < 0.5f ? 8f * t * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 4f) / 2f;

            case EaseKind.InQuint:
                return t * t * t * t * t;
            case EaseKind.OutQuint:
            {
                var u = 1f - t;
                return 1f - u * u * u * u * u;
            }
            case EaseKind.InOutQuint:
                return t < 0.5f ? 16f * t * t * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 5f) / 2f;

            case EaseKind.InExpo:
                return MathF.Pow(2f, 10f * t - 10f);
            case EaseKind.OutExpo:
                return 1f - MathF.Pow(2f, -10f * t);
            case EaseKind.InOutExpo:
                return t < 0.5f
                    ? MathF.Pow(2f, 20f * t - 10f) / 2f
                    : (2f - MathF.Pow(2f, -20f * t + 10f)) / 2f;

            case EaseKind.InCirc:
                return 1f - MathF.Sqrt(1f - t * t);
            case EaseKind.OutCirc:
                return MathF.Sqrt(1f - (t - 1f) * (t - 1f));
            case EaseKind.InOutCirc:
                return t < 0.5f
                    ? (1f - MathF.Sqrt(1f - (2f * t) * (2f * t))) / 2f
                    : (MathF.Sqrt(1f - (-2f * t + 2f) * (-2f * t + 2f)) + 1f) / 2f;

            case EaseKind.InBack:
            {
                var c3 = BackS + 1f;
                return c3 * t * t * t - BackS * t * t;
            }
            case EaseKind.OutBack:
            {
                var u = t - 1f;
                var c3 = BackS + 1f;
                return 1f + c3 * u * u * u + BackS * u * u;
            }
            case EaseKind.InOutBack:
            {
                var c2 = BackS * 1.525f;
                if (t < 0.5f)
                {
                    var u = 2f * t;
                    return u * u * ((c2 + 1f) * u - c2) / 2f;
                }
                else
                {
                    var u = 2f * t - 2f;
                    return (u * u * ((c2 + 1f) * u + c2) + 2f) / 2f;
                }
            }

            case EaseKind.InElastic:
                return -MathF.Pow(2f, 10f * t - 10f) * MathF.Sin((10f * t - 10.75f) * (2f * MathF.PI / 3f));
            case EaseKind.OutElastic:
                return MathF.Pow(2f, -10f * t) * MathF.Sin((10f * t - 0.75f) * (2f * MathF.PI / 3f)) + 1f;
            case EaseKind.InOutElastic:
                return t < 0.5f
                    ? -(MathF.Pow(2f, 20f * t - 10f) * MathF.Sin((20f * t - 11.125f) * (2f * MathF.PI / 3f))) / 2f
                    : MathF.Pow(2f, -20f * t + 10f) * MathF.Sin((20f * t - 11.125f) * (2f * MathF.PI / 3f)) / 2f + 1f;

            case EaseKind.InBounce:
                return 1f - OutBounce(1f - t);
            case EaseKind.OutBounce:
                return OutBounce(t);
            case EaseKind.InOutBounce:
                return t < 0.5f
                    ? (1f - OutBounce(1f - 2f * t)) / 2f
                    : (1f + OutBounce(2f * t - 1f)) / 2f;

            default:
                return t;
        }
    }

    private static float OutBounce(float t)
    {
        const float n1 = 7.5625f;
        const float d1 = 2.75f;

        if (t < 1f / d1)
            return n1 * t * t;
        if (t < 2f / d1)
        {
            t -= 1.5f / d1;
            return n1 * t * t + 0.75f;
        }
        if (t < 2.5f / d1)
        {
            t -= 2.25f / d1;
            return n1 * t * t + 0.9375f;
        }
        t -= 2.625f / d1;
        return n1 * t * t + 0.984375f;
    }
}
