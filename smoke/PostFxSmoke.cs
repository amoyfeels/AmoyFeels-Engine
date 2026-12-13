// PostFxSmoke — the post-processing chain (AmoyFeels.Render, Stage 2 of the 2D gap work).
//
// Run (from repo root):
//   ./build/with-natives.sh dotnet run smoke/PostFxSmoke.cs
//
// Deterministic effect-math assertions via Renderer.Readback (see RenderTargetSmoke for
// the hidden-window pattern): a uniform mid-grey scene is pushed through the effects and
// the resulting pixels are checked against the documented shader math.
//
// Proves:
//   1. Vignette: centre keeps its brightness, the corner is much darker (corner < centre/2)
//   2. ColourGrade: +0.15 brightness lifts mid-grey by ~38/255 (centre in a tight band)
//   3. Chain [grade, vignette] composes in order — grade applied, then vignette on top
//      (centre ≈ graded value, corner dark)

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels;
using Brutal.GlfwApi;

var checks = 0;

void CheckBand(byte[] px, int width, int x, int y, int lo, int hi, string what)
{
    var v = px[(y * width + x) * 4];
    if (v < lo || v > hi)
        throw new Exception($"CHECK FAILED: {what} — luminance {v} at ({x}, {y}) outside [{lo}, {hi}]");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

try
{

    using var window = new AppWindow("AmoyFeels PostFxSmoke", new int2(512, 512));

    using var renderer = new Renderer(window);

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

    using var fx = new PostFx(renderer, 64, 64);

    // Mid-grey scene at an exact 8-bit value (128/255 has no rounding ambiguity at ±3).
    var grey = new float4(128f / 255f, 128f / 255f, 128f / 255f, 1f);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(fx.Scene, clearColor: grey);
    renderer.EndTarget();
    renderer.EndFrame();

    // Phase 1 — vignette alone. intensity 1, radius 0.5, softness 0.5: shade ≈ 1 at the
    // centre (d ≈ 0), ≈ 0 at the corners (d ≈ 0.66 > radius).
    var rtV = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(PostFxKind.Vignette, PostFxParams.Vignette(1f, 0.5f, 0.5f), rtV);
    renderer.EndFrame();
    var pxV = renderer.Readback(rtV);
    CheckBand(pxV, 64, 32, 32, 124, 132, "vignette keeps the centre bright (≈128)");
    CheckBand(pxV, 64, 2, 2, 0, 64, "vignette darkens the corner (< centre/2)");

    // Phase 2 — colour grade alone: brightness +0.15 → mid-grey 128 ≈ 166.
    var rtG = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(PostFxKind.ColorGrade, PostFxParams.ColorGrade(0.15f, 1f, 1f), rtG);
    renderer.EndFrame();
    var pxG = renderer.Readback(rtG);
    CheckBand(pxG, 64, 32, 32, 162, 170, "grade +0.15 brightness lifts mid-grey to ≈166");

    // Phase 3 — chain [grade, vignette]: centre ≈ graded value (vignette ≈ 1 there),
    // corner dark (vignette ≈ 0 there). Proves effects compose in the given order.
    var rtC = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(
        [
            new PostFxEffect(PostFxKind.ColorGrade, PostFxParams.ColorGrade(0.15f, 1f, 1f)),
            new PostFxEffect(PostFxKind.Vignette, PostFxParams.Vignette(1f, 0.5f, 0.5f)),
        ],
        rtC
    );
    renderer.EndFrame();
    var pxC = renderer.Readback(rtC);
    CheckBand(pxC, 64, 32, 32, 161, 170, "chain centre ≈ graded brightness (order kept)");
    CheckBand(pxC, 64, 2, 2, 0, 82, "chain corner is dark (vignette over the grade)");

    // Phase 4 — the colour contract through the WHOLE chain: an uploaded orange texture
    // (255, 64, 0 — R/B-swap AND sRGB-encode both fingerprint this value) drawn through
    // the 2D path into the scene, then through a neutral grade. Every stage must keep the
    // channels and values (regression for the driver-divergent colour-path class).
    var orange = new byte[2 * 2 * 4];
    for (var i = 0; i < orange.Length; i += 4)
    {
        orange[i] = 255;
        orange[i + 1] = 64;
        orange[i + 3] = 255;
    }
    var orangeTex = renderer.CreateTexture2D(2, 2, orange);
    renderer.SetFilter(orangeTex, TextureFilter.Nearest);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(fx.Scene, clearColor: new float4(0, 0, 0, 1));
    renderer.Begin2D(new OrthoCamera2D { Position = new float2(0, 0), Zoom = 1, ViewSize = new float2(64, 64) });
    renderer.DrawSprite(orangeTex, new Sprite2D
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
    var rtR = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(PostFxKind.ColorGrade, PostFxParams.ColorGrade(0f, 1f, 1f), rtR);
    renderer.EndFrame();
    var pxR = renderer.Readback(rtR);
    var iR = (32 * 64 + 32) * 4;
    var okR = pxR[iR] >= 253 && pxR[iR + 1] is >= 61 and <= 67 && pxR[iR + 2] <= 3 && pxR[iR + 3] == 255;
    if (!okR)
        throw new Exception(
            $"CHECK FAILED: orange survives upload → 2D → postfx — expected (255±2, 64±3, 0±3, 255), got ({pxR[iR]}, {pxR[iR + 1]}, {pxR[iR + 2]}, {pxR[iR + 3]})");
    checks++;
    Console.WriteLine("  ok: orange survives upload → 2D → postfx (channel contract)");

    // visible hold: present the verified 64x64 target magnified (nearest) — watchable proof
    var showCam = new OrthoCamera2D
    {
        Position = new float2(256, 256),
        Zoom = 1f,
        PixelPerfect = false,
        ViewSize = new float2(512, 512),
    };
    var showTex = renderer.CreateTexture2D(64, 64, pxR);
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

    Console.WriteLine($"PostFxSmoke OK ({checks} checks)");
}
finally
{
}
