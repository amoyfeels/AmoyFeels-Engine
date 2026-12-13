// BlurSmoke — the PostFx Blur effect (separable 2-pass Gaussian): the money-focus
// composure primitive (world soft behind a sharp count layer).
//
// Run (from repo root):
//   ./build/with-natives.sh dotnet run smoke/BlurSmoke.cs
//
// A hard edge (left half red, right half blue) goes through the chain; the pixels
// are checked against the documented behaviour:
//   1. Control (no blur): the seam stays pixel-exact — red|blue at columns 31|32
//   2. Blur(3): the seam becomes a smooth band — monotonic, many distinct values,
//      pixels far from the seam stay pure
//   3. Radius 8 blurs measurably wider than radius 3 (the 20–80% band)
//   4. Composes with a grade in one Apply (blur+desaturate greyscales AND blurs),
//      with the blur first OR last in the list (pass indexing)
//   5. Order follows the list: [Vignette, Blur] smears the vignette (corner brighter)
//      while [Blur, Vignette] keeps it crisp (corner keeps its formula value)

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using AmoyFeels;
using Brutal.GlfwApi;

var checks = 0;

void Check(bool ok, string what)
{
    if (!ok) throw new Exception($"CHECK FAILED: {what}");
    checks++;
    Console.WriteLine($"  ok: {what}");
}

byte R(byte[] px, int w, int x, int y) => px[(y * w + x) * 4];

// the 20–80% transition band of the red→blue seam, in columns
int BandWidth(byte[] px, int w, int y)
{
    var n = 0;
    for (var x = 0; x < w; x++)
    {
        var r = R(px, w, x, y);
        if (r > 51 && r < 205) n++;
    }
    return n;
}

