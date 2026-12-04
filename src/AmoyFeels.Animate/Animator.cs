namespace AmoyFeels.Animate;

/// <summary>
/// Plays an <see cref="AnimationClip"/> over time. The caller drives it —
/// <see cref="Update"/> takes a delta in seconds (e.g. a GameClock's Delta), so the
/// animator is clock-agnostic and fully deterministic under test.
///
/// Timing is frame-EXACT: advances are accumulated in seconds and mapped onto the
/// clip's precomputed timeline, so a huge delta lands on exactly the right frame
/// (budget in SECONDS, never frames — see the engine's lessons learned).
/// </summary>
public sealed class Animator
{
    private AnimationClip? _clip;
    private float _elapsed;
    private int _step;
    private bool _playing;
    private bool _finished;

    /// <summary>
    /// Per-instance playback multiplier applied on top of <see cref="AnimationClip.Speed"/>
    /// (effective rate = delta x clip.Speed x Speed). 0 freezes the animator without
    /// stopping it. NaN or negative throws.
    /// </summary>
    public float Speed
    {
        get => _speed;
        set
        {
            if (float.IsNaN(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Speed must be >= 0 (0 = frozen).");
            _speed = value;
        }
    }

    private float _speed = 1f;

    /// <summary>The clip being played, or null before the first <see cref="Play"/>.</summary>
    public AnimationClip? CurrentClip => _clip;

    /// <summary>True between <see cref="Play"/> and the clip's end (non-loop) or <see cref="Stop"/>.</summary>
    public bool IsPlaying => _playing && !_finished;

    /// <summary>True once a non-looping clip has reached its end. Reset by <see cref="Play"/>/<see cref="Stop"/>.</summary>
    public bool Finished => _finished;

    /// <summary>How many times the clip has wrapped around since the last <see cref="Play"/>.</summary>
    public int LoopCount { get; private set; }

    /// <summary>
    /// Fires once per completed loop (a single large <see cref="Update"/> crossing
    /// several loops fires once per loop). Looping clips only — a non-looping clip
    /// finishing does not fire it. The delta is expected to come from a clamped clock,
    /// so multi-loop crossings per Update stay small.
    /// </summary>
    public event Action? OnLoop;

    /// <summary>Index into <see cref="AnimationClip.Frames"/> of the frame to draw now; -1 with no clip.</summary>
    public int CurrentFrameIndex => _clip is null ? -1 : _clip.Timeline[_step];

    /// <summary>The frame to draw now.</summary>
    /// <exception cref="InvalidOperationException">No clip is loaded.</exception>
    public AnimationFrame CurrentFrame
    {
        get
        {
            if (_clip is null)
                throw new InvalidOperationException("No clip — call Play first.");
            return _clip.Frames[CurrentFrameIndex];
        }
    }

    /// <summary>Progress through the current pass, 0..1 (clamped; 1 at a non-loop end).</summary>
    public float NormalizedTime
    {
        get
        {
            if (_clip is null || _clip.TotalDuration <= 0)
                return 0f;
            return Math.Clamp(_elapsed / _clip.TotalDuration, 0f, 1f);
        }
    }

    /// <summary>
    /// Starts <paramref name="clip"/>. With the same clip still playing and
    /// <paramref name="restart"/> false this continues where it is; anything else
    /// (different clip, restart, or a finished/stopped animator) starts over.
    /// </summary>
    /// <exception cref="ArgumentNullException">clip is null.</exception>
    public void Play(AnimationClip clip, bool restart = false)
    {
        if (clip is null)
            throw new ArgumentNullException(nameof(clip));

        if (ReferenceEquals(clip, _clip) && !restart && IsPlaying)
            return;

        _clip = clip;
        _elapsed = 0f;
        _step = 0;
        _finished = false;
        _playing = true;
        LoopCount = 0;
    }

    /// <summary>
    /// Advances the animation by <paramref name="delta"/> seconds (must be >= 0;
    /// negative throws, matching GameClock.Tick). No effect before <see cref="Play"/>,
    /// after <see cref="Stop"/>, or once <see cref="Finished"/>.
    /// </summary>
    public void Update(float delta)
    {
        if (float.IsNaN(delta) || delta < 0)
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Delta must be >= 0.");

        if (_clip is null || !_playing || _finished)
            return;

        var advance = delta * _clip.Speed * _speed;
        if (advance <= 0)
            return;

        var total = _clip.TotalDuration;

        if (_clip.Loop)
        {
            var newElapsed = _elapsed + advance;
            var loops = (int)(newElapsed / total);
            if (loops > 0)
            {
                LoopCount += loops;
                for (var i = 0; i < loops; i++)
                    OnLoop?.Invoke();
            }

            _elapsed = newElapsed - loops * total;
        }
        else
        {
            _elapsed += advance;
            if (_elapsed >= total)
            {
                _elapsed = total;
                _finished = true;
                _playing = false;
            }
        }

        _step = _clip.StepAt(_elapsed);
    }

    /// <summary>
    /// Halts playback and rewinds to the first frame (clears <see cref="Finished"/>
    /// and <see cref="LoopCount"/>). The current clip stays loaded.
    /// </summary>
    public void Stop()
    {
        _playing = false;
        _finished = false;
        _elapsed = 0f;
        _step = 0;
        LoopCount = 0;
    }
}
