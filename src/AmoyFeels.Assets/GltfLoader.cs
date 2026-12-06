using System.Runtime.InteropServices;
using Brutal.GltfApi;
using Brutal.MeshOptimizer;
using AmoyFeels.Numerics;

namespace AmoyFeels.Assets;

/// <summary>
/// Loads triangle meshes from glTF (files or JSON text) into a flat <see cref="RawMesh"/>.
///
/// Scene flattening: every triangle primitive of the file's chosen scene (else every mesh once
/// at identity) is transformed by its node's world matrix and concatenated into one mesh.
/// Concatenation over "first mesh only" because dropping content silently is worse than a big
/// array; callers that need per-draw splits should walk the scene themselves.
///
/// Normals come from the NORMAL attribute where present, otherwise area-weighted smooth normals
/// are computed per primitive. Node transforms are applied to normals as direction vectors
/// (renormalised), which is exact for rotation/translation and approximate under non-uniform
/// scale (a full inverse-transpose is left to callers that need it).
/// Colors stays empty unless every primitive has COLOR_0 (float or normalised byte/short,
/// VEC3/VEC4); a mesh with mixed presence gets no colours rather than half-filled ones.
///
/// Indices are widened to 32-bit and reordered for the GPU vertex cache with meshoptimizer
/// (per primitive, before merging). Only OptimizeVertexCache applies here: OptimizeVertexFetch
/// rewrites an interleaved vertex blob, and RawMesh keeps separate arrays.
/// </summary>
public static class GltfLoader
{
    // One-time warn when the meshoptimizer native is absent (graceful degradation below).
    private static bool _meshoptWarned;
    /// <summary>Loads the glTF file at <paramref name="path"/> (.gltf or .glb).</summary>
    public static RawMesh LoadMesh(string path)
    {
        using var loader = new Brutal.GltfApi.GltfLoader(path);
        return Collect(loader);
    }

    /// <summary>
    /// Loads a glTF model from its JSON text. Data-URI buffers are resolved inline; relative
    /// buffer URIs resolve against the system temp directory, so files with sidecar .bin
    /// buffers should be loaded with <see cref="LoadMesh"/> instead.
    /// </summary>
    public static RawMesh LoadMeshFromText(string gltfJson)
    {
        var model = GltfUtility.DeserializeModelJson(gltfJson);
        return Collect(new TextLoader(model));
    }

