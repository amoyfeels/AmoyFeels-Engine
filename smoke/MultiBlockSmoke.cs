// MultiBlockSmoke — per-block batch-buffer regions (AmoyFeels.Render, E1 regression).
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../build/with-natives.sh dotnet run MultiBlockSmoke.cs   (from smoke/)
//   ./build/with-natives.sh dotnet run smoke/MultiBlockSmoke.cs   (from repo root)
//
// Headless-safe and deterministic: the window starts visible (MoltenVK refuses hidden
// windows at surface creation) and is HIDDEN the moment the renderer exists; every
// assertion comes from Renderer.Readback (exact RGBA bytes). Exits itself with
// "MultiBlockSmoke OK (N checks)".
//
// THE BUG THIS PINS (E1): the 2D batch wrote every flush at buffer offset 0 with
// chunk-local indices, but the GPU reads a recorded draw's vertices at SUBMIT — so a
// second Begin2D block in the same frame (or a batch over MaxSpritesPerFlush quads)
// overwrote the earlier draws' data before the frame executed. Earlier blocks then
// rendered later blocks' quads (the game saw ghosted HUD text and smeared bars).
//
// Probes, in order:
//   1. two Begin2D blocks in ONE frame: block A's red half and block B's blue half both
//      survive (pre-fix: A renders B's quad and the red half stays clear)
//   2. three blocks in one frame: red/green/blue thirds all survive
//   3. one block with >2048 quads (chunk overflow + buffer growth): the first chunk's
//      red half survives the second chunk's writes
//   4. the next frame reuses the buffers from offset 0 again (cursor reset)

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels;
using Brutal.GlfwApi;

var checks = 0;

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

    using var window = new AppWindow("AmoyFeels MultiBlockSmoke", new int2(512, 512));

    using var renderer = new Renderer(window);

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

    // Solid 2x2 unit textures (Nearest: exact texels, no filtering at the probes).
    byte[] Solid(byte r, byte g, byte b)
    {
        var px = new byte[2 * 2 * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = r;
            px[i + 1] = g;
            px[i + 2] = b;
            px[i + 3] = 255;
        }
        return px;
    }

    var red = renderer.CreateTexture2D(2, 2, Solid(255, 0, 0));
    renderer.SetFilter(red, TextureFilter.Nearest);
    var green = renderer.CreateTexture2D(2, 2, Solid(0, 255, 0));
    renderer.SetFilter(green, TextureFilter.Nearest);
    var blue = renderer.CreateTexture2D(2, 2, Solid(0, 0, 255));
    renderer.SetFilter(blue, TextureFilter.Nearest);

    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = true,
        ViewSize = new float2(64, 64),
    };

    Sprite2D Half(Texture2D tex, float x) => new()
    {
        Position = new float2(x, 0),
        Size = new float2(32, 64),
        Color = new float4(1, 1, 1, 1),
        Origin = new float2(0.5f, 0.5f),
        Layer = 0,
    };

    var rt = renderer.CreateRenderTarget(64, 64);

    // Phase 1 — two blocks, one frame. Block A: red left half. Block B: blue right half.
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(red, Half(red, -16));
    renderer.End2D();
    renderer.Begin2D(camera);
    renderer.DrawSprite(blue, Half(blue, 16));
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var px1 = renderer.Readback(rt);
    CheckPixel(px1, 8, 32, 255, 0, 0, 255, "block A red survives block B (left (8, 32))");
    CheckPixel(px1, 31, 5, 255, 0, 0, 255, "block A red survives block B (left (31, 5))");
    CheckPixel(px1, 56, 32, 0, 0, 255, 255, "block B blue lands right (56, 32)");
    CheckPixel(px1, 48, 60, 0, 0, 255, 255, "block B blue lands right (48, 60)");

    // Phase 2 — three blocks, one frame: red / green / blue thirds.
    var rt2 = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt2, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(red, new Sprite2D { Position = new float2(-21.5f, 0), Size = new float2(21, 64), Color = new float4(1, 1, 1, 1), Origin = new float2(0.5f, 0.5f), Layer = 0 });
    renderer.End2D();
    renderer.Begin2D(camera);
    renderer.DrawSprite(green, new Sprite2D { Position = new float2(0, 0), Size = new float2(21, 64), Color = new float4(1, 1, 1, 1), Origin = new float2(0.5f, 0.5f), Layer = 0 });
    renderer.End2D();
    renderer.Begin2D(camera);
    renderer.DrawSprite(blue, new Sprite2D { Position = new float2(21.5f, 0), Size = new float2(21, 64), Color = new float4(1, 1, 1, 1), Origin = new float2(0.5f, 0.5f), Layer = 0 });
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var px2 = renderer.Readback(rt2);
    CheckPixel(px2, 5, 32, 255, 0, 0, 255, "three-block frame: block 1 red at (5, 32)");
    CheckPixel(px2, 32, 32, 0, 255, 0, 255, "three-block frame: block 2 green at (32, 32)");
    CheckPixel(px2, 58, 32, 0, 0, 255, 255, "three-block frame: block 3 blue at (58, 32)");

    // Phase 3 — chunk overflow + growth: one block of 2050 quads (MaxSpritesPerFlush is
    // 2048). Chunk 1 = 2048 red overdraws of the left half, chunk 2 = 2 blue overdraws of
    // the right half. Pre-fix, chunk 2 overwrote chunk 1's buffer region and the left
    // half stayed clear; the growth path retires the old buffer mid-frame (recorded
    // chunk-1 draws keep binding it).
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    for (var i = 0; i < 2048; i++)
        renderer.DrawSprite(red, Half(red, -16));
    renderer.DrawSprite(blue, Half(blue, 16));
    renderer.DrawSprite(blue, Half(blue, 16));
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var px3 = renderer.Readback(rt);
    CheckPixel(px3, 8, 32, 255, 0, 0, 255, "chunk 1 red survives chunk 2 (left (8, 32))");
    CheckPixel(px3, 56, 32, 0, 0, 255, 255, "chunk 2 blue still lands right (56, 32)");

    // Phase 4 — the next frame starts fresh (cursor reset): two blocks again, first
    // block must render at offset 0 without leftovers from the grown buffer.
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(green, Half(green, -16));
    renderer.End2D();
    renderer.Begin2D(camera);
    renderer.DrawSprite(red, Half(red, 16));
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var px4 = renderer.Readback(rt);
    CheckPixel(px4, 8, 32, 0, 255, 0, 255, "next frame: block 1 green at offset 0 (left (8, 32))");
    CheckPixel(px4, 56, 32, 255, 0, 0, 255, "next frame: block 2 red right (56, 32)");

    // visible hold: present the verified 64x64 target magnified (nearest) — watchable proof
    var showCam = new OrthoCamera2D
    {
        Position = new float2(256, 256),
        Zoom = 1f,
        PixelPerfect = false,
        ViewSize = new float2(512, 512),
    };
    var showTex = renderer.CreateTexture2D(64, 64, px4);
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

    Console.WriteLine($"MultiBlockSmoke OK ({checks} checks)");
}
finally
{
}
