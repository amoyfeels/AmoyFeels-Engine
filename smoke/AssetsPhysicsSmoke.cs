/*
 * AssetsPhysicsSmoke
 *
 * Headless smoke test for AmoyFeels.Assets and AmoyFeels.Physics: parses the tiny inline glTF
 * triangle from Hello/HelloGltf.cs, round-trips a PNG through TextureLoader, and drops a
 * box onto the ground with PhysicsWorld (Hello/HelloJolt.cs, stepped 60 x 1/30s).
 */

// Brutal.Gltf uses reflection-based System.Text.Json, which Native AOT (the default for
// file-based apps) disables. AmoyFeels.Assets itself is reflection-free; this is an upstream
// limitation of Ahwoo.Brutal.Gltf (same as samples/Hello/HelloGltf.cs).
#:property PublishAot=false
#:project ../src/AmoyFeels.Assets/AmoyFeels.Assets.csproj
#:project ../src/AmoyFeels.Physics/AmoyFeels.Physics.csproj
#:package Ahwoo.Brutal.Stb@2026.10.3
#:package Ahwoo.Brutal.Numerics@2026.10.2

using System.Runtime.InteropServices;
using AmoyFeels.Assets;
using AmoyFeels.Physics;
using AmoyFeels.Numerics;
using Brutal.StbApi;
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

    var pngPath = Path.Combine(Path.GetTempPath(), "AssetsPhysicsSmoke.png");
    if (!Stb.WritePng(pngPath, WIDTH, HEIGHT, 3, MemoryMarshal.AsBytes(pixels.AsSpan())))
        throw new InvalidOperationException($"Failed to write {pngPath}");

    var texture = TextureLoader.Load(pngPath);
    Console.WriteLine($"Texture: {texture.Width}x{texture.Height}, {texture.Rgba.Length} RGBA bytes");
    if (texture.Width != WIDTH || texture.Height != HEIGHT || texture.Rgba.Length != WIDTH * HEIGHT * 4)
        throw new InvalidOperationException("TextureLoader did not return tightly packed RGBA8 pixels");

    // 3) Physics: static ground with its top surface at y = 0, and a 1x1x1 box dropped from
    //    y = 4 (HelloJolt.cs). 60 steps x 1/30s = 2s, enough for the box to land and settle.
    using var world = new PhysicsWorld();
    world.AddStaticBox(new float3(0, -0.5f, 0), new float3(5, 0.5f, 5));
    var box = world.AddDynamicBox(new float3(0, 4, 0), new float3(0.5f), 1f);

    const float TIME_STEP = 1.0f / 30.0f;
    for (var step = 0; step < 60; step++)
        world.Step(TIME_STEP);

    if (!world.TryGetBody(box, out var body))
        throw new InvalidOperationException("Box handle was lost");
    Console.WriteLine(
        $"Box after {60 * TIME_STEP:F0}s: position = ({body.Position.X:F2}, {body.Position.Y:F2}, {body.Position.Z:F2})  awake = {body.IsAwake}"
    );
    if (body.Position.Y is < 0.3f or > 0.7f)
        throw new InvalidOperationException("Box did not land on the ground (expected centre near y = 0.5)");

    // 4) Done.
    Console.WriteLine("AssetsPhysicsSmoke OK");
}
