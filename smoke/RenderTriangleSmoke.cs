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

using AmoyFeels.Render;
using Brutal.GlfwApi;
using Brutal.Numerics;

if (!Glfw.Init())
{
    var errorCode = Glfw.GetError(out var errorMessage);
    throw new InvalidOperationException($"Failed to initialize GLFW: {errorCode}, {errorMessage}");
}

try
{
    Glfw.WindowHint(GlfwWindowHint.ClientApi, Glfw.Constants.GLFW_NO_API);
    Glfw.WindowHint(GlfwWindowHint.Resizable, Glfw.Constants.GLFW_FALSE);

    using var window = Glfw.CreateWindow(
        new GlfwWindow.CreateInfo { Title = "AmoyFeels Render", Size = new int2(640, 480) }
    );

    window.OnKey += (handle, key, _, _, _) =>
    {
        if (key == GlfwKey.Escape)
            handle.ShouldClose = true;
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

    while (!window.ShouldClose)
    {
        Glfw.PollEvents();
        renderer.BeginFrame(camera.View(), camera.Projection(aspect));
        renderer.Draw(triangle, float4x4.Identity, new float4(1f, 1f, 1f, 1f));
        renderer.EndFrame();
    }
}
finally
{
    Glfw.Terminate();
}
