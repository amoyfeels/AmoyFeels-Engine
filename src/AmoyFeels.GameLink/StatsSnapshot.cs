namespace AmoyFeels.GameLink;

/// <summary>
/// Point-in-time counters polled by the link for <c>GET /stats</c>. Plain fields,
/// filled by the caller from its own sources (RendererStats, scene counters, GC)
/// — no reflection, no engine references. Fields that a game cannot supply stay 0.
/// </summary>
public struct StatsSnapshot
{
    /// <summary>Smoothed frames-per-second.</summary>
    public double Fps;

    /// <summary>Last frame's wall time in milliseconds (update + draw).</summary>
    public double FrameMs;

    // ---- renderer (from AmoyFeels.Render.RendererStats) ----
    public int DrawCalls;
    public int Batches;
    /// <summary>Sprites that reached the vertex buffer.</summary>
    public int Sprites;
    public int TextureBinds;
    public int Vertices;
    public int Indices;

    // ---- world ----
    public int Entities;
    public int Bodies;
    public int Particles;

    /// <summary>Live managed heap bytes (GC.GetTotalMemory(false)).</summary>
    public long ManagedBytes;

    /// <summary>Game name (echoed into /stats so proxies can label streams).</summary>
    public string GameName;

    /// <summary>Monotonic frame counter (RendererStats.Frames).</summary>
    public long Frame;
}
