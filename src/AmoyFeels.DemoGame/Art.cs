// Art — procedural RGBA8 texture generators for the two demo scenes.
// No asset pipeline dependency: every pixel here is generated at startup.

using AmoyFeels.Numerics;

namespace AmoyFeels.DemoGame;

static class Art
{
    /// <summary>
    /// Palette strip for the palette-swap material (BuiltInMaterials.PaletteSwap): an N×1
    /// row of colours indexed by the source sprite's luminance bands. Variant 0 is the
    /// warm-gold default; 1..3 are recolors (crimson, emerald, violet).
    /// </summary>
    public static byte[] PaletteStrip(int variant, int swatches = 8)
    {
        var pixels = new byte[swatches * 4];
        for (var i = 0; i < swatches; i++)
        {
            var t = i / (float)(swatches - 1);
            float3 c = variant switch
            {
                1 => new float3(0.88f - 0.36f * t, 0.16f + 0.14f * t, 0.20f + 0.12f * t), // crimson
                2 => new float3(0.14f + 0.12f * t, 0.80f - 0.30f * t, 0.30f + 0.20f * t), // emerald
                3 => new float3(0.55f - 0.22f * t, 0.20f + 0.12f * t, 0.88f - 0.28f * t), // violet
                _ => new float3(0.95f - 0.28f * t, 0.78f - 0.34f * t, 0.30f + 0.12f * t), // warm gold
            };
            pixels[i * 4] = (byte)(Math.Clamp(c.X, 0, 1) * 255);
            pixels[i * 4 + 1] = (byte)(Math.Clamp(c.Y, 0, 1) * 255);
            pixels[i * 4 + 2] = (byte)(Math.Clamp(c.Z, 0, 1) * 255);
            pixels[i * 4 + 3] = 255;
        }

        return pixels;
    }

    /// <summary>Small solid-white texture — tinted via Sprite2D.Color to get flat quads.</summary>
    public static byte[] White(int size = 4)
    {
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
            pixels[i + 1] = 255;
            pixels[i + 2] = 255;
            pixels[i + 3] = 255;
        }

