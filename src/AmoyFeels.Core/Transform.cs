using AmoyFeels.Numerics;
using floatQuat = Brutal.Numerics.floatQuat;

namespace AmoyFeels;

/// <summary>
/// TRS transform. <see cref="Rotation" /> is a quaternion (x, y, z, w); identity is
/// (0, 0, 0, 1). Scale defaults to zero like any struct — set it to (1, 1, 1) for
/// unscaled objects.
/// </summary>
public struct Transform
{
    public float3 Position;

    /// <summary>Quaternion rotation, components (x, y, z, w).</summary>
    public float4 Rotation;

    public float3 Scale;

    /// <summary>
    /// Local-to-world matrix: scale, then rotate, then translate. Row-vector
    /// convention, matching Brutal.Numerics (v' = v * M).
    /// </summary>
    public float4x4 LocalToWorld()
    {
        // ENGINE SEAM: the quaternion type is Brutal plumbing — converted at this call.
        float4x4 rotation = Brutal.Numerics.float4x4.CreateFromQuaternion(
            new floatQuat(Rotation.X, Rotation.Y, Rotation.Z, Rotation.W));
        return float4x4.CreateScale(Scale) * rotation * float4x4.CreateTranslation(Position);
    }
}
