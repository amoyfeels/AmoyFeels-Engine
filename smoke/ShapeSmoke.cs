// ShapeSmoke — ShapeBatch geometry through the sprite batch (AmoyFeels.Render, Stage 3 of
// the 2D gap work).
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../build/with-natives.sh dotnet run ShapeSmoke.cs   (from smoke/)
//   ./build/with-natives.sh dotnet run smoke/ShapeSmoke.cs   (from repo root)
//
// Headless-safe and deterministic: the window starts visible (MoltenVK refuses hidden
// windows at surface creation) and is HIDDEN the moment the renderer exists; every
// assertion comes from Renderer.Readback (exact RGBA bytes) at probe pixels whose centres
// never sit on a shape edge (world units = texels: camera ViewSize = target size, zoom 1,
// PixelPerfect off so corners map continuously). Exits itself with "ShapeSmoke OK (N
// checks)".
//
// Probes, in order:
//   1. filled rect covers exactly its screen region (right/bottom edge pixels flip to clear)
//   2. line thickness band: centre and both rim rows lit, one row past each rim clear
//   3. circle fill: centre and mid-radius lit, outside clear
//   4. circle outline: ring lit, centre hole and outside clear

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels.Render;
using Brutal.GlfwApi;
using Brutal.Numerics;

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
        new GlfwWindow.CreateInfo { Title = "AmoyFeels ShapeSmoke", Size = new int2(64, 64) }
    );

    using var renderer = new Renderer(window);
    window.Visible = false;

    var shapes = new ShapeBatch(renderer);
    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = false,
        ViewSize = new float2(64, 64),
    };

    var red = new float4(1, 0, 0, 1);
    var green = new float4(0, 1, 0, 1);
    var blue = new float4(0, 0, 1, 1);
    var yellow = new float4(1, 1, 0, 1);

    // Phase 1 — filled rect. World rect (-32, 0)-(0, 32) maps to screen x [0, 32], y [0, 32]
    // (world Y-up → screen Y-down), so the region is the top-left quadrant and its right and
    // bottom edges land exactly on the pixel boundary at 32.
    var rtA = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtA, clearColor: new float4(0, 0, 0, 1));
    renderer.Begin2D(camera);
    shapes.Rect(new float2(-32, 0), new float2(0, 32), red);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var pxA = renderer.Readback(rtA);
    CheckPixel(pxA, 16, 16, 255, 0, 0, 255, "rect interior is lit");
    CheckPixel(pxA, 31, 16, 255, 0, 0, 255, "rect last inside column is lit");
    CheckPixel(pxA, 16, 31, 255, 0, 0, 255, "rect last inside row is lit");
    CheckPixel(pxA, 32, 16, 0, 0, 0, 255, "first column past the rect edge is clear");
    CheckPixel(pxA, 16, 32, 0, 0, 0, 255, "first row past the rect edge is clear");
    CheckPixel(pxA, 48, 48, 0, 0, 0, 255, "opposite quadrant is clear");

    // Phase 2 — line thickness band. Horizontal world line y = -16 (screen y = 48), thickness
    // 4 → the band covers screen y [46, 50]; rows 46..49 light up, rows 45 and 50 sit just
    // past each rim.
    var rtB = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtB, clearColor: new float4(0, 0, 0, 1));
    renderer.Begin2D(camera);
    shapes.Line(new float2(-32, -16), new float2(32, -16), 4, green);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var pxB = renderer.Readback(rtB);
    CheckPixel(pxB, 32, 48, 0, 255, 0, 255, "line centre row is lit");
    CheckPixel(pxB, 32, 46, 0, 255, 0, 255, "line top rim row is lit");
    CheckPixel(pxB, 32, 49, 0, 255, 0, 255, "line bottom rim row is lit");
    CheckPixel(pxB, 32, 45, 0, 0, 0, 255, "row above the band is clear");
    CheckPixel(pxB, 32, 50, 0, 0, 0, 255, "row below the band is clear");

    // Phase 3 — circle fill. World centre (-16, 16) → screen (16, 16), radius 8, 64-gon.
    var rtC = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtC, clearColor: new float4(0, 0, 0, 1));
    renderer.Begin2D(camera);
    shapes.Circle(new float2(-16, 16), 8, blue, 64);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var pxC = renderer.Readback(rtC);
    CheckPixel(pxC, 16, 16, 0, 0, 255, 255, "circle centre is lit");
    CheckPixel(pxC, 17, 17, 0, 0, 255, 255, "circle interior is lit");
    CheckPixel(pxC, 16, 10, 0, 0, 255, 255, "circle mid-radius is lit");
    CheckPixel(pxC, 25, 16, 0, 0, 0, 255, "past the radius is clear");

    // Phase 4 — circle outline. World centre (16, 16) → screen (48, 16), radius 8, thickness 2
    // → ring band covers radii 7..9; the centre hole and far field stay clear.
    var rtD = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtD, clearColor: new float4(0, 0, 0, 1));
    renderer.Begin2D(camera);
    shapes.CircleOutline(new float2(16, 16), 8, 2, yellow, 64);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var pxD = renderer.Readback(rtD);
    CheckPixel(pxD, 48, 8, 255, 255, 0, 255, "ring top is lit");
    CheckPixel(pxD, 43, 9, 255, 255, 0, 255, "ring off-axis point is lit");
    CheckPixel(pxD, 48, 16, 0, 0, 0, 255, "outline centre hole is clear");
    CheckPixel(pxD, 48, 26, 0, 0, 0, 255, "outside the ring is clear");

    Console.WriteLine($"ShapeSmoke OK ({checks} checks)");
}
finally
{
    Glfw.Terminate();
}
