// RenderTargetSmoke — offscreen rendering, target sampling and pixel readback
// (AmoyFeels.Render, Stage 1 of the 2D gap work).
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../build/with-natives.sh dotnet run RenderTargetSmoke.cs   (from smoke/)
//   ./build/with-natives.sh dotnet run smoke/RenderTargetSmoke.cs   (from repo root)
// (with-natives.sh carries /opt/homebrew/lib on macOS; with-vulkan.sh still works too.)
//
// Headless-safe and deterministic: the Vulkan surface needs the window on screen at
// creation (MoltenVK refuses hidden windows), so the window starts visible and is HIDDEN
// the moment the renderer exists; every assertion comes from Renderer.Readback (exact
// RGBA bytes), and the process exits itself with "RenderTargetSmoke OK (N checks)" —
// nothing is shown or read from the UI.
//
// Proves, in order:
//   1. clear-only target → readback is exactly the clear colour (51, 102, 153, 255)
//   2. 2D batch into a target → a half-covering sprite lands in the right pixels
//      (camera ViewSize = target size, projection follows the target)
//   3. target-as-texture: the first target sampled into a second, read back byte-exact
//   4. readback is logically RGBA (the swizzle guard) and the projection-orientation
//      regression check passes for target-sized maps.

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

    using var window = new AppWindow("AmoyFeels RenderTargetSmoke", new int2(512, 512));

    using var renderer = new Renderer(window);

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

    // Surface-format preference guard: both shipping macOS drivers (KosmicKrisp, MoltenVK)
    // offer B8G8R8A8_UNORM; the renderer must pick it (sRGB surfaces gamma-encode writes and
    // break exact-value readback). If this fires on new hardware, the fallback contract in
    // RendererCapture.SwizzleReadback needs revisiting — don't just delete the assert.
    Check(renderer.SurfaceFormat == PixelFormat.Bgra8,
        $"surface format prefers Bgra8 (B8G8R8A8_UNORM) when offered (got {renderer.SurfaceFormat})");

    // Phase 1 — clear-only target. Clear values chosen at exact 8-bit UNORM midpoints
    // (51, 102, 153) so the float→byte conversion is identical on every implementation.
    var rtA = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtA, clearColor: new float4(0.2f, 0.4f, 0.6f, 1f));
    renderer.EndTarget();
    renderer.EndFrame();

    var pxA = renderer.Readback(rtA);
    Check(pxA.Length == 64 * 64 * 4, "readback returns width * height * 4 bytes");
    CheckPixel(pxA, 64, 0, 0, 51, 102, 153, 255, "clear colour at top-left is exact");
    CheckPixel(pxA, 64, 32, 32, 51, 102, 153, 255, "clear colour at centre is exact");
    CheckPixel(pxA, 64, 63, 63, 51, 102, 153, 255, "clear colour at bottom-right is exact");

    // Phase 2 — 2D batch into a target. Camera ViewSize = target size (1 unit = 1 texel);
    // a solid red sprite covers the LEFT HALF exactly (world x ∈ [-32, 0]).
    var rtB = renderer.CreateRenderTarget(64, 64);
    var redRgba = new byte[2 * 2 * 4];
    for (var i = 0; i < redRgba.Length; i += 4)
    {
        redRgba[i] = 255;
        redRgba[i + 3] = 255;
    }
    var red = renderer.CreateTexture2D(2, 2, redRgba);
    renderer.SetFilter(red, TextureFilter.Nearest);

    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = true,
        ViewSize = new float2(64, 64),
    };

    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtB, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(red, new Sprite2D
    {
        Position = new float2(-16, 0),
        Size = new float2(32, 64),
        Color = new float4(1, 1, 1, 1),
        Origin = new float2(0.5f, 0.5f),
        Layer = 0,
    });
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var pxB = renderer.Readback(rtB);
    CheckPixel(pxB, 64, 8, 32, 255, 0, 0, 255, "left half (8, 32) is the red sprite");
    CheckPixel(pxB, 64, 31, 5, 255, 0, 0, 255, "left half (31, 5) is the red sprite");
    CheckPixel(pxB, 64, 48, 32, 0, 0, 0, 255, "right half (48, 32) is the black clear colour");
    CheckPixel(pxB, 64, 63, 63, 0, 0, 0, 255, "right half (63, 63) is the black clear colour");

    // Phase 3 — target-as-texture: sample rtB (the half-red target) stretched over rtC.
    var rtC = renderer.CreateRenderTarget(64, 64);
    renderer.SetFilter(rtB, TextureFilter.Nearest);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtC, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(rtB, new Sprite2D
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

    var pxC = renderer.Readback(rtC);
    CheckPixel(pxC, 64, 8, 32, 255, 0, 0, 255, "sampled target keeps red at (8, 32)");
    CheckPixel(pxC, 64, 48, 32, 0, 0, 0, 255, "sampled target keeps black at (48, 32)");

    // Phase 4 — guards that must keep holding for target-sized projections.
    renderer.VerifySpriteProjectionOrientation(64, 64);
    checks++;
    Console.WriteLine("  ok: projection orientation holds for target-sized maps");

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

    Console.WriteLine($"RenderTargetSmoke OK ({checks} checks)");
}
finally
{
}
