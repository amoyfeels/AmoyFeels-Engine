// CaptureSmoke — in-game screenshots: the PNG encoder (AmoyFeels.Packs.Png), the
// render-target → PNG glue and the frame backbuffer capture (AmoyFeels.Render
// RendererCapture / FrameCapture).
//
// Run on Apple silicon (GLFW's dlopen can't find Homebrew's libvulkan):
//   ../build/with-natives.sh dotnet run CaptureSmoke.cs   (from smoke/)
//   ./build/with-natives.sh dotnet run smoke/CaptureSmoke.cs   (from repo root)
//
// Headless-safe and deterministic: the window starts visible and is HIDDEN the moment
// the renderer exists (MoltenVK refuses hidden windows at surface creation). PNG bytes
// are decoded back with an INDEPENDENT reader (System.IO.Compression.ZLibStream), so
// the encoder is never trusted against itself.
//
// Proves, in order:
//   1. Png.Encode on a known CPU pattern — magic bytes, IHDR shape, IDAT round-trip
//      (filter bytes 0, pixels byte-exact), IEND, determinism (two encodes identical).
//   2. GPU target path: a render target cleared to an exact colour, saved via
//      SaveTargetPng, decoded again — pixels byte-exact end to end.
//   3. Swapchain path: a real frame with a red half-sprite, CaptureFrame() after the
//      draws, EndFrame, then pixels — sane content (red where the sprite is, not all
//      zero) and FrameCapture.SavePng writes a readable file.

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:project ../src/AmoyFeels.Packs/AmoyFeels.Packs.csproj
#:package Ahwoo.Brutal.Glfw@2026.10.5
#:package Ahwoo.Brutal.Numerics@2026.10.2

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using AmoyFeels.Packs;
using AmoyFeels.Render;
using Brutal.GlfwApi;
using Brutal.Numerics;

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

// Independent PNG reader: walks the chunks, pulls IDAT out and inflates it with the
// BCL's zlib — different implementation than the encoder's compress2, so a green
// round-trip proves interoperability, not self-consistency.
(int Width, int Height, byte[] Raw) DecodePng(byte[] png)
{
    ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    Check(png.AsSpan(0, 8).SequenceEqual(signature), "PNG signature bytes");

    var pos = 8;
    var width = 0;
    var height = 0;
    byte[]? idat = null;
    var sawEnd = false;
    while (pos + 12 <= png.Length)
    {
        var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
        var type = Encoding.ASCII.GetString(png, pos + 4, 4);
        var data = png.AsSpan(pos + 8, length);
        if (type == "IHDR")
        {
            width = BinaryPrimitives.ReadInt32BigEndian(data);
            height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(4));
            Check(data[8] == 8 && data[9] == 6, "IHDR is 8-bit truecolour with alpha");
        }
        else if (type == "IDAT")
        {
            idat = data.ToArray();
        }
        else if (type == "IEND")
        {
            sawEnd = true;
            break;
        }

        pos += 12 + length;
    }

    Check(sawEnd, "IEND chunk present");
    Check(idat is not null, "IDAT chunk present");

    using var compressed = new MemoryStream(idat!);
    using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
    using var raw = new MemoryStream();
    zlib.CopyTo(raw);
    var bytes = raw.ToArray();
    Check(bytes.Length == height * (1 + width * 4), $"scanline stream is height * (1 + width * 4) = {height * (1 + width * 4)} bytes");
    return (width, height, bytes);
}

// Strips the filter bytes and returns the pixel payload (width * height * 4 bytes).
byte[] StripFilters(byte[] raw, int width, int height)
{
    var pixels = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        if (raw[y * (1 + width * 4)] != 0)
            throw new Exception($"CHECK FAILED: scanline {y} filter byte is not 0");
        checks++;
        Array.Copy(raw, y * (1 + width * 4) + 1, pixels, y * width * 4, width * 4);
    }

    Console.WriteLine($"  ok: all {height} scanline filter bytes are 0");
    return pixels;
}

if (!Glfw.Init())
{
    var errorCode = Glfw.GetError(out var errorMessage);
    throw new InvalidOperationException($"Failed to initialize GLFW: {errorCode}, {errorMessage}");
}

