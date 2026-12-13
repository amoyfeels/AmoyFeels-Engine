// RenderTriangleSmoke — AmoyFeels.Render on Vulkan 1.3 via BRUTAL.
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../../with-vulkan.sh dotnet run RenderTriangleSmoke.cs
// Env fallback (same effect):
//   DYLD_FALLBACK_LIBRARY_PATH=/opt/homebrew/lib dotnet run RenderTriangleSmoke.cs
//
// Opens a 640x480 "AmoyFeels Render" window, clears to dark blue-grey, draws one
// coloured triangle (Mesh with per-vertex colours) through the Renderer API with
// a static camera, and runs until the window closes (Escape also closes).

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using Brutal.GlfwApi;
using AmoyFeels;

try
{

    using var window = new AppWindow("AmoyFeels Render", new int2(640, 480));

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

    using var renderer = new Renderer(window);

    var camera = new Camera
    {
        Position = new float3(0, 0.4f, 3),
        Target = new float3(0, 0, 0),
    };

    var triangle = new Mesh
    {
        Positions =
        [
            new float3(0f, 0.8f, 0f),
            new float3(0.8f, -0.6f, 0f),
            new float3(-0.8f, -0.6f, 0f),
        ],
        Normals =
        [
            new float3(0f, 0f, 1f),
            new float3(0f, 0f, 1f),
            new float3(0f, 0f, 1f),
        ],
        Colors =
        [
            new float4(1f, 0.25f, 0.25f, 1f),
            new float4(0.25f, 1f, 0.35f, 1f),
            new float4(0.3f, 0.45f, 1f, 1f),
        ],
        Indices = [0u, 1u, 2u],
    };

    var aspect = window.FramebufferSize.X / (float)window.FramebufferSize.Y;

    // hands-free: auto-close after 2s (Escape still closes early)
    var clock = System.Diagnostics.Stopwatch.StartNew();
    while (!window.ShouldClose)
    {
        Glfw.PollEvents();
        if (clock.ElapsedMilliseconds >= 2000)
            window.RequestClose();
        renderer.BeginFrame(camera.View(), camera.Projection(aspect));
        renderer.Draw(triangle, float4x4.Identity, new float4(1f, 1f, 1f, 1f));
        renderer.EndFrame();
    }
}
finally
{
}
