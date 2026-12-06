// PickSmoke — OrthoCamera2D world<->screen mapping and Pick2D hit-testing (Stage 3 of the
// 2D gap work). Pure math: no window, no GPU, runs everywhere including CI.
//
// Run:
//   ../build/with-natives.sh dotnet run PickSmoke.cs   (from smoke/)
//   ./build/with-natives.sh dotnet run smoke/PickSmoke.cs   (from repo root)
//
// Probes, in order:
//   1. known anchor mappings at zoom 1 and 2 (camera centre, right edge, top edge)
//   2. ScreenToWorld is the exact inverse of WorldToScreen (round-trip within 1e-3)
//   3. PixelPerfect rounds the zoom the same way Begin2D does (EffectiveZoom)
//   4. Pick2D.Hit honours Origin pivots (centre anchor and top-left anchor)
//   5. Pick2D.Topmost picks by draw order (layer first, then call order)

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels.Render;
using AmoyFeels.Numerics;

var checks = 0;

void Check(bool ok, string what)
{
    if (!ok)
        throw new Exception($"CHECK FAILED: {what}");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

void CheckNear(float actual, float expected, string what)
{
    if (MathF.Abs(actual - expected) > 1e-3f)
        throw new Exception($"CHECK FAILED: {what} — expected {expected}, got {actual}");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

var cam = new OrthoCamera2D
{
    Position = new float2(0, 0),
    Zoom = 1,
    ViewSize = new float2(16, 9),
};
var window = new float2(1920, 1080);

var centre = cam.WorldToScreen(new float2(0, 0), window);
CheckNear(centre.X, 960, "world centre maps to window centre (x)");
CheckNear(centre.Y, 540, "world centre maps to window centre (y)");

var right = cam.WorldToScreen(new float2(8, 0), window);
CheckNear(right.X, 1920, "world right edge maps to window right edge");

var top = cam.WorldToScreen(new float2(0, 4.5f), window);
CheckNear(top.Y, 0, "world top (Y-up) maps to screen y = 0");

cam.Zoom = 2;
var zoomed = cam.WorldToScreen(new float2(4, 0), window);
CheckNear(zoomed.X, 1920, "zoom 2 halves the visible world: (4, 0) reaches the right edge");

var samples = new (float2 World, float2 Window)[]
{
    (new float2(3.25f, -1.75f), new float2(1920, 1080)),
    (new float2(-7.5f, 4.4f), new float2(800, 600)),
    (new float2(0.001f, 0.002f), new float2(64, 64)),
};
foreach (var (world, size) in samples)
{
    var roundTrip = cam.ScreenToWorld(cam.WorldToScreen(world, size), size);
    CheckNear(roundTrip.X, world.X, $"round-trip x is exact at ({size.X}x{size.Y})");
    CheckNear(roundTrip.Y, world.Y, $"round-trip y is exact at ({size.X}x{size.Y})");
}

var pp = new OrthoCamera2D { PixelPerfect = true, Zoom = 1.4f, ViewSize = new float2(16, 9) };
CheckNear(pp.EffectiveZoom, 1, "PixelPerfect rounds zoom 1.4 down to 1");
pp.Zoom = 2.6f;
CheckNear(pp.EffectiveZoom, 3, "PixelPerfect rounds zoom 2.6 up to 3");
pp.Zoom = 0.4f;
CheckNear(pp.EffectiveZoom, 1, "PixelPerfect clamps a rounded-out zoom to 1");
var ppSmooth = new OrthoCamera2D { PixelPerfect = false, Zoom = 1.4f, ViewSize = new float2(16, 9) };
CheckNear(ppSmooth.EffectiveZoom, 1.4f, "non-pixel-perfect keeps the fractional zoom");

var centred = new Sprite2D { Position = new float2(0, 0), Size = new float2(2, 2), Origin = new float2(0.5f, 0.5f) };
Check(Pick2D.Hit(in centred, new float2(0, 0)), "centred sprite: centre hits");
Check(Pick2D.Hit(in centred, new float2(0.9f, -0.9f)), "centred sprite: corner-adjacent point hits");
Check(!Pick2D.Hit(in centred, new float2(1.1f, 0)), "centred sprite: past the right edge misses");
Check(!Pick2D.Hit(in centred, new float2(0, 1.1f)), "centred sprite: past the top edge misses");

var topLeft = new Sprite2D { Position = new float2(0, 0), Size = new float2(2, 2), Origin = new float2(0, 0) };
Check(Pick2D.Hit(in topLeft, new float2(1.5f, -1.5f)), "top-left anchored sprite hangs right-down in Y-up world");
Check(!Pick2D.Hit(in topLeft, new float2(-0.5f, -1)), "top-left anchored sprite: left of the anchor misses");
Check(!Pick2D.Hit(in topLeft, new float2(1, 0.5f)), "top-left anchored sprite: above the anchor misses");

var a = new Sprite2D { Position = new float2(0, 0), Size = new float2(2, 2), Origin = new float2(0.5f, 0.5f), Layer = 0 };
var b = new Sprite2D { Position = new float2(0, 0), Size = new float2(2, 2), Origin = new float2(0.5f, 0.5f), Layer = 1 };
var c = new Sprite2D { Position = new float2(0, 0), Size = new float2(2, 2), Origin = new float2(0.5f, 0.5f), Layer = 0 };

Check(Pick2D.Topmost(new[] { a, a }, new float2(0, 0)) == 1, "same layer: later call order wins");
Check(Pick2D.Topmost(new[] { a, b, c }, new float2(0, 0)) == 1, "higher layer beats later call order");
Check(Pick2D.Topmost(new[] { a, b, c }, new float2(9, 9)) == -1, "empty point picks nothing");
Check(Pick2D.TryPick(new[] { a, b, c }, new float2(0, 0), out var index, out var picked), "TryPick finds the overlap");
Check(index == 1 && picked.Layer == 1, "TryPick returns the topmost sprite");
Check(!Pick2D.TryPick(new[] { a }, new float2(9, 9), out _, out _), "TryPick reports a miss");

Console.WriteLine($"PickSmoke OK ({checks} checks)");
