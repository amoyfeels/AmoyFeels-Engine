namespace AmoyFeels.Animate;

/// <summary>
/// A named flipbook clip: an ordered run of <see cref="AnimationFrame"/>s with
/// playback policy. The clip precomputes its PLAYBACK TIMELINE in the constructor:
///
/// <list type="bullet">
///   <item>plain: steps are frames 0..n-1</item>
///   <item>ping-pong + loop: 0..n-1 then n-2..1 (turnaround ends are not double-held)</item>
///   <item>ping-pong, no loop: 0..n-1 then n-2..0 (plays there and back, ends on frame 0)</item>
/// </list>
///
/// Frames with <see cref="AnimationFrame.Duration"/> &lt;= 0 are given
/// <see cref="DefaultFrameDuration"/> (so <see cref="SpriteSheet"/> frames — which
/// come out at duration 0 — drop straight in). Negative or NaN durations throw.
/// </summary>
public sealed class AnimationClip
{
    /// <summary>Duration given to frames whose own duration is zero: 1/8 s (8 fps).</summary>
    public const float DefaultFrameDuration = 1f / 8f;

    private readonly AnimationFrame[] _frames;

    /// <summary>Playback order: indices into <see cref="_frames"/>, one per step.</summary>
    internal readonly int[] Timeline;

    /// <summary>Start time (seconds) of each timeline step; last + its duration = TotalDuration.</summary>
    internal readonly float[] StepStarts;

    /// <summary>
    /// Creates a clip. <paramref name="defaultFrameDuration"/> fills frames whose own
    /// duration is zero. <paramref name="speed"/> is a per-clip playback multiplier
    /// (2 = twice as fast = half the wall-clock length); negative or NaN throws.
    /// </summary>
    /// <exception cref="ArgumentException">name empty, frames null/empty, or an invalid duration.</exception>
    public AnimationClip(
        string name,
        AnimationFrame[] frames,
        bool loop = true,
        bool pingPong = false,
        float speed = 1f,
        float defaultFrameDuration = DefaultFrameDuration)
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("Clip name must be non-empty.", nameof(name));
        if (frames is null || frames.Length == 0)
            throw new ArgumentException("Clip needs at least one frame.", nameof(frames));
        if (float.IsNaN(defaultFrameDuration) || defaultFrameDuration <= 0)
            throw new ArgumentOutOfRangeException(nameof(defaultFrameDuration), defaultFrameDuration, "Default frame duration must be > 0.");
        if (float.IsNaN(speed) || speed < 0)
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "Speed must be >= 0 (0 = frozen).");

        Name = name;
        Loop = loop;
        PingPong = pingPong;
        Speed = speed;

        _frames = new AnimationFrame[frames.Length];
        for (var i = 0; i < frames.Length; i++)
        {
            var f = frames[i];
            if (float.IsNaN(f.Duration) || f.Duration < 0)
                throw new ArgumentException($"Frame {i} has an invalid duration ({f.Duration}).", nameof(frames));
            if (f.Duration == 0)
                f.Duration = defaultFrameDuration;
            _frames[i] = f;
        }

        var n = _frames.Length;
        var timelineLength = (!pingPong || n == 1) ? n : (loop ? 2 * n - 2 : 2 * n - 1);
        Timeline = new int[timelineLength];
        StepStarts = new float[timelineLength];

        var step = 0;
        var time = 0f;
        for (var i = 0; i < n; i++)
        {
            Timeline[step] = i;
            StepStarts[step] = time;
            time += _frames[i].Duration;
            step++;
        }

        if (pingPong && n > 1)
        {
            var first = loop ? n - 2 : n - 2;
            var last = loop ? 1 : 0;
            for (var i = first; i >= last; i--)
            {
                Timeline[step] = i;
                StepStarts[step] = time;
                time += _frames[i].Duration;
                step++;
            }
        }

        TotalDuration = time;
    }

    /// <summary>The clip's display name.</summary>
    public string Name { get; }

    /// <summary>Source frames in authoring order. Treat as read-only.</summary>
    public AnimationFrame[] Frames => _frames;

    /// <summary>True if the clip repeats when it reaches the end.</summary>
    public bool Loop { get; }

    /// <summary>True if the clip plays forward then backward.</summary>
    public bool PingPong { get; }

    /// <summary>Per-clip playback multiplier (2 = twice as fast). See also Animator.Speed.</summary>
    public float Speed { get; }

    /// <summary>Number of source frames.</summary>
    public int FrameCount => _frames.Length;

    /// <summary>Number of playback steps (ping-pong has more steps than frames).</summary>
    public int StepCount => Timeline.Length;

    /// <summary>Wall-clock length of one full pass through the timeline, at Speed 1.</summary>
    public float TotalDuration { get; }

    /// <summary>
    /// Resolves the timeline step shown at <paramref name="elapsed"/> seconds into the
    /// pass. Exact-boundary rule: a step owns the half-open interval
    /// [start, start + duration), so landing exactly on a boundary shows the NEXT
    /// step. <paramref name="elapsed"/> == <see cref="TotalDuration"/> maps to the
    /// last step (non-loop end state).
    /// </summary>
    internal int StepAt(float elapsed)
    {
        if (elapsed >= TotalDuration)
            return Timeline.Length - 1;

        // Linear scan: clips are tiny (typically < 32 steps) and this is allocation-free.
        for (var i = Timeline.Length - 1; i >= 0; i--)
        {
            if (elapsed >= StepStarts[i])
                return i;
        }

        return 0;
    }
}
