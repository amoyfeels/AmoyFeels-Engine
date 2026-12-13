// TextureUpdateSmoke — Renderer.UpdateTexture2D dynamic uploads (Stage 3 of the 2D gap
// work): draw a texture, re-upload new pixels, draw again and see them live.
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../build/with-natives.sh dotnet run TextureUpdateSmoke.cs   (from smoke/)
//   ./build/with-natives.sh dotnet run smoke/TextureUpdateSmoke.cs   (from repo root)
//
// Headless-safe and deterministic: window hidden after surface creation, every assertion
// from Renderer.Readback (exact RGBA bytes). Exits itself with
// "TextureUpdateSmoke OK (N checks)".
//
// Probes, in order:
//   1. created texture draws its original pixels
//   2. after UpdateTexture2D the SAME texture draws the new pixels (descriptor sets intact)
//   3. validation: short span and null texture throw; render targets are refused

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels;
using Brutal.GlfwApi;

var checks = 0;

void Check(bool ok, string what)
{
    if (!ok)
        throw new Exception($"CHECK FAILED: {what}");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

void CheckPixel(byte[] px, int x, int y, int r, int g, int b, int a, string what)
{
    var i = (y * 64 + x) * 4;
    var ok = px[i] == r && px[i + 1] == g && px[i + 2] == b && px[i + 3] == a;
    if (!ok)
        throw new Exception($"CHECK FAILED: {what} — expected ({r}, {g}, {b}, {a}) at ({x}, {y}), got ({px[i]}, {px[i + 1]}, {px[i + 2]}, {px[i + 3]})");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

try
{

    using var window = new AppWindow("AmoyFeels TextureUpdateSmoke", new int2(512, 512));

    using var renderer = new Renderer(window);

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = false,
        ViewSize = new float2(64, 64),
    };

    // 2x2 red texture stretched over the whole target; Nearest keeps probes exact.
    var red = new byte[2 * 2 * 4];
    for (var i = 0; i < red.Length; i += 4)
    {
        red[i] = 255;
        red[i + 3] = 255;
    }

    var texture = renderer.CreateTexture2D(2, 2, red);
    renderer.SetFilter(texture, TextureFilter.Nearest);

    void DrawTo(RenderTarget2D target)
    {
        renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
        renderer.BeginTarget(target, clearColor: new float4(0, 0, 0, 1));
        renderer.Begin2D(camera);
        renderer.DrawSprite(texture, new Sprite2D
        {
            Position = new float2(0, 0),
            Size = new float2(64, 64),
            Color = new float4(1, 1, 1, 1),
            Origin = new float2(0.5f, 0.5f),
            Layer = 0,
        });
        renderer.End2D();
        renderer.EndTarget();
        renderer.EndFrame();
    }

    var rtA = renderer.CreateRenderTarget(64, 64);
    DrawTo(rtA);
    var pxA = renderer.Readback(rtA);
    CheckPixel(pxA, 8, 8, 255, 0, 0, 255, "created texture draws its original pixels");
    CheckPixel(pxA, 56, 56, 255, 0, 0, 255, "original pixels reach the far corner");

    var blue = new byte[2 * 2 * 4];
    for (var i = 0; i < blue.Length; i += 4)
    {
        blue[i + 2] = 255;
        blue[i + 3] = 255;
    }

    renderer.UpdateTexture2D(texture, blue);

    var rtB = renderer.CreateRenderTarget(64, 64);
    DrawTo(rtB);
    var pxB = renderer.Readback(rtB);
    CheckPixel(pxB, 8, 8, 0, 0, 255, 255, "updated texture draws the new pixels");
    CheckPixel(pxB, 56, 56, 0, 0, 255, 255, "new pixels reach the far corner");

    var threw = false;
    try
    {
        renderer.UpdateTexture2D(texture, new byte[4]);
    }
    catch (ArgumentException)
    {
        threw = true;
    }

    Check(threw, "short RGBA span throws ArgumentException");

    threw = false;
    try
    {
        renderer.UpdateTexture2D(null!, red);
    }
    catch (ArgumentNullException)
    {
        threw = true;
    }

    Check(threw, "null texture throws ArgumentNullException");

    threw = false;
    try
    {
        renderer.UpdateTexture2D(rtA, red);
    }
    catch (ArgumentException)
    {
        threw = true;
    }

    Check(threw, "render target upload is refused (its layout is BeginTarget/EndTarget's)");

    // visible hold: present the verified 64x64 target magnified (nearest) — watchable proof
    var showCam = new OrthoCamera2D
    {
        Position = new float2(256, 256),
        Zoom = 1f,
        PixelPerfect = false,
        ViewSize = new float2(512, 512),
    };
    var showTex = renderer.CreateTexture2D(64, 64, pxB);
    renderer.SetFilter(showTex, TextureFilter.Nearest);
    var hold = System.Diagnostics.Stopwatch.StartNew();
    while (!window.ShouldClose && hold.ElapsedMilliseconds < 4000)
    {
        Glfw.PollEvents();
        renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
        renderer.Begin2D(showCam);
        renderer.DrawSprite(showTex, new Sprite2D
        {
            Position = new float2(0, 512),
            Size = new float2(512, 512),
            Color = new float4(1, 1, 1, 1),
            Origin = new float2(0, 0),
            Layer = 0,
        });
        renderer.End2D();
        renderer.EndFrame();
    }

    Console.WriteLine($"TextureUpdateSmoke OK ({checks} checks)");
}
finally
{
}