        return pixels;
    }

    /// <summary>Vertical gradient with a soft warm band near 60% height ("painted" sky).</summary>
    public static byte[] Gradient(int size, float4 top, float4 bottom, float4 warm)
    {
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            var t = y / (float)(size - 1);
            // Warm glow band peaks at 60% down the texture.
            var warmT = MathF.Max(0, 1f - MathF.Abs(t - 0.6f) * 3.2f) * 0.45f;
            var r = Lerp(top.X, bottom.X, t) * (1f - warmT) + warm.X * warmT;
            var g = Lerp(top.Y, bottom.Y, t) * (1f - warmT) + warm.Y * warmT;
            var b = Lerp(top.Z, bottom.Z, t) * (1f - warmT) + warm.Z * warmT;
            for (var x = 0; x < size; x++)
            {
                var i = (y * size + x) * 4;
                pixels[i] = (byte)(Math.Clamp(r, 0, 1) * 255);
                pixels[i + 1] = (byte)(Math.Clamp(g, 0, 1) * 255);
                pixels[i + 2] = (byte)(Math.Clamp(b, 0, 1) * 255);
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }

    /// <summary>Soft radial glow: opaque centre fading to transparent at the rim.</summary>
    public static byte[] Glow(int size)
    {
        var pixels = new byte[size * size * 4];
        var c = (size - 1) / 2f;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                var alpha = Math.Clamp(1f - d, 0, 1);
                alpha *= alpha; // soft falloff
                var i = (y * size + x) * 4;
                pixels[i] = 255;
                pixels[i + 1] = 255;
                pixels[i + 2] = 255;
                pixels[i + 3] = (byte)(alpha * 255);
            }
        }

        return pixels;
    }

    /// <summary>Pixel-art tile: flat base with two-tone speckle (grass/dirt look).</summary>
    public static byte[] Tile(int size, byte r, byte g, byte b)
    {
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var i = (y * size + x) * 4;
                // Deterministic speckle: a few texels per tile are darker/lighter.
                var n = (x * 7 + y * 13) % 11;
                var f = n == 0 ? 0.82f : n == 1 ? 1.12f : 1f;
                pixels[i] = (byte)Math.Clamp(r * f, 0, 255);
                pixels[i + 1] = (byte)Math.Clamp(g * f, 0, 255);
                pixels[i + 2] = (byte)Math.Clamp(b * f, 0, 255);
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }

    /// <summary>Pixel-art coin: gold disc, darker ring, one highlight texel.</summary>
    public static byte[] Coin(int size = 8)
    {
        var pixels = new byte[size * size * 4];
        var c = (size - 1) / 2f;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                var i = (y * size + x) * 4;
                if (d > c)
                    pixels[i + 3] = 0; // transparent corner
                else if (d > c - 1.2f)
                {
                    pixels[i] = 176;
                    pixels[i + 1] = 124;
                    pixels[i + 2] = 32;
                    pixels[i + 3] = 255;
                }
                else if (x == (int)c - 1 && y == (int)c - 1)
                {
                    pixels[i] = 255;
                    pixels[i + 1] = 244;
                    pixels[i + 2] = 180;
                    pixels[i + 3] = 255;
                }
                else
                {
                    pixels[i] = 238;
                    pixels[i + 1] = 190;
                    pixels[i + 2] = 64;
                    pixels[i + 3] = 255;
                }
            }
        }

        return pixels;
    }

    /// <summary>Pixel-art blob (player/prop): rounded body with a darker outline.</summary>
    public static byte[] Blob(int size, byte r, byte g, byte b)
    {
        var pixels = new byte[size * size * 4];
        var c = (size - 1) / 2f;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                var i = (y * size + x) * 4;
                if (d > c)
                    pixels[i + 3] = 0;
                else if (d > c - 1.4f)
                {
                    pixels[i] = (byte)(r * 0.55f);
                    pixels[i + 1] = (byte)(g * 0.55f);
                    pixels[i + 2] = (byte)(b * 0.55f);
                    pixels[i + 3] = 255;
                }
                else
                {
                    pixels[i] = r;
                    pixels[i + 1] = g;
                    pixels[i + 2] = b;
                    pixels[i + 3] = 255;
                }
            }
        }

        return pixels;
    }

    /// <summary>
    /// 4-tile tilesheet for the sandbox's TileSet (16px cells, row-major per the
    /// sheet convention): grass light, grass dark (checker pair), stone (border)
    /// and rock (obstacle). Tiles 2+ are the solid ones (TileMapCollision).
    /// </summary>
    public static byte[] TileSheet(int tileSize = 16)
    {
        var width = tileSize * 4;
        var sheet = new byte[width * tileSize * 4];
        Blit(sheet, width, Tile(tileSize, 92, 148, 84), tileSize, tileSize, 0, 0);
        Blit(sheet, width, Tile(tileSize, 78, 126, 72), tileSize, tileSize, tileSize, 0);
        Blit(sheet, width, Tile(tileSize, 132, 134, 140), tileSize, tileSize, tileSize * 2, 0);
        Blit(sheet, width, Tile(tileSize, 104, 96, 84), tileSize, tileSize, tileSize * 3, 0);
        return sheet;
    }

    /// <summary>
    /// 4-frame walk cycle for the player flipbook (Animate.SpriteSheet: 16px frames
    /// in one row). Each frame is the blob body with two leg stubs at a different
    /// stride offset — contact, pass, contact, pass. The point is the ANIMATION
    /// pipeline, not the artwork.
    /// </summary>
    public static byte[] WalkSheet(int frameSize = 16)
    {
        var width = frameSize * 4;
        var sheet = new byte[width * frameSize * 4];
        var strides = new (int Left, int Right)[] { (-2, 2), (0, 0), (2, -2), (0, 0) };
        for (var f = 0; f < 4; f++)
        {
            Blit(sheet, width, Blob(frameSize, 74, 120, 210), frameSize, frameSize, f * frameSize, 0);
            var cx = f * frameSize + frameSize / 2;
            Leg(sheet, width, cx - 4 + strides[f].Left, frameSize - 5, 2, 5);
            Leg(sheet, width, cx + 2 + strides[f].Right, frameSize - 5, 2, 5);
        }

        return sheet;
    }

    /// <summary>Copies an RGBA source image into an RGBA destination at (dstX, dstY).</summary>
    static void Blit(byte[] dst, int dstWidth, byte[] src, int srcWidth, int srcHeight, int dstX, int dstY)
    {
        for (var y = 0; y < srcHeight; y++)
        {
            for (var x = 0; x < srcWidth; x++)
            {
                var s = (y * srcWidth + x) * 4;
                var d = ((dstY + y) * dstWidth + dstX + x) * 4;
                dst[d] = src[s];
                dst[d + 1] = src[s + 1];
                dst[d + 2] = src[s + 2];
                dst[d + 3] = src[s + 3];
            }
        }
    }

    /// <summary>One dark leg stub (2px wide by default) for the walk sheet.</summary>
    static void Leg(byte[] dst, int dstWidth, int x0, int y0, int w, int h)
    {
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var d = ((y0 + y) * dstWidth + x0 + x) * 4;
                dst[d] = 48;
                dst[d + 1] = 78;
                dst[d + 2] = 130;
                dst[d + 3] = 255;
            }
        }
    }

    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    /// <summary>
    /// M7-2: a 2-second seamless music loop as WAV bytes (16-bit mono, 44.1 kHz).
    /// "calm" = soft A-chord (220/264/330 Hz), "upbeat" = brighter chord (440/528/660 Hz)
    /// with a 4 Hz tremolo. Every component completes whole cycles in the 2 s window
    /// (2 s × 220 Hz = 440 cycles, 2 s × 4 Hz = 8), so the loop point is click-free by
    /// construction — the amplitude at sample 0 equals the amplitude at the end.
    /// </summary>
    public static byte[] MusicWav(string kind)
    {
        var sampleRate = 44100;
        var count = (int)(sampleRate * 2f);
        var pcm = new byte[count * 2];
        var upbeat = kind == "upbeat";
        ReadOnlySpan<float> freqs = upbeat ? [440f, 528f, 660f] : [220f, 264f, 330f];
        var amp = upbeat ? 0.12f : 0.14f;

        for (var i = 0; i < count; i++)
        {
            var t = i / (float)sampleRate;
            var s = 0f;
            foreach (var f in freqs)
                s += MathF.Sin(2f * MathF.PI * f * t);
            if (upbeat)
                s *= 0.6f + 0.4f * MathF.Sin(2f * MathF.PI * 4f * t);
            var v = (short)(Math.Clamp(s * amp, -1f, 1f) * short.MaxValue);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), v);
        }

        return WavWrap(pcm, sampleRate);
    }

    /// <summary>Wraps raw PCM in a minimal 44-byte RIFF/WAVE header (16-bit mono).</summary>
    static byte[] WavWrap(byte[] pcm, int sampleRate)
    {
        var wav = new byte[44 + pcm.Length];
        var w = wav.AsSpan();
        "RIFF"u8.CopyTo(w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(w[4..], 36 + pcm.Length);
        "WAVE"u8.CopyTo(w[8..]);
        "fmt "u8.CopyTo(w[12..]);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(w[16..], 16);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(w[20..], 1); // PCM
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(w[22..], 1); // mono
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(w[24..], sampleRate);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(w[28..], sampleRate * 2);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(w[32..], 2);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(w[34..], 16);
        "data"u8.CopyTo(w[36..]);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(w[40..], pcm.Length);
        pcm.CopyTo(wav[44..]);
        return wav;
    }
}
