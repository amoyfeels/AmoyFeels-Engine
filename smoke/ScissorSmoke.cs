// ScissorSmoke — scissor clipping through the 2D batch (AmoyFeels.Render, Stage 4).
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ./build/with-natives.sh dotnet run smoke/ScissorSmoke.cs   (from repo root)
//
// The window stays VISIBLE: assertions come from Renderer.Readback (exact RGBA bytes),
// then the 64x64 test target is presented magnified for 4s so you can watch what was
// verified. Escape closes early. Exits with "ScissorSmoke OK (N checks)".
//
// Proves, in order:
//   1. a sprite queued under SetScissor lands only inside the rectangle (red over blue)
//   2. the clip is exclusive at its far edge (x=48 keeps the blue)
//   3. ResetScissor restores full-block drawing (green strip reaches outside the old clip)
//   4. the clip is captured PER queued sprite — later SetScissor calls clip their own
//      sprites (yellow 0..16, magenta 48..64) even though the batch sorts by layer
//   5. DrawQuad shares the scissor capture (cyan strip 30..34 over the red)

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels;
using Brutal.GlfwApi;

var checks = 0;

void CheckPixel(byte[] px, int width, int x, int y, int r, int g, int b, int a, string what)
{
    var i = (y * width + x) * 4;
    var ok = px[i] == r && px[i + 1] == g && px[i + 2] == b && px[i + 3] == a;
    if (!ok)
        throw new Exception($"CHECK FAILED: {what} — expected ({r}, {g}, {b}, {a}) at ({x}, {y}), got ({px[i]}, {px[i + 1]}, {px[i + 2]}, {px[i + 3]})");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

try
{

    using var window = new AppWindow("AmoyFeels ScissorSmoke", new int2(512, 512));

    using var renderer = new Renderer(window);

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

    var whiteRgba = new byte[2 * 2 * 4];
    Array.Fill(whiteRgba, (byte)255);
    var white = renderer.CreateTexture2D(2, 2, whiteRgba);
    renderer.SetFilter(white, TextureFilter.Nearest);

    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = true,
        ViewSize = new float2(64, 64),
    };

    static Sprite2D Full(float r, float g, float b, int layer) => new()
    {
        Position = new float2(0, 0),
        Size = new float2(64, 64),
        Color = new float4(r, g, b, 1),
        Origin = new float2(0.5f, 0.5f),
        Layer = layer,
    };

    var rt = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);

    renderer.DrawSprite(white, Full(0, 0, 1, 0));                       // blue base

    renderer.SetScissor(16, 16, 32, 32);
    renderer.DrawSprite(white, Full(1, 0, 0, 1));                       // red, clipped 16..48

    renderer.ResetScissor();
    renderer.DrawSprite(white, new Sprite2D                             // green strip x ∈ [0, 8)
    {
        Position = new float2(-28, 0),
        Size = new float2(8, 64),
        Color = new float4(0, 1, 0, 1),
        Origin = new float2(0.5f, 0.5f),
        Layer = 2,
    });

    renderer.SetScissor(0, 0, 16, 16);
    renderer.DrawSprite(white, Full(1, 1, 0, 3));                       // yellow, clipped 0..16

    renderer.SetScissor(48, 48, 16, 16);
    renderer.DrawSprite(white, Full(1, 0, 1, 4));                       // magenta, clipped 48..64

    renderer.SetScissor(30, 0, 4, 64);
    renderer.DrawQuad(white, new Quad2D                                 // cyan strip x ∈ [30, 34)
    {
        TopLeft = new float2(-2, 32),
        TopRight = new float2(2, 32),
        BottomRight = new float2(2, -32),
        BottomLeft = new float2(-2, -32),
        Color = new float4(0, 1, 1, 1),
        Layer = 5,
    });

    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var px = renderer.Readback(rt);
    CheckPixel(px, 64, 8, 8, 255, 255, 0, 255, "yellow reaches (8, 8) under its own 0..16 clip");
    CheckPixel(px, 64, 20, 20, 255, 0, 0, 255, "red fills its 16..48 clip at (20, 20)");
    CheckPixel(px, 64, 32, 32, 0, 255, 255, 255, "cyan quad strip covers the red at (32, 32)");
    CheckPixel(px, 64, 56, 56, 255, 0, 255, 255, "magenta reaches (56, 56) under its own 48..64 clip");
    CheckPixel(px, 64, 2, 2, 255, 255, 0, 255, "yellow's clip covers its top-left corner at (2, 2)");
    CheckPixel(px, 64, 2, 48, 0, 255, 0, 255, "green reached (2, 48) — ResetScissor restored full-block drawing");
    CheckPixel(px, 64, 48, 32, 0, 0, 255, 255, "the clip edge at x=48 stays blue (exclusive)");
    CheckPixel(px, 64, 16, 16, 255, 0, 0, 255, "the clip edge at x=16 turns red (inclusive)");
    CheckPixel(px, 64, 47, 47, 255, 0, 0, 255, "the clip edge at x=47 is still red");
    CheckPixel(px, 64, 48, 48, 255, 0, 255, 255, "magenta's inclusive edge at (48, 48)");

    Console.WriteLine($"ScissorSmoke OK ({checks} checks)");

    // visible hold: present the verified target's readback magnified (nearest) — watchable
    // proof through the plain sprite path (rt-as-texture needs layout work; readback is exact)
    var showTex = renderer.CreateTexture2D(64, 64, px);
    renderer.SetFilter(showTex, TextureFilter.Nearest);
    var showCam = new OrthoCamera2D
    {
        Position = new float2(256, 256),
        Zoom = 1f,
        PixelPerfect = false,
        ViewSize = new float2(512, 512),
    };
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
}
finally
{
}
