using AmoyFeels.Numerics;

namespace AmoyFeels.Assets;

/// <summary>
/// A triangle mesh flattened into plain arrays, engine-agnostic and ready to upload.
/// All arrays are parallel for the vertices (Positions/Normals/Colors have equal length);
/// Indices are 32-bit and always populated (sources without an index buffer get a generated one).
/// </summary>
public struct RawMesh
{
    /// <summary>Vertex positions.</summary>
    public float3[] Positions;

    /// <summary>Vertex normals, always populated (computed when the source has none).</summary>
    public float3[] Normals;

    /// <summary>Vertex colours as RGBA 0-1; empty when the source has none or a mix of formats.</summary>
    public float4[] Colors;

    /// <summary>Triangle indices, three per triangle, widened to 32-bit and vertex-cache ordered.</summary>
    public uint[] Indices;
}

/// <summary>An image flattened to tightly packed RGBA8 pixels (4 bytes per pixel, row-major, top-left first).</summary>
public struct RawTexture
{
    /// <summary>Width in pixels.</summary>
    public int Width;

    /// <summary>Height in pixels.</summary>
    public int Height;

    /// <summary>Pixel data, exactly Width * Height * 4 bytes in RGBA order.</summary>
    public byte[] Rgba;
}
