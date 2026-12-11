
using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Smoothly drives an <see cref="OrthoCamera2D"/> after a target — the standard
/// follow camera: exponential smoothing with an optional deadzone and look-ahead.
///
/// Smoothing is the frame-rate-independent form <c>pos += (goal − pos) · (1 − e^(−λ·dt))</c>
/// (λ = <see cref="FollowSmoothness"/>): composing steps over the same total time gives the
/// same result as one big step (the residual multiplies by e^(−λ·dt) each step), so the feel
/// never changes with frame rate.
///
/// Deadzone semantics: while the target stays inside <see cref="Deadzone"/> (half-extents,
/// world units, per axis) relative to the camera, the camera ignores it; once it leaves,
/// the camera re-centres on the target. Look-ahead: <see cref="LookAhead"/> is a lead time
/// in seconds per axis — the goal is offset by <c>targetVelocity · LookAhead</c>.
///
/// When <see cref="OrthoCamera2D.PixelPerfect"/> is set, the final camera position is
/// rounded to whole world pixels so pixel art never rests between pixels.
/// </summary>
public sealed class CameraFollow2D
{
    private float2 _goal;

    /// <summary>Creates a follow driver for the given camera (not owned; call <see cref="Update"/> per frame).</summary>
    public CameraFollow2D(OrthoCamera2D camera)
    {
        Camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _goal = camera.Position;
    }

    /// <summary>The camera being driven.</summary>
    public OrthoCamera2D Camera { get; }

    /// <summary>World position the camera follows (Y-up).</summary>
    public float2 Target;

    /// <summary>Exponential smoothing rate λ in 1/seconds. Higher = snappier (8 ≈ snappy, 3 ≈ floaty).</summary>
    public float FollowSmoothness = 8f;

    /// <summary>Deadzone half-extents in world units; target motion inside it is ignored. (0,0) = always track.</summary>
    public float2 Deadzone;

    /// <summary>Lead time in seconds per axis: the goal is offset by targetVelocity × LookAhead. (0,0) = off.</summary>
    public float2 LookAhead;

    /// <summary>
    /// True when the camera has effectively caught up to its goal (within 0.01 world units
    /// per axis) as of the last <see cref="Update"/>. False before the first update.
    /// </summary>
    public bool IsSettled { get; private set; }

    private float2 _smoothPos;
    private bool _hasSmoothPos;

    /// <summary>Advances the camera by one delta. Negative deltas throw.</summary>
    /// <param name="delta">Seconds since the last call (from any clock).</param>
    /// <param name="targetVelocity">Target velocity in world units/second, for look-ahead.</param>
    public void Update(float delta, float2 targetVelocity = default)
    {
        if (delta < 0)
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Delta must be >= 0.");

        var current = _hasSmoothPos ? _smoothPos : Camera.Position;
        var next = ComputeFollow(
            current, Target, delta, FollowSmoothness, Deadzone, LookAhead, targetVelocity);

        _smoothPos = next;
        _hasSmoothPos = true;
        _goal = ComputeGoal(current, Target, Deadzone, LookAhead, targetVelocity);
        Camera.Position = Camera.PixelPerfect
            ? new float2(MathF.Round(next.X), MathF.Round(next.Y))
            : next;
        IsSettled = MathF.Abs(_goal.X - next.X) <= 0.01f && MathF.Abs(_goal.Y - next.Y) <= 0.01f;
    }

    /// <summary>Places the camera exactly on <see cref="Target"/> (no smoothing).</summary>
    public void SnapToTarget()
    {
        _smoothPos = Target;
        _hasSmoothPos = true;
        Camera.Position = Target;
        _goal = Target;
        IsSettled = true;
    }

    /// <summary>
    /// The pure follow step — exposed as the testable seam (the smoke verifies the math
    /// headlessly through this). Same semantics as <see cref="Update"/> minus the camera
    /// write and pixel snapping.
    /// </summary>
    public static float2 ComputeFollow(
        float2 current,
        float2 target,
        float delta,
        float followSmoothness,
        float2 deadzone,
        float2 lookAhead = default,
        float2 targetVelocity = default)
    {
        if (delta < 0)
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Delta must be >= 0.");
        if (followSmoothness <= 0 || float.IsNaN(followSmoothness))
            throw new ArgumentOutOfRangeException(nameof(followSmoothness), followSmoothness, "FollowSmoothness must be > 0.");
        if (delta == 0)
            return current;

        var goal = ComputeGoal(current, target, deadzone, lookAhead, targetVelocity);
        var blend = 1f - MathF.Exp(-followSmoothness * delta);
        return new float2(
            current.X + (goal.X - current.X) * blend,
            current.Y + (goal.Y - current.Y) * blend);
    }

    /// <summary>The goal position the follow step smooths toward (deadzone + look-ahead applied).</summary>
    public static float2 ComputeGoal(
        float2 current,
        float2 target,
        float2 deadzone,
        float2 lookAhead = default,
        float2 targetVelocity = default)
    {
        var desired = new float2(
            target.X + targetVelocity.X * lookAhead.X,
            target.Y + targetVelocity.Y * lookAhead.Y);

        // Inside the deadzone (per axis): the camera ignores the target on that axis.
        return new float2(
            MathF.Abs(desired.X - current.X) <= deadzone.X ? current.X : desired.X,
            MathF.Abs(desired.Y - current.Y) <= deadzone.Y ? current.Y : desired.Y);
    }
}
