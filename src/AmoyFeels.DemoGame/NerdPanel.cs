// NerdPanel — the "stats for nerds" overlay (F2): live renderer + game counters.
//
// NO PER-FRAME ALLOCATION: every line is formatted into preallocated char/byte buffers
// (Fmt.Put / TryFormat) and handed to ImGui as a span — ImString wraps Span<byte>
// without copying — so the panel updates every frame at full precision without
// touching the GC. Strings would have been the easy way and the allocating way;
// the brief said "format buffer", so this is the format buffer.
//
// Frame timings are pushed in by the game loop (Stopwatch.GetTimestamp — zero-alloc),
// because the renderer deliberately keeps no timers. FPS statistics come from a
// 120-frame rolling window.

using System.Text;
using AmoyFeels.Render;
using Brutal.ImGuiApi;

namespace AmoyFeels.DemoGame;

sealed class NerdPanel
{
    const int WindowFrames = 120;
    const string Title = "stats for nerds";

    readonly float[] _frameMs = new float[WindowFrames];
    int _ringHead;
    int _ringCount;

    readonly char[] _chars = new char[512];
    readonly byte[] _bytes = new byte[768];

    float _updateMs;
    float _drawMs;

    /// <summary>Called once per frame after the draw (total/update/draw split, in ms).</summary>
    public void PushFrame(float frameMs, float updateMs, float drawMs)
    {
        _frameMs[_ringHead] = frameMs;
        _ringHead = (_ringHead + 1) % WindowFrames;
        if (_ringCount < WindowFrames)
            _ringCount++;
        _updateMs = updateMs;
        _drawMs = drawMs;
    }

    /// <summary>
    /// Draws the panel. Values: renderer counters, scene counts, clocks and memory.
    /// Everything below writes into reused buffers — no allocations.
    /// </summary>
    public void Draw(DebugOverlay overlay, in RendererStats stats, int entities, int bodies,
        int particles, float gameplayScale, bool gameplayPaused)
    {
        overlay.Begin(Title);
        FpsStats(out var avgFps, out var minFps, out var maxFps);

        Span<char> c = _chars;
        var n = 0;

        // Line 1 — FPS (120-frame window) + the frame-ms split.
        n = Fmt.Put(c, n, "fps ");
        n = Fmt.Put(c, n, avgFps, "F0");
        n = Fmt.Put(c, n, " (min ");
        n = Fmt.Put(c, n, minFps, "F0");
        n = Fmt.Put(c, n, " max ");
        n = Fmt.Put(c, n, maxFps, "F0");
        n = Fmt.Put(c, n, ")   frame ");
        n = Fmt.Put(c, n, _updateMs + _drawMs, "F2");
        n = Fmt.Put(c, n, " ms  update ");
        n = Fmt.Put(c, n, _updateMs, "F2");
        n = Fmt.Put(c, n, "  draw ");
        n = Fmt.Put(c, n, _drawMs, "F2");
        Emit(c[..n]);

        // Line 2 — the RendererStats counters (draw calls, batches, sprites, binds).
        n = Fmt.Put(c, 0, "draws ");
        n = Fmt.Put(c, n, stats.DrawCalls);
        n = Fmt.Put(c, n, "  batches ");
        n = Fmt.Put(c, n, stats.Batches);
        n = Fmt.Put(c, n, "  sprites ");
        n = Fmt.Put(c, n, stats.SpritesSubmitted);
        n = Fmt.Put(c, n, " sub / ");
        n = Fmt.Put(c, n, stats.SpritesDrawn);
        n = Fmt.Put(c, n, " drawn / ");
        n = Fmt.Put(c, n, stats.SpritesCulled);
        n = Fmt.Put(c, n, " culled  binds ");
        n = Fmt.Put(c, n, stats.TextureBinds);
        Emit(c[..n]);

        // Line 3 — geometry counts.
        n = Fmt.Put(c, 0, "verts ");
        n = Fmt.Put(c, n, stats.Vertices);
        n = Fmt.Put(c, n, "  indices ");
        n = Fmt.Put(c, n, stats.Indices);
        n = Fmt.Put(c, n, "  frames ");
        n = Fmt.Put(c, n, stats.Frames);
        Emit(c[..n]);

        // Line 4 — scene counts (entities, physics bodies, particles).
        n = Fmt.Put(c, 0, "entities ");
        n = Fmt.Put(c, n, entities);
        n = Fmt.Put(c, n, "  physics bodies ");
        n = Fmt.Put(c, n, bodies);
        n = Fmt.Put(c, n, "  particles ");
        n = Fmt.Put(c, n, particles);
        Emit(c[..n]);

        // Line 5 — clocks (gameplay scale/paused + real rate).
        n = Fmt.Put(c, 0, "clocks: gameplay x");
        n = Fmt.Put(c, n, gameplayScale, "F2");
        n = Fmt.Put(c, n, gameplayPaused ? "  [PAUSED]" : "");
        n = Fmt.Put(c, n, "  ui x1  real ");
        n = Fmt.Put(c, n, _ringCount > 0 && _frameMs[(_ringHead - 1 + WindowFrames) % WindowFrames] > 0f
            ? 1000f / _frameMs[(_ringHead - 1 + WindowFrames) % WindowFrames]
            : 0f, "F0");
        n = Fmt.Put(c, n, " fps");
        Emit(c[..n]);

        // Line 6 — memory (working set + GC allocations), KB/MB formatted.
        n = Fmt.Put(c, 0, "mem: working ");
        n = PutBytes(c, n, Environment.WorkingSet);
        n = Fmt.Put(c, n, "  gc-alloc ");
        n = PutBytes(c, n, GC.GetTotalAllocatedBytes());
        Emit(c[..n]);

        overlay.End();
    }

    void FpsStats(out float avg, out float min, out float max)
    {
        avg = 0f;
        min = 0f;
        max = 0f;
        if (_ringCount == 0)
            return;

        min = float.MaxValue;
        for (var i = 0; i < _ringCount; i++)
        {
            var fps = _frameMs[i] > 0f ? 1000f / _frameMs[i] : 0f;
            avg += fps;
            if (fps < min)
                min = fps;
            if (fps > max)
                max = fps;
        }

        avg /= _ringCount;
    }

    static int PutBytes(Span<char> c, int n, long bytes)
    {
        if (bytes < 1024L * 1024L)
        {
            n = Fmt.Put(c, n, bytes / 1024f, "F0");
            return Fmt.Put(c, n, " KB");
        }

        n = Fmt.Put(c, n, bytes / (1024f * 1024f), "F1");
        return Fmt.Put(c, n, " MB");
    }

    void Emit(ReadOnlySpan<char> line)
    {
        var written = Encoding.UTF8.GetBytes(line, _bytes);
        ImGui.Text(_bytes.AsSpan(0, written));
    }
}
