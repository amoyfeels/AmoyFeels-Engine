/*
 * AssetsSmoke
 *
 * Headless smoke test for AmoyFeels.Assets: parses the tiny inline glTF
 * triangle from Hello/HelloGltf.cs and round-trips a PNG through TextureLoader.
 * (The former Jolt half died with the frozen AmoyFeels.Physics removal — 2D only.)
 */

// Brutal.Gltf uses reflection-based System.Text.Json, which Native AOT (the default for
// file-based apps) disables. AmoyFeels.Assets itself is reflection-free; this is an upstream
// limitation of Ahwoo.Brutal.Gltf (same as samples/Hello/HelloGltf.cs).
#:property PublishAot=false
#:project ../src/AmoyFeels.Assets/AmoyFeels.Assets.csproj
#:package Ahwoo.Brutal.Stb@2026.10.3
#:package Ahwoo.Brutal.Numerics@2026.10.2

using System.Runtime.InteropServices;
using Brutal.StbApi;
using AmoyFeels;
using byte3 = Brutal.Numerics.byte3;   // deliberate Brutal opt-in (boundary: chosen, not forced)

Run();

static void Run()
{
    // 1) glTF: the tiny inline triangle from HelloGltf.cs (positions only, no index buffer),
    //    so the loader generates the 0..2 indices and smooth normals.
    float[] positions = [0, 0, 0, 1, 0, 0, 0, 1, 0];
    var buffer = Convert.ToBase64String(MemoryMarshal.AsBytes(positions.AsSpan()));

    var json = $$"""
    {
      "asset": { "version": "2.0" },
      "scene": 0,
      "scenes": [{ "nodes": [0] }],
      "nodes": [{ "name": "Triangle", "mesh": 0 }],
      "meshes": [{ "primitives": [{ "attributes": { "POSITION": 0 } }] }],
      "buffers": [{ "uri": "data:application/octet-stream;base64,{{buffer}}", "byteLength": 36 }],
      "bufferViews": [{ "buffer": 0, "byteLength": 36 }],
      "accessors": [{ "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3", "min": [0, 0, 0], "max": [1, 1, 0] }]
    }
    """;

    var mesh = GltfLoader.LoadMeshFromText(json);
    Console.WriteLine(
        $"glTF mesh: {mesh.Positions.Length} vertices, {mesh.Indices.Length} indices, {mesh.Normals.Length} normals, {mesh.Colors.Length} colors"
    );
    if (mesh.Positions.Length != 3 || mesh.Indices.Length != 3 || mesh.Normals.Length != 3)
        throw new InvalidOperationException("Expected a 3-vertex triangle with generated indices and normals");
    if (mesh.Indices is not [0, 1, 2])
        throw new InvalidOperationException($"Expected generated indices 0,1,2, got [{string.Join(", ", mesh.Indices)}]");
    Console.WriteLine($"Position[1] = ({mesh.Positions[1].X}, {mesh.Positions[1].Y}, {mesh.Positions[1].Z})");

    // 2) Texture: write a gradient PNG like HelloStb.cs, read it back through TextureLoader.
    const int WIDTH = 64;
    const int HEIGHT = 64;
    var pixels = new byte3[WIDTH * HEIGHT];
    for (var y = 0; y < HEIGHT; y++)
    {
        for (var x = 0; x < WIDTH; x++)
            pixels[y * WIDTH + x] = new byte3((byte)(x * 4), (byte)(y * 4), 128);
    }

    var pngPath = Path.Combine(Path.GetTempPath(), "AssetsSmoke.png");
    if (!Stb.WritePng(pngPath, WIDTH, HEIGHT, 3, MemoryMarshal.AsBytes(pixels.AsSpan())))
        throw new InvalidOperationException($"Failed to write {pngPath}");

    var texture = TextureLoader.Load(pngPath);
    Console.WriteLine($"Texture: {texture.Width}x{texture.Height}, {texture.Rgba.Length} RGBA bytes");
    if (texture.Width != WIDTH || texture.Height != HEIGHT || texture.Rgba.Length != WIDTH * HEIGHT * 4)
        throw new InvalidOperationException("TextureLoader did not return tightly packed RGBA8 pixels");

    Console.WriteLine("AssetsSmoke OK");
}
