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

    using var window = new AppWindow("AmoyFeels ShapeSmoke", new int2(512, 512));

    using var renderer = new Renderer(window);

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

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

    // Phase 5 — fractional radii (E2 regression): the fan math must be exact at any
    // positive radius. r=4.2 at world (16, 16) → screen (48, 16): the probe at dx=3 is
    // covered (3.54 < 4.2), dx=6 is not (6.5 > 4.2), and NOTHING lands outside the disc
    // (corner probes — screen-filling garbage was the fractional-radius failure mode).
    var rtE = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtE, clearColor: new float4(0, 0, 0, 1));
    renderer.Begin2D(camera);
    shapes.Circle(new float2(16, 16), 4.2f, green);
    shapes.Circle(new float2(0, 16), 2.75f, yellow);
    shapes.Circle(new float2(-15.5f, 15.5f), 0.5f, blue);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var pxE = renderer.Readback(rtE);
    CheckPixel(pxE, 48, 16, 0, 255, 0, 255, "r=4.2 centre is lit");
    CheckPixel(pxE, 51, 16, 0, 255, 0, 255, "r=4.2 covers dx=3 (3.54 < 4.2)");
    CheckPixel(pxE, 54, 16, 0, 0, 0, 255, "r=4.2 stops before dx=6 (6.5 > 4.2)");
    CheckPixel(pxE, 32, 16, 255, 255, 0, 255, "r=2.75 centre is lit");
    CheckPixel(pxE, 35, 16, 0, 0, 0, 255, "r=2.75 stops before dx=3 (3.54 > 2.75)");
    CheckPixel(pxE, 16, 16, 0, 0, 255, 255, "r=0.5 dot covers its centre pixel");
    CheckPixel(pxE, 19, 16, 0, 0, 0, 255, "r=0.5 dot stops within 2px");
    CheckPixel(pxE, 0, 0, 0, 0, 0, 255, "fractional discs are bounded (corner 0,0 clear)");
    CheckPixel(pxE, 63, 0, 0, 0, 0, 255, "fractional discs are bounded (corner 63,0 clear)");
    CheckPixel(pxE, 0, 63, 0, 0, 0, 255, "fractional discs are bounded (corner 0,63 clear)");
    CheckPixel(pxE, 63, 63, 0, 0, 0, 255, "fractional discs are bounded (corner 63,63 clear)");

    // Phase 6 — the P7 game repro: fractional radius WITH a high segment count (the
    // call sites passed a layer in the segments slot). 650 segments must stay bounded.
    var rtF = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(rtF, clearColor: new float4(0, 0, 0, 1));
    renderer.Begin2D(camera);
    shapes.Circle(new float2(16, 16), 4.2f, red, 650);
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    var pxF = renderer.Readback(rtF);
    CheckPixel(pxF, 48, 16, 255, 0, 0, 255, "r=4.2 segments=650 centre is lit");
    CheckPixel(pxF, 54, 16, 0, 0, 0, 255, "r=4.2 segments=650 stops before dx=6");
    CheckPixel(pxF, 0, 0, 0, 0, 0, 255, "segments=650 fan is bounded (corner 0,0 clear)");
    CheckPixel(pxF, 63, 63, 0, 0, 0, 255, "segments=650 fan is bounded (corner 63,63 clear)");

    // Phase 7 — validation: non-finite input is rejected loudly (NaN corners used to
    // rasterize as screen-filling garbage).
    static void ExpectCircleThrow(Action act, string what, ref int checks)
    {
        try
        {
            act();
            throw new Exception($"CHECK FAILED: {what} — no exception thrown");
        }
        catch (ArgumentOutOfRangeException)
        {
            checks++;
            Console.WriteLine($"  ok: {what}");
        }
    }

    var nan = float.NaN;
    ExpectCircleThrow(() => shapes.Circle(new float2(16, 16), nan, red), "NaN radius is rejected", ref checks);
    ExpectCircleThrow(() => shapes.Circle(new float2(16, 16), float.PositiveInfinity, red), "infinite radius is rejected", ref checks);
    ExpectCircleThrow(() => shapes.Circle(new float2(nan, 16), 4f, red), "NaN centre is rejected", ref checks);
    ExpectCircleThrow(() => shapes.Circle(new float2(16, 16), -1f, red), "negative radius is rejected", ref checks);

    // visible hold: present the verified 64x64 target magnified (nearest) — watchable proof
    var showCam = new OrthoCamera2D
    {
        Position = new float2(256, 256),
        Zoom = 1f,
        PixelPerfect = false,
        ViewSize = new float2(512, 512),
    };
    // rtC = the filled blue circle — visually obvious; rtD (thin ring) reads as empty
    var showTex = renderer.CreateTexture2D(64, 64, pxC);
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

    Console.WriteLine($"ShapeSmoke OK ({checks} checks)");
}
finally
{
}
