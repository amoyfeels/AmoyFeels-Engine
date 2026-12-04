namespace AmoyFeels.GameLink;

/// <summary>
/// One log line in the link's ring buffer (served by <c>GET /logs?since=N</c>).
/// <see cref="Seq"/> is a monotonic per-server sequence starting at 1 — clients
/// resume with <c>since</c> = the last seq they saw.
/// </summary>
public struct LogEntry
{
    /// <summary>Monotonic sequence number (1-based).</summary>
    public long Seq;

    /// <summary>Unix milliseconds when the entry was recorded.</summary>
    public double T;

    /// <summary>Severity label: "info", "warn", "error" (free-form).</summary>
    public string Level;

    /// <summary>The message.</summary>
    public string Msg;
}
