using AmoyFeels.Numerics;

namespace AmoyFeels.Render;

/// <summary>
/// Camera matrices for the renderer. Conventions (matched pair, chosen for Vulkan):
/// right-handed view space looking down -Z, clip depth 0..1 (Vulkan's range), and a
/// Y flip baked into the projection so world-up maps to the top of the framebuffer
/// (Vulkan's NDC has Y pointing down). Matrices are row-vector style like
/// System.Numerics (v' = v * M), which the shaders consume as-is — GLSL reads the
/// uploaded bytes transposed and the two conventions cancel out.
/// </summary>
public sealed class Camera
{
    private const float FieldOfView = MathF.PI / 3;
    private const float NearPlane = 0.1f;
    private const float FarPlane = 100f;
    private static readonly float3 Up = new(0, 1, 0);

    public float3 Position;
    public float3 Target;

    public float4x4 View() => float4x4.CreateLookAt(Position, Target, Up);

    public float4x4 Projection(float aspect) =>
        float4x4.CreatePerspectiveFieldOfView(FieldOfView, aspect, NearPlane, FarPlane)
        * float4x4.CreateScale(1f, -1f, 1f);
}