try
{
    // Phase 1 — CPU round-trip on a known 4x2 pattern (every pixel distinct).
    var source = new byte[4 * 2 * 4];
    for (var i = 0; i < source.Length; i += 4)
    {
        source[i] = (byte)(10 + i);
        source[i + 1] = (byte)(70 + i);
        source[i + 2] = (byte)(130 + i);
        source[i + 3] = 255;
    }

    var png = Png.Encode(source, 4, 2);
    Check(png.Length > 8, "encoded PNG is non-empty");
    var (w, h, raw) = DecodePng(png);
    Check(w == 4 && h == 2, "IHDR width/height match the source (4x2)");
    var roundTrip = StripFilters(raw, w, h);
    Check(roundTrip.AsSpan().SequenceEqual(source), "decoded pixels are byte-identical to the source");
    Check(Png.Encode(source, 4, 2).AsSpan().SequenceEqual(png), "encoding is deterministic (two encodes identical)");

    // Phase 2 — GPU target → PNG → decode, byte-exact end to end.
    Glfw.WindowHint(GlfwWindowHint.ClientApi, Glfw.Constants.GLFW_NO_API);
    Glfw.WindowHint(GlfwWindowHint.Resizable, Glfw.Constants.GLFW_FALSE);

    using var window = Glfw.CreateWindow(
        new GlfwWindow.CreateInfo { Title = "AmoyFeels CaptureSmoke", Size = new int2(64, 64) }
    );

    using var renderer = new Renderer(window);
    window.Visible = false; // surface exists now — hide it again (headless run)

    var target = renderer.CreateRenderTarget(64, 64);
    renderer.BeginFrame(float4x4.Identity, float4x4.Identity);
    renderer.BeginTarget(target, clearColor: new float4(0.2f, 0.4f, 0.6f, 1f)); // (51, 102, 153)
    renderer.EndTarget();
    renderer.EndFrame();

    var targetPath = Path.Combine(Path.GetTempPath(), $"CaptureSmoke-{Environment.ProcessId}-target.png");
    renderer.SaveTargetPng(target, targetPath);
    Check(File.Exists(targetPath), "SaveTargetPng wrote the file");
    var fileBytes = File.ReadAllBytes(targetPath);
    var (tw, th, traw) = DecodePng(fileBytes);
    Check(tw == 64 && th == 64, "target PNG is 64x64");
    var tpixels = StripFilters(traw, tw, th);
    CheckPixel(tpixels, 64, 0, 0, 51, 102, 153, 255, "target PNG top-left is the exact clear colour");
    CheckPixel(tpixels, 64, 63, 63, 51, 102, 153, 255, "target PNG bottom-right is the exact clear colour");

    // Phase 3 — the swapchain backbuffer capture: a red half-sprite on a real frame.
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
    var capture = renderer.CaptureFrame(); // records into this frame's submission
    renderer.EndFrame();

    var framePixels = capture.Pixels();
    var fb = window.FramebufferSize;
    Check(capture.Width == fb.X && capture.Height == fb.Y, $"capture is framebuffer-sized ({fb.X}x{fb.Y}, HiDPI-aware)");
    Check(framePixels.Length == capture.Width * capture.Height * 4, "capture returns width * height * 4 bytes");
    var anyNonZero = false;
    for (var i = 0; i < framePixels.Length; i += 4)
    {
        if (framePixels[i] != 0 || framePixels[i + 1] != 0 || framePixels[i + 2] != 0)
        {
            anyNonZero = true;
            break;
        }
    }

    Check(anyNonZero, "swapchain capture has content (not all zero)");
    CheckPixel(framePixels, capture.Width, capture.Width / 8, capture.Height / 2, 255, 0, 0, 255,
        "red half-sprite lands at (width/8, height/2) of the capture");

    var framePath = Path.Combine(Path.GetTempPath(), $"CaptureSmoke-{Environment.ProcessId}-frame.png");
    capture.SavePng(framePath);
    Check(File.Exists(framePath), "FrameCapture.SavePng wrote the file");
    var frameFile = File.ReadAllBytes(framePath);
    Check(frameFile.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
        "frame PNG has the PNG signature");

    try { File.Delete(targetPath); File.Delete(framePath); } catch { /* temp cleanup is best-effort */ }

    Console.WriteLine($"CaptureSmoke OK ({checks} checks)");
}
finally
{
    Glfw.Terminate();
}
