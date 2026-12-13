/*
 * SdfTextShot — VISUAL proof of the SDF text pipeline (not a pass/fail smoke).
 *
 *   AMOYFEELS_SHOT=/tmp/sdf-text.png dotnet run smoke/SdfTextShot.cs
 *
 * Renders one SdfFont (baked at 24px) drawing:
 *   - the same string at 1x / 2x / 4x scales — a coverage-bitmap atlas blurs at 4x,
 *     the SDF shader's screen-space smoothing keeps the edges crisp
 *   - emoji through the color fallback chain (FT_LOAD_COLOR, premultiplied)
 *   - a wrapped paragraph, brand palette colors
 * Captures the swapchain at frame 3 (frame 1 bakes glyphs, frame 2's BeginFrame
 * uploads the pages) and saves the PNG.
 */
#:project ../src/AmoyFeels.Text/AmoyFeels.Text.csproj
#:project ../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj

using AmoyFeels;

VulkanBootstrap.EnsureLoaded();

var shotPath = Environment.GetEnvironmentVariable("AMOYFEELS_SHOT");
if (string.IsNullOrWhiteSpace(shotPath))
{
    Console.WriteLine("SdfTextShot OK (skipped — no AMOYFEELS_SHOT; set it to capture the showcase PNG)");
    return;
}

using var window = new AppWindow("SdfTextShot", new int2(1280, 720), resizable: false, appName: "AmoyFeels SdfTextShot");
using var renderer = new Renderer(window);
window.SetVisible(false);   // headless capture: hide after surface creation

using var font = new SdfFont(renderer,
    SystemFont.FindSystemFont() ?? throw new InvalidOperationException("No system font found."),
    24, SystemFont.FindEmojiFont());

var white = renderer.CreateTexture2D(1, 1, [255, 255, 255, 255]);
var bg = renderer.CreateTexture2D(1, 1, [0x13, 0x1B, 0x2B, 255]);   // #131B2B

var camera = new OrthoCamera2D
{
    Position = new float2(640, 360),
    Zoom = 1f,
    PixelPerfect = false,
    ViewSize = new float2(1280, 720),
};

var mint = new float4(0.812f, 0.918f, 0.878f, 1f);
var teal = new float4(0.357f, 0.569f, 0.639f, 1f);
var amber = new float4(0.914f, 0.769f, 0.416f, 1f);
var red = new float4(0.906f, 0.435f, 0.318f, 1f);
var dim = new float4(0.510f, 0.596f, 0.608f, 1f);

// screen y -> world y (720px view, y-up)
float2 At(float x, float screenY) => new(x, 720f - screenY);

void DrawShowcase()
{
    // headline (2x)
    font.DrawText("SDF text — crisp at ANY zoom", At(60, 40), 0, mint, layer: 1, scale: 2f);

    // the zoom proof: identical string, growing scale
    font.DrawText("zoom x1 — the quick brown fox jumps over the lazy dog", At(60, 150), 0, mint, layer: 1, scale: 1f);
    font.DrawText("zoom x2 — the quick brown fox jumps over the lazy dog", At(60, 220), 0, mint, layer: 1, scale: 2f);
    font.DrawText("zoom x4 — the quick brown fox jumps over the lazy dog", At(60, 360), 0, mint, layer: 1, scale: 4f);

    // emoji through the color fallback chain
    font.DrawText("emoji: 😀 🎮 🔥 💀 ✅ 🐙 ☕", At(60, 560), 0, amber, layer: 1, scale: 1.5f);

    // channel probe: 💙 (strong blue) and 💀 (neutral gray) drawn ISOLATED — the runfile
    // samples each glyph region's average RGB from the capture. 💙 must stay blue-heavy;
    // 💀 must stay neutral. A warm 💀 with a warm 💙 = gamma issue; warm 💙 + neutral
    // 💀 = channel swap; both neutral = the artwork is just warm.
    font.DrawText("💙", At(1000, 600), 0, new float4(1, 1, 1, 1), layer: 1, scale: 2f);
    font.DrawText("💀", At(1300, 600), 0, new float4(1, 1, 1, 1), layer: 1, scale: 2f);

    // wrapped paragraph + palette colors
    font.DrawText(
        "The old pipeline rasterised ASCII 32..126 into gray coverage bitmaps and " +
        "magnified them at the camera's zoom. This atlas stores signed distances " +
        "(FreeType's outline-based SDF), and the shader smooths by screen-space " +
        "derivative — sharp at every scale, any codepoint, any font.",
        At(60, 620), 560, dim, layer: 1);
    font.DrawText("teal accent", At(700, 620), 0, teal, layer: 1, scale: 1.2f);
    font.DrawText("amber warn", At(700, 660), 0, amber, layer: 1, scale: 1.2f);
    font.DrawText("rust error", At(700, 700), 0, red, layer: 1, scale: 1.2f);
}

FrameCapture? capture = null;
for (var frame = 1; frame <= 3 && capture is null; frame++)
{
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.Begin2D(camera);

    renderer.DrawSprite(bg, new Sprite2D { Position = new float2(0, 720), Size = new float2(1280, 720) });
    DrawShowcase();

    renderer.End2D();
    if (frame == 3)
        capture = renderer.CaptureFrame();   // records into this frame's submission
    renderer.EndFrame();

    var m = font.MeasureText("Hello", 0);
    Console.WriteLine($"frame {frame}: measure 'Hello' = {m.X:F1}x{m.Y:F1}");
}

capture!.SavePng(shotPath);
var px = capture.Pixels();
var distinct = 0;
for (var i = 0; i < px.Length; i += 4)
    if (px[i] != 0x13 || px[i + 1] != 0x1B || px[i + 2] != 0x2B)
        distinct++;
Console.WriteLine($"capture {capture.Width}x{capture.Height}: {distinct} non-background pixels");

// channel probe sampling: average the RGB over each isolated glyph's region
// (screen ~960-1450 x 520-760 => Retina 2x => capture pixels). Alpha > 100 = glyph.
void ProbeRegion(string what, int cxScreen, int cyScreen)
{
    var cx = cxScreen * 2;
    var cy = cyScreen * 2;
    long r = 0, g = 0, b = 0, n = 0;
    for (var dy = -90; dy <= 90; dy += 2)
        for (var dx = -90; dx <= 90; dx += 2)
        {
            var i = ((cy + dy) * capture.Width + (cx + dx)) * 4;
            if (i + 3 >= px.Length || px[i + 3] <= 100) continue;
            r += px[i]; g += px[i + 1]; b += px[i + 2]; n++;
        }
    if (n == 0) { Console.WriteLine($"  {what}: NO GLYPH PIXELS FOUND (check position)"); return; }
    Console.WriteLine($"  {what}: avg R={r / n:F0} G={g / n:F0} B={b / n:F0} over {n} px " +
        $"(B>R = pipeline honest; R>B = channel swap)");
}
ProbeRegion("💙 blue heart", 1100, 690);
ProbeRegion("💀 skull (neutral control)", 1400, 690);

Console.WriteLine($"SdfTextShot saved: {shotPath}");
Console.WriteLine($"SdfTextShot saved: {shotPath}");
