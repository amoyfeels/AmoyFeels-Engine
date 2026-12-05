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

using AmoyFeels.Render;
using Brutal.GlfwApi;
using Brutal.Numerics;

var checks = 0;

void CheckBand(byte[] px, int width, int x, int y, int lo, int hi, string what)
{
    var v = px[(y * width + x) * 4];
    if (v < lo || v > hi)
        throw new Exception($"CHECK FAILED: {what} — luminance {v} at ({x}, {y}) outside [{lo}, {hi}]");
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
        new GlfwWindow.CreateInfo { Title = "AmoyFeels PostFxSmoke", Size = new int2(64, 64) }
    );

    using var renderer = new Renderer(window);
    window.Visible = false; // surface exists now — hide it again (headless run)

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

    Console.WriteLine($"PostFxSmoke OK ({checks} checks)");
}
finally
{
    Glfw.Terminate();
}
