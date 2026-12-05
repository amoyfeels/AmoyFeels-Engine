// WrapSmoke — texture wrap modes and mip chains (AmoyFeels.Render, Stage 4).
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../build/with-natives.sh dotnet run WrapSmoke.cs   (from smoke/)
//   ./build/with-natives.sh dotnet run smoke/WrapSmoke.cs   (from repo root)
//
// Headless-safe and deterministic: hidden window after surface creation, every assertion
// from Renderer.Readback (exact RGBA bytes). Exits with "WrapSmoke OK (N checks)".
//
// Proves, in order:
//   1. Repeat tiles the texture across a 4×4-UV sprite (16 px tiles) — and the same pixel
//      is a DIFFERENT colour under ClampToEdge, so the addressing mode really decides
//   2. ClampToEdge holds the edge texel past the 0..1 range
//   3. Mip chains sample under minification: a checkerboard minified with mips ON reads
//      the box-filtered blend (128, 128, 0) at every mip level ≥ 1, while the identical
//      texture with mips OFF reads exact level-0 texels — the whole point of the toggle.
//      (The blend is uniform across levels ≥ 1, so the assert is immune to lod rounding.)

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels.Render;
using Brutal.GlfwApi;
using Brutal.Numerics;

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
        new GlfwWindow.CreateInfo { Title = "AmoyFeels WrapSmoke", Size = new int2(64, 64) }
    );

    using var renderer = new Renderer(window);
    window.Visible = false;

    // 2×2 quadrant texture: (0,0) red, (1,0) green, (0,1) blue, (1,1) white.
    var quad4 = new byte[2 * 2 * 4];
    void SetTexel(byte[] data, int texW, int x, int y, int r, int g, int b)
    {
        var i = (y * texW + x) * 4;
        data[i] = (byte)r;
        data[i + 1] = (byte)g;
        data[i + 2] = (byte)b;
        data[i + 3] = 255;
    }
    SetTexel(quad4, 2, 0, 0, 255, 0, 0);
    SetTexel(quad4, 2, 1, 0, 0, 255, 0);
    SetTexel(quad4, 2, 0, 1, 0, 0, 255);
    SetTexel(quad4, 2, 1, 1, 255, 255, 255);
    var tex = renderer.CreateTexture2D(2, 2, quad4);
    renderer.SetFilter(tex, TextureFilter.Nearest);

    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = true,
        ViewSize = new float2(64, 64),
    };

    var tiled = new Sprite2D
    {
        Position = new float2(0, 0),
        Size = new float2(64, 64),
        Color = new float4(1, 1, 1, 1),
        Origin = new float2(0.5f, 0.5f),
        Layer = 0,
        UvMin = new float2(0, 0),
        UvMax = new float2(4, 4),
    };

    // Phase 1 — Repeat: 16 px tiles, four whole texture repeats per axis.
    var rt = renderer.CreateRenderTarget(64, 64);
    renderer.SetWrap(tex, TextureWrap.Repeat);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(tex, tiled);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var px = renderer.Readback(rt);
    CheckPixel(px, 64, 4, 4, 255, 0, 0, 255, "Repeat: tile (0,0) texel (0,0) is red");
    CheckPixel(px, 64, 12, 4, 0, 255, 0, 255, "Repeat: tile (0,0) texel (1,0) is green");
    CheckPixel(px, 64, 4, 12, 0, 0, 255, 255, "Repeat: tile (0,0) texel (0,1) is blue");
    CheckPixel(px, 64, 12, 12, 255, 255, 255, 255, "Repeat: tile (0,0) texel (1,1) is white");
    CheckPixel(px, 64, 20, 4, 255, 0, 0, 255, "Repeat: tile (1,0) repeats red at (20, 4)");
    CheckPixel(px, 64, 52, 4, 255, 0, 0, 255, "Repeat: tile (3,0) repeats red at (52, 4)");
    CheckPixel(px, 64, 63, 63, 255, 255, 255, 255, "Repeat: last tile's texel (1,1) is white at (63, 63)");

    // Phase 2 — ClampToEdge: same sprite, edge texels held past the range.
    renderer.SetWrap(tex, TextureWrap.ClampToEdge);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(tex, tiled);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    px = renderer.Readback(rt);
    CheckPixel(px, 64, 52, 4, 0, 255, 0, 255, "Clamp: (52, 4) holds the green edge column — not the repeat's red");
    CheckPixel(px, 64, 52, 28, 255, 255, 255, 255, "Clamp: (52, 28) holds the white corner texel");
    CheckPixel(px, 64, 4, 4, 255, 0, 0, 255, "Clamp: in-range sampling at (4, 4) is unchanged");

    // Phase 3 — mip chains. 8×8 1 px checkerboard: every mip level ≥ 1 box-filters to
    // (128, 128, 0); level 0 keeps exact red/green texels. Drawn minified into 2×2 px.
    var checker = new byte[8 * 8 * 4];
    for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
            SetTexel(checker, 8, x, y, (x + y) % 2 == 0 ? 255 : 0, (x + y) % 2 == 0 ? 0 : 255, 0);
    var mipTex = renderer.CreateTexture2D(8, 8, checker, mipmaps: true);
    var flatTex = renderer.CreateTexture2D(8, 8, checker);
    renderer.SetFilter(mipTex, TextureFilter.Nearest);
    renderer.SetFilter(flatTex, TextureFilter.Nearest);

    var tiny = new Sprite2D
    {
        Position = new float2(0, 0),
        Size = new float2(2, 2),
        Color = new float4(1, 1, 1, 1),
        Origin = new float2(0.5f, 0.5f),
        Layer = 0,
    };

    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(mipTex, tiny);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    px = renderer.Readback(rt);
    CheckPixel(px, 64, 31, 31, 128, 128, 0, 255, "mips ON: minified sample at (31, 31) is the box blend");
    CheckPixel(px, 64, 32, 32, 128, 128, 0, 255, "mips ON: minified sample at (32, 32) is the box blend");

    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rt, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(flatTex, tiny);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    px = renderer.Readback(rt);
    CheckPixel(px, 64, 31, 31, 255, 0, 0, 255, "mips OFF: level-0 texel (2,2) is exact red at (31, 31)");
    CheckPixel(px, 64, 32, 32, 255, 0, 0, 255, "mips OFF: level-0 texel (6,6) is exact red at (32, 32)");

    Console.WriteLine($"WrapSmoke OK ({checks} checks)");
}
finally
{
    Glfw.Terminate();
}
