namespace AmoyFeels.Pathfinding;

/// <summary>
/// Tuning knobs for <see cref="Crowd"/> local avoidance (velocity sampling). Pass
/// <c>default</c> to a <see cref="Crowd"/> constructor and <see cref="Default"/> is used.
/// </summary>
public struct AvoidanceParams
{
    /// <summary>
    /// Collision lookahead in seconds: candidate velocities are checked along the segment the
    /// agent would travel within this horizon (and neighbors' current velocities likewise).
    /// Larger = earlier, softer avoidance; smaller = later, twitchier.
    /// </summary>
    public float LookaheadSeconds;

    /// <summary>Penalty weight per unit² of clearance violation (neighbor closer than radii sum + margin).</summary>
    public float SeparationWeight;

    /// <summary>
    /// Comfort margin in world units added to the radii sum: avoidance engages this far BEFORE
    /// the bodies touch (without it a pure radii-sum rule reacts too late to separate a fast
    /// head-on approach). 0 = only physical overlap is penalised.
    /// </summary>
    public float ClearanceMargin;

    /// <summary>Penalty weight per unit² of deviation from the preferred velocity (path adherence).</summary>
    public float DeviationWeight;

    /// <summary>Flat penalty for candidates whose swept segment leaves the (eroded) navgrid.</summary>
    public float ObstacleWeight;

    /// <summary>Angular step of the candidate fan in degrees (0°, ±step, ±2·step, ±3·step).</summary>
    public float AngleStepDegrees;

    /// <summary>Speed multiplier of the slower candidate fan (the faster one is always 1.0).</summary>
    public float SlowSpeedFraction;

    /// <summary>Sane defaults: 1.25 s lookahead, fan ±60° in 20° steps, two speed tiers.</summary>
    public static AvoidanceParams Default => new()
    {
        LookaheadSeconds = 1.25f,
        SeparationWeight = 200f,
        ClearanceMargin = 0.5f,
        DeviationWeight = 1f,
        ObstacleWeight = 500f,
        AngleStepDegrees = 20f,
        SlowSpeedFraction = 0.6f,
    };

    /// <summary>Zero-valued fields (from <c>default</c>) are replaced by <see cref="Default"/>'s.</summary>
    public readonly AvoidanceParams Normalized()
    {
        var d = Default;
        return new AvoidanceParams
        {
            LookaheadSeconds = LookaheadSeconds > 0 ? LookaheadSeconds : d.LookaheadSeconds,
            SeparationWeight = SeparationWeight > 0 ? SeparationWeight : d.SeparationWeight,
            ClearanceMargin = ClearanceMargin > 0 ? ClearanceMargin : d.ClearanceMargin,
            DeviationWeight = DeviationWeight > 0 ? DeviationWeight : d.DeviationWeight,
            ObstacleWeight = ObstacleWeight > 0 ? ObstacleWeight : d.ObstacleWeight,
            AngleStepDegrees = AngleStepDegrees > 0 ? AngleStepDegrees : d.AngleStepDegrees,
            SlowSpeedFraction = SlowSpeedFraction > 0 ? SlowSpeedFraction : d.SlowSpeedFraction,
        };
    }
}
