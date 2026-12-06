using AmoyFeels.Numerics;

namespace AmoyFeels.Feel;

/// <summary>
/// Screen shake using the standard "trauma" model (Jonas Meyer / Vlambeer-style):
/// add trauma on impacts, shake amplitude is <c>Trauma²</c> (smooth ramp-up and falloff),
/// and trauma decays exponentially. The offset/rotation are deterministic functions of
/// (Trauma, elapsed time) — layered sines with fixed phases, no <see cref="Random"/> — so
/// replays and tests reproduce exactly.
///
/// Usage: call <see cref="AddTrauma"/> on hits, <see cref="Update"/> once per frame with the
/// frame delta, then offset the camera by <see cref="Offset"/> (world units) and add
/// <see cref="Rotation"/> (radians) around the view centre. Both are already scaled by the
/// current trauma — apply them directly.
/// </summary>
public sealed class ScreenShake
{
    private readonly float _decayPerSecond;
    private readonly float _frequency;
    private float _elapsed;

    /// <summary>Creates a shake generator.</summary>
    /// <param name="decayPerSecond">Exponential decay rate of trauma (1.6 ≈ a punchy hit fades in ~2s).</param>
    /// <param name="frequency">Base oscillation frequency in Hz.</param>
    public ScreenShake(float decayPerSecond = 1.6f, float frequency = 24f)
    {
        if (decayPerSecond <= 0 || float.IsNaN(decayPerSecond))
            throw new ArgumentOutOfRangeException(nameof(decayPerSecond), decayPerSecond, "Decay must be > 0.");
        if (frequency <= 0 || float.IsNaN(frequency))
            throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Frequency must be > 0.");

        _decayPerSecond = decayPerSecond;
        _frequency = frequency;
    }

    /// <summary>Current trauma in [0,1]. Squared to get shake amplitude.</summary>
    public float Trauma { get; private set; }

    /// <summary>Maximum offset (world units) at Trauma = 1. Default 1.</summary>
    public float Magnitude = 1f;

    /// <summary>Maximum rotation (radians) at Trauma = 1. Default 0.05 (≈ 3°).</summary>
    public float MaxRotation = 0.05f;

    /// <summary>Current shake offset in world units (already scaled by Trauma²). Apply to the camera.</summary>
    public float2 Offset => new(
        Noise(_elapsed, 1.7f) * Magnitude * Trauma * Trauma,
        Noise(_elapsed, 9.2f) * Magnitude * Trauma * Trauma);

    /// <summary>Current shake rotation in radians (already scaled by Trauma²). Apply around the view centre.</summary>
    public float Rotation => Noise(_elapsed, 4.1f) * MaxRotation * Trauma * Trauma;

    /// <summary>Adds trauma (0..1 scale), clamped so <see cref="Trauma"/> never exceeds 1.</summary>
    public void AddTrauma(float amount)
    {
        if (amount < 0 || float.IsNaN(amount))
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Trauma amount must be >= 0.");

        Trauma = MathF.Min(1f, Trauma + amount);
    }

    /// <summary>
    /// Advances time by <paramref name="delta"/> and decays trauma exponentially
    /// (<c>trauma · e^(−decay·dt)</c>). Returns true while the shake is still active.
    /// </summary>
    public bool Update(float delta)
    {
        if (delta < 0)
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Delta must be >= 0.");

        _elapsed += delta;
        Trauma *= MathF.Exp(-_decayPerSecond * delta);
        if (Trauma < 1e-4f)
            Trauma = 0f;

        return Trauma > 0f;
    }

    /// <summary>Resets trauma and elapsed time to zero.</summary>
    public void Reset()
    {
        Trauma = 0f;
        _elapsed = 0f;
    }

    // Deterministic pseudo-noise in [-1, 1]: two layered sines at incommensurate
    // frequencies with a seed-shifted phase. No RNG, so (Trauma, elapsed) fully
    // determines the output.
    private float Noise(float t, float seed) =>
        MathF.Sin(t * _frequency * MathF.Tau + seed) * 0.63f +
        MathF.Sin(t * _frequency * 2.7f * MathF.Tau * 0.5f + seed * 1.7f) * 0.37f;
}
