using AmoyFeels.Numerics;

namespace AmoyFeels.Pathfinding;

/// <summary>
/// One moving agent in a <see cref="Crowd"/>. Positions and velocities are Y-UP world units.
/// The caller drives <see cref="PreferredVelocity"/> every frame (typically toward the next
/// waypoint of an A* path — see <see cref="PathSmoother"/>, or via <see cref="Pathfinder"/>);
/// <see cref="Crowd.Update"/> picks a collision-avoiding <see cref="Velocity"/> near it and
/// integrates <see cref="Position"/>.
/// </summary>
public sealed class CrowdAgent
{
    /// <summary>World position (Y-UP). Written by <see cref="Crowd.Update"/>.</summary>
    public float2 Position;

    /// <summary>Where the agent WANTS to go this frame (direction × desired speed). Caller-owned.</summary>
    public float2 PreferredVelocity;

    /// <summary>The velocity the crowd actually picked (≤ <see cref="MaxSpeed"/>). Written by <see cref="Crowd.Update"/>.</summary>
    public float2 Velocity;

    /// <summary>Body radius in world units — neighbors closer than the sum of radii are avoided.</summary>
    public float Radius;

    /// <summary>Speed cap in world units per second.</summary>
    public float MaxSpeed;

    /// <summary>Disabled agents neither move nor act as obstacles (excluded from every query).</summary>
    public bool Enabled = true;

    internal CrowdAgent(float2 position, float radius, float maxSpeed)
    {
        Position = position;
        Radius = radius;
        MaxSpeed = maxSpeed;
    }
}