    private static RawMesh Collect(IGltfLoader loader)
    {
        var gltf = loader.GltfJson;
        List<float3> positions = [];
        List<float3> normals = [];
        List<float4> colors = [];
        List<uint> indices = [];
        var allHaveColors = true;

        // Reads a mesh's triangle primitives, transforms them by the node's world matrix and
        // appends them to the shared lists.
        void AddPrimitive(int meshIndex, float4x4 world)
        {
            foreach (var primitive in gltf.Meshes![meshIndex].Primitives)
            {
                if (primitive.Mode != MeshPrimitive.ModeEnum.Triangles)
                    continue;
                if (!primitive.Attributes.TryGetValue("POSITION", out var positionAccessor))
                    continue;

                var primitivePositions = ReadFloat3s(loader, positionAccessor);
                var primitiveIndices =
                    primitive.Indices is { } indexAccessor
                        ? ReadIndices(loader, indexAccessor)
                        : [.. Enumerable.Range(0, primitivePositions.Length).Select(i => (uint)i)];
                var primitiveNormals =
                    primitive.Attributes.TryGetValue("NORMAL", out var normalAccessor)
                        ? ReadFloat3s(loader, normalAccessor)
                        : SmoothNormals(primitivePositions, primitiveIndices);
                var primitiveColors =
                    primitive.Attributes.TryGetValue("COLOR_0", out var colorAccessor)
                        ? ReadColors(loader, colorAccessor)
                        : null;
                allHaveColors &= primitiveColors is not null;

                // Reorder triangles so recently used vertices are reused (in place).
                // Graceful degradation: meshoptimizer is an OPTIMIZATION, not a correctness
                // need — where the native library is absent (e.g. a platform whose natives
                // are not provisioned yet) triangles simply stay in file order.
                try
                {
                    unsafe
                    {
                        fixed (uint* p = primitiveIndices)
                            MeshOptimizer.OptimizeVertexCache(
                                (int*)p,
                                (int*)p,
                                primitiveIndices.Length,
                                primitivePositions.Length
                            );
                    }
                }
                catch (DllNotFoundException)
                {
                    if (!_meshoptWarned)
                    {
                        _meshoptWarned = true;

                        // Assets is deliberately dependency-light (no AmoyFeels.Core), so the
                        // engine Log facade is out of reach here; Console.Error is the honest
                        // always-visible sink (terminal + CI log) for a one-time warning.
                        Console.Error.WriteLine(
                            "warn: meshoptimizer native missing — meshes loaded unoptimized");
                    }
                }

                var baseVertex = (uint)positions.Count;
                for (var i = 0; i < primitivePositions.Length; i++)
                {
                    positions.Add(TransformPoint(primitivePositions[i], world));
                    normals.Add(TransformDirection(primitiveNormals[i], world));
                    if (primitiveColors is not null)
                        colors.Add(primitiveColors[i]);
                }

                foreach (var index in primitiveIndices)
                    indices.Add(baseVertex + index);
            }
        }

        // Places a node's mesh and its children: a node has either a matrix or translation,
        // rotation and scale, whichever it lacks is identity, and a child's world transform is
        // its local one times its parent's.
        void AddNode(int nodeIndex, float4x4 parentWorld)
        {
            var node = gltf.Nodes[nodeIndex];
            var trs =
                float4x4.CreateScale(node.Scale)
                * (float4x4)Brutal.Numerics.float4x4.CreateFromQuaternion(node.Rotation)
                * float4x4.CreateTranslation(node.Translation);
            var world = (float4x4)node.Matrix * trs * parentWorld;   // cast picks the AmoyFeels operator unambiguously
            if (node.Mesh is { } mesh)
                AddPrimitive(mesh, world);
            foreach (var child in node.Children ?? [])
                AddNode(child, world);
        }

        // The file's chosen scene, else its first, else every mesh once where it stands.
        if ((gltf.Scene ?? (gltf.Scenes?.Length > 0 ? 0 : null)) is { } scene)
        {
            foreach (var root in gltf.Scenes![scene].Nodes ?? [])
                AddNode(root, float4x4.Identity);
        }
        else
        {
            for (var mesh = 0; mesh < (gltf.Meshes?.Length ?? 0); mesh++)
                AddPrimitive(mesh, float4x4.Identity);
        }

        return new RawMesh
        {
            Positions = [.. positions],
            Normals = [.. normals],
            Colors = allHaveColors ? [.. colors] : [],
            Indices = [.. indices],
        };
    }

