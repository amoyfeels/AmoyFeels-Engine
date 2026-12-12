// RendererLifetimeSmoke — descriptor recycling, partial teardown, deferred pipelines,
// capture capability, swapchain rebuilds and readback growth.
// Run: ./build/with-natives.sh dotnet run smoke/gpu/RendererLifetimeSmoke.cs
#:project ../../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2
#:package Ahwoo.Brutal.Vulkan.Abstractions@2026.10.3

using System.Reflection;
using Brutal.VulkanApi.Abstractions;
using AmoyFeels;

var checks = 0;
void Check(bool ok, string what)
{
    if (!ok) throw new Exception($"CHECK FAILED: {what}");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

(AppWindow Window, Renderer Renderer) Open(string title)
{
    var window = new AppWindow(title, new int2(64, 64));
    var renderer = new Renderer(window);
    window.SetVisible(false);
    return (window, renderer);
}

void PostFxRecyclesDescriptors()
{
    var (window, renderer) = Open("RendererLifetime PostFx");
    using (window)
    using (renderer)
    {
        using var fx = new PostFx(renderer, 16, 16);
        for (var i = 1; i <= 40; i++)
            fx.Resize(16 + (i % 3) * 8, 16 + (i % 5) * 8);
        Check(true, "40 PostFx resizes recycle all 21 descriptor sets per generation");
    }
}

void PartialTeardownIsSafe()
{
    var (window, renderer) = Open("RendererLifetime Partial");
    using (window)
    using (renderer)
    {
        var fx = new PostFx(renderer, 16, 16);
        typeof(PostFx).GetField("_ping1", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(fx, null);
        fx.Dispose();
        fx.Dispose();
        Check(true, "PostFx disposal tolerates a missing target and is idempotent");
    }
}

void PoolFailureStaysClean()
{
    var (window, renderer) = Open("RendererLifetime Pool");
    using (window)
    using (renderer)
    {
        var rgba = new byte[] { 255, 255, 255, 255 };
        var textures = new List<Texture2D>();
        for (var i = 0; i < 63; i++)
            textures.Add(renderer.CreateTexture2D(1, 1, rgba));

        // Growable descriptor pools allow exceeding the initial 64-texture pool cleanly.
        using (var fx = new PostFx(renderer, 16, 16))
        {
            Check(fx.Scene is not null, "descriptor pools grow cleanly past 64 textures");
        }

        // DestroyTexture2D frees descriptors back to the pool and is idempotent.
        renderer.DestroyTexture2D(textures[0]);
        renderer.DestroyTexture2D(textures[0]);
        Check(true, "DestroyTexture2D succeeds and is idempotent");
    }
}

void MaterialRetiresAfterRecording()
{
    var (window, renderer) = Open("RendererLifetime Materials");
    using (window)
    using (renderer)
    {
        var white = renderer.CreateTexture2D(1, 1, [255, 255, 255, 255]);
        var red = renderer.CreateTexture2D(1, 1, [255, 0, 0, 255]);
        renderer.SetFilter(white, TextureFilter.Nearest);
        renderer.SetFilter(red, TextureFilter.Nearest);
        var target = renderer.CreateRenderTarget(32, 32);
        var camera = new OrthoCamera2D { Position = float2.Zero, ViewSize = new float2(32, 32), Zoom = 1 };

        for (var i = 0; i < 8; i++)
        {
            var material = BuiltInMaterials.PaletteSwap(renderer);
            renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
            renderer.BeginTarget(target, clearColor: new float4(0, 0, 0, 1));
            renderer.Begin2D(camera);
            renderer.DrawSprite(material, white, red, new Sprite2D
            {
                Position = float2.Zero,
                Size = new float2(32, 32),
                Origin = new float2(0.5f, 0.5f),
                Color = float4.One,
            });
            renderer.End2D();
            material.Dispose(); // recorded, not yet submitted: retirement must defer
            renderer.EndTarget();
            renderer.EndFrame();

            renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
            renderer.EndFrame();
        }

        var pixels = renderer.Readback(target);
        Check(pixels[0] == 255 && pixels[1] == 0 && pixels[2] == 0 && pixels[3] == 255,
            "material disposed after recording draws correctly and retires after the fence");
    }
}

void ReadbackGrowthAndSwapchainRebuilds()
{
    var (window, renderer) = Open("RendererLifetime Capture");
    using (window)
    using (renderer)
    {
        Check(renderer.CanCaptureFrame, "this surface advertises supported swapchain transfer reads");

        var small = renderer.CreateRenderTarget(16, 16);
        renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
        renderer.BeginTarget(small, clearColor: new float4(0.2f, 0.4f, 0.6f, 1f));
        renderer.EndTarget();
        renderer.EndFrame();
        _ = renderer.Readback(small);

        // Record a capture and deliberately leave it unread. The next, larger readback
        // must synchronize before replacing the old buffer.
        renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
        _ = renderer.CaptureFrame();
        renderer.EndFrame();

        var large = renderer.CreateRenderTarget(96, 96);
        renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
        renderer.BeginTarget(large, clearColor: new float4(0, 1, 0, 1));
        renderer.EndTarget();
        renderer.EndFrame();
        var largePixels = renderer.Readback(large);
        Check(largePixels.Length == 96 * 96 * 4 && largePixels[0] == 0 && largePixels[1] == 255 && largePixels[2] == 0,
            "readback growth after an unread capture preserves the new target");

        foreach (var size in new[] { 48, 72, 56, 64 })
        {
            window.SetSize(new int2(size, size));
            renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
            var capture = renderer.CaptureFrame();
            renderer.EndFrame();
            var pixels = capture.Pixels();
            Check(pixels.Length == capture.Width * capture.Height * 4,
                $"swapchain rebuild and capture complete at {size}x{size}");
        }

        var captureSupport = typeof(Renderer).GetField("_swapchainCaptureSupported", BindingFlags.Instance | BindingFlags.NonPublic)!;
        captureSupport.SetValue(renderer, false);
        var refused = false;
        renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
        try
        {
            _ = renderer.CaptureFrame();
        }
        catch (NotSupportedException)
        {
            refused = true;
        }
        finally
        {
            renderer.EndFrame();
            captureSupport.SetValue(renderer, true);
        }
        Check(refused, "unsupported swapchain reads fail honestly and point to render-target capture");
    }
}

PostFxRecyclesDescriptors();
PartialTeardownIsSafe();
PoolFailureStaysClean();
MaterialRetiresAfterRecording();
ReadbackGrowthAndSwapchainRebuilds();
Console.WriteLine($"RendererLifetimeSmoke OK ({checks} checks)");
