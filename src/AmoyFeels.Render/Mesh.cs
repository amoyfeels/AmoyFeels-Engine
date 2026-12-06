using AmoyFeels.Numerics;

namespace AmoyFeels.Render;

/// <summary>CPU-side mesh data. Uploaded to GPU buffers lazily on first <c>Renderer.Draw</c>.</summary>
public sealed class Mesh
{
    public float3[] Positions = [];
    public float3[] Normals = [];
    public float4[] Colors = [];
    public float2[] Uvs = [];
    public uint[] Indices = [];
}