    // Reads a float VEC3 accessor, such as positions or normals, honouring an interleaved stride.
    private static float3[] ReadFloat3s(IGltfLoader loader, int accessorIndex)
    {
        var accessor = loader.GltfJson.Accessors[accessorIndex];
        if (accessor.ComponentType != Accessor.ComponentTypeEnum.Float || accessor.Type != Accessor.TypeEnum.Vec3)
            throw new NotSupportedException($"Expected float VEC3 data, not {accessor.ComponentType} {accessor.Type}");

        var bytes = loader.GetAccessorBufferSpan(accessorIndex);
        var stride = loader.GltfJson.BufferViews[accessor.BufferView!.Value].ByteStride ?? 3 * sizeof(float);
        var result = new float3[accessor.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = MemoryMarshal.Read<float3>(bytes[(i * stride)..]);
        return result;
    }

    // Reads an index accessor of any of the three index sizes glTF allows, widening to 32-bit.
    private static uint[] ReadIndices(IGltfLoader loader, int accessorIndex)
    {
        var accessor = loader.GltfJson.Accessors[accessorIndex];
        var bytes = loader.GetAccessorBufferSpan(accessorIndex);
        return accessor.ComponentType switch
        {
            Accessor.ComponentTypeEnum.UnsignedByte => [.. bytes[..accessor.Count].ToArray().Select(b => (uint)b)],
            Accessor.ComponentTypeEnum.UnsignedShort =>
                [.. MemoryMarshal.Cast<byte, ushort>(bytes)[..accessor.Count].ToArray().Select(s => (uint)s)],
            Accessor.ComponentTypeEnum.UnsignedInt => MemoryMarshal.Cast<byte, uint>(bytes)[..accessor.Count].ToArray(),
            _ => throw new NotSupportedException($"Expected integer indices, not {accessor.ComponentType}"),
        };
    }

    // Reads a COLOR_0 accessor of float or normalised byte/short, VEC3 or VEC4, as RGBA 0-1.
    private static float4[] ReadColors(IGltfLoader loader, int accessorIndex)
    {
        var accessor = loader.GltfJson.Accessors[accessorIndex];
        var bytes = loader.GetAccessorBufferSpan(accessorIndex);
        var stride = loader.GltfJson.BufferViews[accessor.BufferView!.Value].ByteStride ?? (int)accessor.ElementSize();
        var result = new float4[accessor.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var element = bytes[(i * stride)..];
            result[i] = (accessor.ComponentType, accessor.Type) switch
            {
                (Accessor.ComponentTypeEnum.Float, Accessor.TypeEnum.Vec4) => MemoryMarshal.Read<float4>(element),
                (Accessor.ComponentTypeEnum.Float, Accessor.TypeEnum.Vec3) =>
                    ReadTail(element, 4, opaque: true, normalise: false),
                (Accessor.ComponentTypeEnum.UnsignedByte, Accessor.TypeEnum.Vec4) =>
                    ReadTail(element, 1, opaque: false, normalise: true),
                (Accessor.ComponentTypeEnum.UnsignedByte, Accessor.TypeEnum.Vec3) =>
                    ReadTail(element, 1, opaque: true, normalise: true),
                (Accessor.ComponentTypeEnum.UnsignedShort, Accessor.TypeEnum.Vec4) =>
                    ReadTail(element, 2, opaque: false, normalise: true),
                (Accessor.ComponentTypeEnum.UnsignedShort, Accessor.TypeEnum.Vec3) =>
                    ReadTail(element, 2, opaque: true, normalise: true),
                _ => throw new NotSupportedException(
                    $"Expected float or normalised byte/short VEC3/VEC4 colours, not {accessor.ComponentType} {accessor.Type}"
                ),
            };
        }

        return result;
    }

    // Reads three colour components (4-byte float, 1-byte or 2-byte normalised) into an RGBA float4.
    private static float4 ReadTail(ReadOnlySpan<byte> element, int componentBytes, bool opaque, bool normalise)
    {
        static float Read(ReadOnlySpan<byte> element, int componentBytes, int c, bool normalise) =>
            componentBytes switch
            {
                1 => normalise ? element[c] / 255f : element[c],
                2 =>
                    normalise
                        ? MemoryMarshal.Read<ushort>(element[(c * 2)..]) / 65535f
                        : MemoryMarshal.Read<ushort>(element[(c * 2)..]),
                _ => MemoryMarshal.Read<float>(element[(c * 4)..]),
            };

        return new float4(
            Read(element, componentBytes, 0, normalise),
            Read(element, componentBytes, 1, normalise),
            Read(element, componentBytes, 2, normalise),
            opaque ? 1f : Read(element, componentBytes, 3, normalise)
        );
    }

    // Sums each triangle's area-weighted face normal into its vertices; flat when no vertices are shared.
    private static float3[] SmoothNormals(float3[] positions, uint[] indices)
    {
        var normals = new float3[positions.Length];
        foreach (var t in indices.Chunk(3))
        {
            var normal = float3.Cross(positions[t[1]] - positions[t[0]], positions[t[2]] - positions[t[0]]);
            foreach (var index in t)
                normals[index] += normal;
        }

        return [.. normals.Select(float3.NormalizeOrZero)];
    }

    private static float3 TransformPoint(float3 point, float4x4 world) => float3.Transform(point, world);

    // Directions go through the matrix's linear part only (transform the point, subtract the
    // transformed origin) and are renormalised; exact for rigid and uniform-scale transforms.
    private static float3 TransformDirection(float3 direction, float4x4 world) =>
        float3.NormalizeOrZero(float3.Transform(direction, world) - float3.Transform(float3.Zero, world));

    // Reads buffer views for JSON-text models; buffers load lazily and cache.
    private sealed class TextLoader(Gltf model) : IGltfLoader
    {
        private readonly byte[]?[] _buffers = new byte[model.Buffers?.Length ?? 0][];

        public Gltf GltfJson => model;

        public ReadOnlySpan<byte> GetBufferView(int bufferViewIndex)
        {
            var view = GltfJson.BufferViews[bufferViewIndex];
            var buffer =
                _buffers[view.Buffer]
                ??= GltfJson.LoadBinaryBuffer(view.Buffer, Path.GetTempPath())
                    ?? throw new InvalidOperationException($"Failed to load buffer {view.Buffer}");
            return buffer.AsSpan(view.ByteOffset, view.ByteLength);
        }
    }
}
