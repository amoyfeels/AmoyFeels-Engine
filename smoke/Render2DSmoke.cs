// Render2DSmoke — the style-agnostic 2D sprite path (AmoyFeels.Render) on Vulkan via BRUTAL.
// (content bump: renderer stats instrumentation — busts the runfile stale-build cache)
// (content bump: M7 blend modes + materials — busts the runfile stale-build cache again)
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../../with-vulkan.sh dotnet run Render2DSmoke.cs
// Env fallback (same effect):
//   DYLD_FALLBACK_LIBRARY_PATH=/opt/homebrew/lib dotnet run Render2DSmoke.cs
//
// Proves "every art style in one frame":
//   layer 0 — a large LINEAR-filtered gradient ("painted" hi-res background)
//   layer 1 — a NEAREST-filtered 8x8 pixel-art checkerboard scaled up 16x (crisp)
//   layer 2 — a rotated, tinted, translucent sprite (alpha blending over layer 1)
// plus layer ordering (ascending Layer), UV region sampling and the pixel-perfect camera.
// Escape closes.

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
        new GlfwWindow.CreateInfo { Title = "AmoyFeels Render 2D", Size = new int2(640, 480) }
    );

    window.OnKey += (handle, key, _, _, _) =>
    {
        if (key == GlfwKey.Escape)
            handle.ShouldClose = true;
    };

    using var renderer = new Renderer(window);

    // "Painted" background: 256x256 vertical gradient with a slight warm centre.
    var gradientRgba = new byte[256 * 256 * 4];
    for (var y = 0; y < 256; y++)
    {
        for (var x = 0; x < 256; x++)
        {
            var i = (y * 256 + x) * 4;
            gradientRgba[i + 0] = (byte)(40 + y / 3);          // R: darker at top
            gradientRgba[i + 1] = (byte)(90 + y / 5);          // G
            gradientRgba[i + 2] = (byte)(150 + y / 4);         // B: brighter at bottom
            gradientRgba[i + 3] = 255;
            if (x is > 96 and < 160 && y is > 96 and < 160)
                gradientRgba[i + 0] = (byte)Math.Min(255, gradientRgba[i + 0] + 80); // warm centre
        }
    }

    // Pixel art: 8x8 checkerboard, 2-texel cells (classic sprite look).
    var checkerRgba = new byte[8 * 8 * 4];
    for (var y = 0; y < 8; y++)
    {
        for (var x = 0; x < 8; x++)
        {
            var i = (y * 8 + x) * 4;
            var light = ((x / 2) + (y / 2)) % 2 == 0;
            checkerRgba[i + 0] = light ? (byte)235 : (byte)60;
            checkerRgba[i + 1] = light ? (byte)220 : (byte)40;
            checkerRgba[i + 2] = light ? (byte)190 : (byte)90;
            checkerRgba[i + 3] = 255;
        }
    }

    var painted = renderer.CreateTexture2D(256, 256, gradientRgba);   // default: Linear
    var pixelArt = renderer.CreateTexture2D(8, 8, checkerRgba);
    renderer.SetFilter(pixelArt, TextureFilter.Nearest);               // crisp magnification

    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = true,
        ViewSize = new float2(640, 480),   // 1 world unit = 1 screen pixel
    };

    var white = new float4(1, 1, 1, 1);

    while (!window.ShouldClose)
    {
        Glfw.PollEvents();
        renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
        renderer.Begin2D(camera);

        // Layer 0: painted background, Linear-filtered, covers the whole window.
        renderer.DrawSprite(painted, new Sprite2D
        {
            Position = new float2(0, 0),
            Size = new float2(640, 480),
            Color = white,
            Origin = new float2(0.5f, 0.5f),
            Layer = 0,
        });

        // Layer 1: pixel-art checkerboard scaled up 16x, Nearest-filtered (must stay crisp),
        // sampled through a UV sub-region (the left half only) with FlipX.
        renderer.DrawSprite(pixelArt, new Sprite2D
        {
            Position = new float2(-140, -20),
            Size = new float2(128, 128),
            Color = white,
            UvMin = new float2(0, 0),
            UvMax = new float2(0.5f, 1),
            FlipX = true,
            Origin = new float2(0.5f, 0.5f),
            Layer = 1,
        });

        // Layer 2: rotated + tinted + translucent sprite drawn OVER layer 1 (proves alpha
        // blending and layer ordering in the same frame).
        renderer.DrawSprite(painted, new Sprite2D
        {
            Position = new float2(150, 30),
            Size = new float2(150, 150),
            Color = new float4(1f, 0.55f, 0.55f, 0.75f),
            Rotation = 0.6f,
            Origin = new float2(0.5f, 0.5f),
            Layer = 2,
        });

        renderer.End2D();
        renderer.EndFrame();
    }
}
finally
{
    Glfw.Terminate();
}
