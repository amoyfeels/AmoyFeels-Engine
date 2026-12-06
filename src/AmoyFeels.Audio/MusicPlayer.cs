// AmoyFeels.Audio — streamed music on BRUTAL's SDL3_mixer bindings (Brutal.SdlApi.Mixer).
//
// Backend choice (M7-2): SDL3_mixer gives file decoding (WAV/OGG/MP3), native looping and
// track gain in one place, instead of hand-rolled OpenAL streaming. Fades are deliberately
// driven by Update(delta) through the pure FadeGain helper (testable without audio — see
// MusicSmoke), then applied as track gain, so they run on whatever clock the game passes.
//
// AOT-safe: zero reflection. One MusicPlayer per process (it owns SDL init/quit pairing).

using Brutal.SdlApi;
using Brutal.SdlApi.Mixer;

namespace AmoyFeels;

/// <summary>
/// Plays music with crossfades, a queue/playlist (<see cref="MusicLoopMode"/>), fades,
/// pause/resume — the streaming channel of the mixer. The gain authority is the bus
/// tree: everything this player sounds is scaled by <see cref="Target"/>/<see
/// cref="Bus.EffectiveGain"/> (its chain to master; mute/solo/duck honoured). Call
/// <see cref="Update"/> once per frame with a delta in seconds (any clock — the class is
/// clock-agnostic). Track switches are CROSSFADES: the outgoing and incoming tracks are
/// both audible while their gains ramp (two mixer voices). Track end is detected by
/// polling <c>Playing()</c> in <see cref="Update"/> (no mixer callback).
/// </summary>
public sealed class MusicPlayer : IDisposable
{
    /// <summary>Default duration of the crossfade when <see cref="Play"/> switches songs
    /// (both tracks audible while gains ramp). Override per call, or globally via
    /// <see cref="CrossfadeSeconds"/>.</summary>
    public const float DefaultCrossfadeSeconds = 0.8f;

    /// <summary>Legacy name kept for source compatibility — track transitions are now
    /// crossfades of <see cref="DefaultCrossfadeSeconds"/> and this constant no longer
    /// drives them.</summary>
    public const float TrackTransitionFadeSeconds = 0.4f;

    const uint DefaultPlaybackDevice = 0xFFFFFFFFu; // SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK

    enum State
    {
        Idle,
        Playing,
        FadingIn,
        FadeOutThenStop,
        Paused,
    }

    readonly Dictionary<string, MixAudio> _cache = [];
    readonly List<string> _playlist = [];
    MixMixer _mixer;
    MixTrack? _track;
    MixTrack? _outgoing;              // the crossfade tail: old voice ramping to 0

    State _state = State.Idle;
    float _volume = 1f;
    float _fadeFactor = 0f;
    float _fadeFrom = 0f;
    float _fadeElapsed;
    float _fadeDuration;
    float _outFadeFrom;
    float _outFadeElapsed;
    float _outFadeDuration;
    int _playlistIndex = -1;
    MusicLoopMode _mode = MusicLoopMode.Single;
    float _crossfadeSeconds = DefaultCrossfadeSeconds;
    bool _disposed;

