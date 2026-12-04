namespace AmoyFeels;

/// <summary>Per-frame timing passed to every system update.</summary>
public struct TimeInfo
{
    /// <summary>Seconds since the previous update.</summary>
    public float Delta;

    /// <summary>Seconds since the simulation started.</summary>
    public float Total;

    /// <summary>1-based frame counter.</summary>
    public int Frame;
}