try
{

    using var window = new AppWindow("AmoyFeels BlurSmoke", new int2(512, 512));

    using var renderer = new Renderer(window);

    window.OnKey += (key, _, action, _, _) =>
    {
        if (key == Key.Escape && action == 1)
            window.RequestClose();
    };

    using var fx = new PostFx(renderer, 64, 64);

    // The scene: a hard vertical seam — left half red, right half blue (a 2×2 white
    // texture tinted per sprite, like CaptureSmoke's red half-sprite).
    var whiteRgba = new byte[2 * 2 * 4];
    for (var i = 0; i < whiteRgba.Length; i += 4)
    {
        whiteRgba[i] = 255;
        whiteRgba[i + 1] = 255;
        whiteRgba[i + 2] = 255;
        whiteRgba[i + 3] = 255;
    }
    var white = renderer.CreateTexture2D(2, 2, whiteRgba);
    renderer.SetFilter(white, TextureFilter.Nearest);
    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        PixelPerfect = true,
        ViewSize = new float2(64, 64),
    };

    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(fx.Scene, clearColor: new float4(0f, 0f, 0f, 1f));
    renderer.Begin2D(camera);
    renderer.DrawSprite(white, new Sprite2D
    {
        Position = new float2(-16, 0),
        Size = new float2(32, 64),
        Color = new float4(1f, 0f, 0f, 1f),
        Origin = new float2(0.5f, 0.5f),
        Layer = 0,
    });
    renderer.DrawSprite(white, new Sprite2D
    {
        Position = new float2(16, 0),
        Size = new float2(32, 64),
        Color = new float4(0f, 0f, 1f, 1f),
        Origin = new float2(0.5f, 0.5f),
        Layer = 0,
    });
    renderer.End2D();
    renderer.EndTarget();
    renderer.EndFrame();

    // Phase 1 — control (no blur): the seam is pixel-exact.
    var px0 = renderer.Readback(fx.Scene);
    Check(R(px0, 64, 8, 32) == 255, "control: left half is pure red");
    Check(R(px0, 64, 31, 32) == 255, "control: last red column is exact (seam at 31|32)");
    Check(R(px0, 64, 32, 32) == 0, "control: first blue column is exact (red channel 0)");
    Check(R(px0, 64, 55, 32) == 0, "control: right half has no red");
    Check(px0[(32 * 64 + 55) * 4 + 2] == 255, "control: right half is pure blue");

    // Phase 2 — Blur(3): smooth monotonic band, purity away from the seam.
    var rt3 = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(PostFxKind.Blur, PostFxParams.Blur(3f), rt3);
    renderer.EndFrame();
    var px3 = renderer.Readback(rt3);
    Check(Math.Abs(R(px3, 64, 4, 32) - 255) <= 2, "blur(3): far-left stays pure red");
    Check(R(px3, 64, 59, 32) <= 2, "blur(3): far-right stays pure (no red)");
    var mix = R(px3, 64, 30, 32);
    Check(mix > 30 && mix < 225, $"blur(3): near-seam column is a mix (red={mix})");
    var rises = 0;
    for (var x = 24; x < 40; x++)
    {
        if (R(px3, 64, x + 1, 32) > R(px3, 64, x, 32) + 2) rises++;
    }
    Check(rises == 0, "blur(3): band is monotonic (red never rises going right)");
    var distinct = new HashSet<byte>();
    for (var x = 22; x < 42; x++) distinct.Add(R(px3, 64, x, 32));
    Check(distinct.Count >= 8, $"blur(3): band is smooth ({distinct.Count} distinct values across the seam)");
    var w3 = BandWidth(px3, 64, 32);

    // Phase 3 — radius 8 blurs measurably wider.
    var rt8 = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(PostFxKind.Blur, PostFxParams.Blur(8f), rt8);
    renderer.EndFrame();
    var px8 = renderer.Readback(rt8);
    var w8 = BandWidth(px8, 64, 32);
    Console.WriteLine($"  band widths: radius 3 = {w3} columns, radius 8 = {w8} columns");
    Check(w8 >= w3 + 8, $"blur(8) band ({w8}) is measurably wider than blur(3) ({w3})");

    // Phase 4 — composition, blur in either list position (pass indexing).
    var rtGF = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(
        [
            new PostFxEffect(PostFxKind.Blur, PostFxParams.Blur(3f)),
            new PostFxEffect(PostFxKind.ColorGrade, PostFxParams.ColorGrade(0f, 1f, 0f)),
        ],
        rtGF
    );
    renderer.EndFrame();
    var pxGF = renderer.Readback(rtGF);
    var g1 = pxGF[(32 * 64 + 30) * 4];
    Check(Math.Abs(g1 - pxGF[(32 * 64 + 30) * 4 + 1]) <= 3 && Math.Abs(pxGF[(32 * 64 + 30) * 4 + 1] - pxGF[(32 * 64 + 30) * 4 + 2]) <= 3,
        "blur→grade: seam is greyscale (desaturation ran)");
    Check(BandWidth(pxGF, 64, 32) >= 6, "blur→grade: seam is still blurred (band present)");

    var rtFG = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(
        [
            new PostFxEffect(PostFxKind.ColorGrade, PostFxParams.ColorGrade(0f, 1f, 0f)),
            new PostFxEffect(PostFxKind.Blur, PostFxParams.Blur(3f)),
        ],
        rtFG
    );
    renderer.EndFrame();
    var pxFG = renderer.Readback(rtFG);
    var g2 = pxFG[(32 * 64 + 30) * 4];
    Check(Math.Abs(g2 - pxFG[(32 * 64 + 30) * 4 + 1]) <= 3 && Math.Abs(pxFG[(32 * 64 + 30) * 4 + 1] - pxFG[(32 * 64 + 30) * 4 + 2]) <= 3,
        "grade→blur: seam is greyscale (blur last still indexes right)");
    Check(BandWidth(pxFG, 64, 32) >= 6, "grade→blur: seam is blurred (blur-last pass ran)");
    Check(Math.Abs(g1 - g2) <= 6, $"blur/grade commute on the seam (both ≈ {g1}/{g2})");

    // Phase 5 — order is observable with a position-dependent effect: vignette. Its
    // frontier (darkening starts at 0.75 − 0.35) straddles the corner's blur taps, so
    // the two orders separate clearly: [Blur, Vignette] applies the vignette last and
    // the corner keeps its formula shade; [Vignette, Blur] smears the frontier and the
    // corner mixes brighter neighbours in.
    var rtBV = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(
        [
            new PostFxEffect(PostFxKind.Blur, PostFxParams.Blur(3f)),
            new PostFxEffect(PostFxKind.Vignette, PostFxParams.Vignette(1f, 0.75f, 0.35f)),
        ],
        rtBV
    );
    renderer.EndFrame();
    var pxBV = renderer.Readback(rtBV);

    var rtVB = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    fx.Apply(
        [
            new PostFxEffect(PostFxKind.Vignette, PostFxParams.Vignette(1f, 0.75f, 0.35f)),
            new PostFxEffect(PostFxKind.Blur, PostFxParams.Blur(3f)),
        ],
        rtVB
    );
    renderer.EndFrame();
    var pxVB = renderer.Readback(rtVB);

    var cBV = R(pxBV, 64, 2, 2);
    var cVB = R(pxVB, 64, 2, 2);
    Console.WriteLine($"  corner red: [Blur,Vignette]={cBV}  [Vignette,Blur]={cVB}");
    Check(cBV >= 20 && cBV <= 60, $"order: [Blur, Vignette] keeps the vignette crisp (corner={cBV}, its formula shade)");
    Check(cVB > cBV + 6, $"order: [Vignette, Blur] smears the vignette (corner={cVB} > {cBV}+6)");

    // visible hold: present the verified 64x64 target magnified (nearest) — watchable proof
    var showCam = new OrthoCamera2D
    {
        Position = new float2(256, 256),
        Zoom = 1f,
        PixelPerfect = false,
        ViewSize = new float2(512, 512),
    };
    var showTex = renderer.CreateTexture2D(64, 64, pxFG);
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

    Console.WriteLine($"BlurSmoke OK ({checks} checks)");
}
finally
{
}