    /// <summary>
    /// Opens the default audio device through SDL3_mixer. Shares the machine's audio
    /// output with the OpenAL-based <see cref="AudioPlayer"/> (both may be open at once).
    /// </summary>
    /// <param name="target">The bus this player sounds on (its chain to master is the gain).</param>
    /// <exception cref="InvalidOperationException">No audio device is available.</exception>
    public MusicPlayer(Bus target)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target), "AmoyFeels.Audio: MusicPlayer needs a target bus.");
        Sdl.Init.Initialize(SdlInitFlags.Audio);
        SdlMixer.Init();
        try
        {
            unsafe
            {
                _mixer = SdlMixer.CreateMixerDevice(DefaultPlaybackDevice, null); // null: device format
            }
        }
        catch (Exception ex)
        {
            // Roll back the SDL init pairing before surfacing the failure.
            SdlMixer.Quit();
            Sdl.Init.Quit();
            throw new InvalidOperationException("AmoyFeels.Audio: no default audio device for music (SDL_mixer device open failed).", ex);
        }
    }

    /// <summary>
    /// Base music volume 0..1 (clamped), scaled by the Music and Master busses.
    /// Setting it re-applies the gain to the current track immediately.
    /// </summary>
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            ApplyGain();
        }
    }

    /// <summary>True while music is audible (playing or fading), false when paused/stopped/idle.</summary>
    public bool IsPlaying => _state is State.Playing or State.FadingIn or State.FadeOutThenStop || _outgoing is not null;

    /// <summary>True when a track is loaded but paused.</summary>
    public bool IsPaused => _state == State.Paused;

    /// <summary>
    /// Plays <paramref name="path"/> (WAV/OGG/MP3 — whatever SDL_mixer decodes). If music is
    /// already playing the switch is a CROSSFADE over <see cref="CrossfadeSeconds"/>: the old
    /// track ramps out while the new one ramps in, both audible (the incoming
    /// <paramref name="fadeInSeconds"/> applies only when starting from silence). Audio is
    /// decoded once and cached per path for the lifetime of this player.
    /// </summary>
    public void Play(string path, bool loop = true, float fadeInSeconds = 0f)
        => PlayCore(path, loop, fadeInSeconds, _crossfadeSeconds);

    /// <summary>
    /// Same as <see cref="Play(string, bool, float)"/> but with an explicit crossfade
    /// duration for this switch (clamped ≥ 0; 0 switches instantly).
    /// </summary>
    public void Play(string path, float crossfadeSeconds, bool loop = true)
        => PlayCore(path, loop, 0f, Math.Max(0f, crossfadeSeconds));

    void PlayCore(string path, bool loop, float fadeInSeconds, float crossfadeSeconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (_track is not null && _state != State.Idle && _state != State.Paused)
        {
            StartCrossfade(path, loop, crossfadeSeconds);
            return;
        }

        if (_state == State.Paused)
            HardStop(); // a paused track cannot become a different song — start clean

        StartTrack(path, loop, Math.Max(0f, fadeInSeconds));
    }

    /// <summary>
    /// Stops the music and clears the queue. With <paramref name="fadeOutSeconds"/> &gt; 0 the
    /// gain ramps down first (driven by <see cref="Update"/>); otherwise it stops immediately.
    /// A crossfade tail is always stopped immediately.
    /// </summary>
    public void Stop(float fadeOutSeconds = 0f)
    {
        _playlist.Clear();
        _playlistIndex = -1;
        RetireOutgoing();
        if (_track is null)
            return;

        if (fadeOutSeconds <= 0f)
        {
            HardStop();
            return;
        }

        BeginFade(State.FadeOutThenStop, fadeOutSeconds);
    }

    /// <summary>Pauses playback (position kept). Mid-fade fades are frozen at their current gain.</summary>
    public void Pause()
    {
        if (_track is not { } t || _state == State.Paused || _state == State.Idle)
            return;
        t.Pause();
        _state = State.Paused;
    }

    /// <summary>Resumes a paused track at its current gain.</summary>
    public void Resume()
    {
        if (_track is not { } t || _state != State.Paused)
            return;
        t.Resume();
        _state = _fadeFactor >= 1f ? State.Playing : State.FadingIn;
    }

    /// <summary>
    /// Advances fade state machines — call once per frame with a delta in seconds (any
    /// clock). Recomputes and applies the track gain, so bus or <see cref="Volume"/> changes
    /// stay consistent through fades.
    /// </summary>
    public void Update(float delta)
    {
        if (_disposed || delta <= 0f)
            return;

        // The crossfade tail runs independently of the current state machine.
        if (_outgoing is { } outTrack)
        {
            _outFadeElapsed += delta;
            var outFactor = FadeGain(_outFadeFrom, 0f, _outFadeElapsed, _outFadeDuration);
            outTrack.SetGain(GainFor(_volume * outFactor));
            if (_outFadeElapsed >= _outFadeDuration)
                RetireOutgoing();
        }

        switch (_state)
        {
            case State.FadingIn:
                _fadeElapsed += delta;
                _fadeFactor = FadeGain(_fadeFrom, 1f, _fadeElapsed, _fadeDuration);
                if (_fadeElapsed >= _fadeDuration)
                {
                    _fadeFactor = 1f;
                    _state = State.Playing;
                }

                ApplyGain();
                HandleEnded();
                break;

            case State.FadeOutThenStop:
                _fadeElapsed += delta;
                _fadeFactor = FadeGain(_fadeFrom, 0f, _fadeElapsed, _fadeDuration);
                ApplyGain();
                if (_fadeElapsed >= _fadeDuration)
                    HardStop();
                break;

            case State.Playing:
                // Natural end of a non-looping track (polled — no mixer callback).
                ApplyGain();
                HandleEnded();
                break;
        }
    }


    /// <summary>The bus this player sounds on. Live: the tree's gains reach the
    /// playing track immediately (fades multiply on top).</summary>
    public Bus Target { get; set; }

    /// <summary>Per-voice gain: base × the target bus's effective gain.</summary>
    float GainFor(float baseGain) => Math.Clamp(baseGain, 0f, 1f) * Target.EffectiveGain;

    /// <summary>Re-applies gains now (the mixer calls this when the tree changes;
    /// <see cref="Update"/> also reapplies every frame).</summary>
    public void RefreshGain()
    {
        ApplyGain();
        if (_outgoing is { } o)
            o.SetGain(GainFor(_volume * FadeGain(_outFadeFrom, 0f, _outFadeElapsed, _outFadeDuration)));
    }

    /// <summary>The exact gain applied to the current track: Volume × fade × the target
    /// bus's chain to master.</summary>
    public float EffectiveGain() => GainFor(_volume * _fadeFactor);

    /// <summary>Playlist behaviour (Single/Queue/Once). Setting it does not restart anything.</summary>
    public MusicLoopMode Mode
    {
        get => _mode;
        set => _mode = value;
    }

    /// <summary>Default crossfade duration in seconds for track switches (clamped 0..30).</summary>
    public float CrossfadeSeconds
    {
        get => _crossfadeSeconds;
        set => _crossfadeSeconds = Math.Clamp(value, 0f, 30f);
    }

    /// <summary>Path of the track currently attached to the player (null when idle).</summary>
    public string? CurrentTrack { get; private set; }

    /// <summary>The playlist entries (read-only view).</summary>
    public IReadOnlyList<string> Playlist => _playlist;

    /// <summary>Voices audible right now: 2 during a crossfade, 1 while playing, 0 when
    /// silent. Honest observable (polls each voice's real <c>Playing()</c>).</summary>
    public int ActiveTrackCount =>
        (_track is { } t && t.Playing() ? 1 : 0) + (_outgoing is { } o && o.Playing() ? 1 : 0);

    /// <summary>The exact gain of the crossfade tail voice (0 when none) — Volume × fade ×
    /// the target bus's chain, same formula as <see cref="EffectiveGain"/>.</summary>
    public float OutgoingGain() =>
        _outgoing is null ? 0f : GainFor(_volume * FadeGain(_outFadeFrom, 0f, _outFadeElapsed, _outFadeDuration));

    /// <summary>
    /// Appends <paramref name="path"/> to the playlist. If the player is idle this starts it
    /// (the queue modes make it non-looping so the next entry auto-advances).
    /// </summary>
    public void Enqueue(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(path);
        _playlist.Add(path);
        if (_track is null && _outgoing is null && _state == State.Idle && _playlist.Count == 1)
            StartTrack(path, loop: _mode == MusicLoopMode.Single, 0f);
    }

    /// <summary>
    /// Replaces the playlist with <paramref name="paths"/> and starts from the first entry.
    /// <paramref name="loopQueue"/> selects <see cref="MusicLoopMode.Queue"/> (wraps) or
    /// <see cref="MusicLoopMode.Once"/> (stops after the last). If music is playing the first
    /// entry crossfades in over <see cref="CrossfadeSeconds"/>.
    /// </summary>
    public void PlayQueue(IReadOnlyList<string> paths, bool loopQueue = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _playlist.Clear();
        _playlist.AddRange(paths);
        _playlistIndex = -1;
        _mode = loopQueue ? MusicLoopMode.Queue : MusicLoopMode.Once;
        if (_playlist.Count > 0)
            Next(0f);
    }

    /// <summary>
    /// Advances to the next playlist entry (wrapping in <see cref="MusicLoopMode.Queue"/>;
    /// in <see cref="MusicLoopMode.Once"/> past the last entry it stops). Returns false when
    /// there is nothing to play. <paramref name="fadeSeconds"/> &lt; 0 uses
    /// <see cref="CrossfadeSeconds"/>; the switch is a crossfade when music is playing.
    /// </summary>
    public bool Next(float fadeSeconds = -1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_playlist.Count == 0)
            return false;

        var fade = fadeSeconds < 0f ? _crossfadeSeconds : Math.Max(0f, fadeSeconds);
        var idx = _playlistIndex + 1;
        if (idx >= _playlist.Count)
        {
            if (_mode == MusicLoopMode.Queue)
                idx = 0;
            else
            {
                Stop(fade);
                return false;
            }
        }

        _playlistIndex = idx;
        PlayCore(_playlist[idx], loop: _mode == MusicLoopMode.Single, 0f, fade);
        return true;
    }

    /// <summary>
    /// Not supported in v1 — documented no-op. SDL3_mixer takes a loop-start at play time but
    /// has no loop-end: loops run to the end of the audio. Author the loop into the file
    /// instead (see the demo's Art.MusicWav). Kept in the API so callers compile today and
    /// gain it if the backend grows it.
    /// </summary>
    public void SetLoopPoints(float startSeconds, float endSeconds)
    {
        // Intentionally empty — see summary.
    }

    /// <summary>
    /// Pure fade interpolation: linear from <paramref name="from"/> to <paramref name="to"/>
    /// over <paramref name="duration"/> seconds at <paramref name="elapsed"/>. Duration ≤ 0
    /// snaps to <paramref name="to"/>. Exposed for tests and tooling — the playback state
    /// machine runs exactly this math.
    /// </summary>
    public static float FadeGain(float from, float to, float elapsed, float duration)
    {
        if (duration <= 0f)
            return to;
        var t = Math.Clamp(elapsed / duration, 0f, 1f);
        return from + (to - from) * t;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        HardStop();
        foreach (var audio in _cache.Values)
            audio.Dispose();
        _cache.Clear();
        _mixer.Dispose();

        // Reverse the ctor's init pairing.
        SdlMixer.Quit();
        Sdl.Init.Quit();
    }

    void StartTrack(string path, bool loop, float fadeInSeconds)
    {
        var audio = GetOrLoad(path);
        var track = _mixer.CreateTrack();
        track.SetAudio(audio);
        track.Play(0);
        track.SetLoops(loop ? -1 : 0); // -1 = loop forever (SDL_mixer remaining-loops count)
        _track = track;
        CurrentTrack = path;

        if (fadeInSeconds > 0f)
        {
            _fadeFactor = 0f; // the incoming voice starts silent and ramps in
            BeginFade(State.FadingIn, fadeInSeconds);
        }
        else
        {
            _fadeFactor = 1f;
            _state = State.Playing;
        }
        ApplyGain();
    }

    /// <summary>Crossfade switch: the current voice becomes the fade-out tail while the new
    /// track ramps in over the same window (both audible, linear gains summing to 1).</summary>
    void StartCrossfade(string path, bool loop, float seconds)
    {
        RetireOutgoing();
        if (seconds <= 0f)
        {
            HardStop();
            StartTrack(path, loop, 0f);
            return;
        }

        if (_track is { } old)
        {
            _outgoing = old;
            _outFadeFrom = _fadeFactor;
            _outFadeElapsed = 0f;
            _outFadeDuration = seconds;
            _track = null;
        }

        _state = State.Idle;
        _fadeFactor = 0f;
        StartTrack(path, loop, seconds);
    }

    /// <summary>Stops and frees the crossfade tail (immediate).</summary>
    void RetireOutgoing()
    {
        if (_outgoing is { } t)
        {
            t.Stop(0);
            t.Dispose();
            _outgoing = null;
        }
    }

    /// <summary>
    /// Polls the current voice for its natural end (non-looping tracks). With a playlist
    /// active in <see cref="MusicLoopMode.Queue"/>/<see cref="MusicLoopMode.Once"/> the next
    /// entry starts automatically (the "auto-advance"); otherwise the player stops.
    /// </summary>
    void HandleEnded()
    {
        if (_track is not { } t || t.Playing())
            return;

        if (_playlist.Count > 0 && _mode != MusicLoopMode.Single)
        {
            if (Next(0f))
                return;
        }
        HardStop();
    }

    void BeginFade(State state, float duration)
    {
        _fadeFrom = _fadeFactor;
        _fadeElapsed = 0f;
        _fadeDuration = Math.Max(0f, duration);
        _state = state;
    }

    void HardStop()
    {
        if (_track is { } t)
        {
            t.Stop(0);
            t.Dispose();
            _track = null;
        }
        RetireOutgoing();
        CurrentTrack = null;
        _state = State.Idle;
        _fadeFactor = 0f;
    }

    void ApplyGain()
    {
        if (_track is { } t)
            t.SetGain(GainFor(_volume * _fadeFactor));
    }

    MixAudio GetOrLoad(string path)
    {
        if (_cache.TryGetValue(path, out var cached))
            return cached;

        var audio = _mixer.LoadAudio(path, predecode: true);
        _cache[path] = audio;
        return audio;
    }
}
