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

namespace AmoyFeels.Audio;

/// <summary>
/// Plays one looping music track with fades, pause/resume and bus volume. Create one per
/// process; pass the same <see cref="AudioBusses"/> as the <see cref="AudioPlayer"/> so
/// <c>SetBusVolume(AudioBus.Music/Master, …)</c> reaches both. Call
/// <see cref="Update"/> once per frame with a delta in seconds (any clock — the class is
/// clock-agnostic).
/// </summary>
public sealed class MusicPlayer : IDisposable
{
    /// <summary>Fade-out applied to the outgoing track when <see cref="Play"/> switches songs.</summary>
    public const float TrackTransitionFadeSeconds = 0.4f;

    const uint DefaultPlaybackDevice = 0xFFFFFFFFu; // SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK

    enum State
    {
        Idle,
        Playing,
        FadingIn,
        FadeOutThenPlay,
        FadeOutThenStop,
        Paused,
    }

    readonly AudioBusses _busses;
    readonly Dictionary<string, MixAudio> _cache = [];
    MixMixer _mixer;
    MixTrack? _track;

    State _state = State.Idle;
    float _volume = 1f;
    float _fadeFactor = 0f;
    float _fadeFrom = 0f;
    float _fadeElapsed;
    float _fadeDuration;
    string? _pendingPath;
    bool _pendingLoop = true;
    float _pendingFadeIn;
    bool _disposed;

    /// <summary>
    /// Opens the default audio device through SDL3_mixer. Shares the machine's audio
    /// output with the OpenAL-based <see cref="AudioPlayer"/> (both may be open at once).
    /// </summary>
    /// <exception cref="InvalidOperationException">No audio device is available.</exception>
    public MusicPlayer(AudioBusses? busses = null)
    {
        _busses = busses ?? new AudioBusses();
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
    public bool IsPlaying => _state is State.Playing or State.FadingIn or State.FadeOutThenPlay or State.FadeOutThenStop;

    /// <summary>True when a track is loaded but paused.</summary>
    public bool IsPaused => _state == State.Paused;

    /// <summary>
    /// Plays <paramref name="path"/> (WAV/OGG/MP3 — whatever SDL_mixer decodes). If music is
    /// already playing it fades out over <see cref="TrackTransitionFadeSeconds"/> and then
    /// starts the new track with its fade-in (no crossfade in v1). Audio is decoded once and
    /// cached per path for the lifetime of this player.
    /// </summary>
    public void Play(string path, bool loop = true, float fadeInSeconds = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (_track is not null && _state != State.Idle && _state != State.Paused)
        {
            // Transition: fade the current track out, then start the pending one.
            _pendingPath = path;
            _pendingLoop = loop;
            _pendingFadeIn = Math.Max(0f, fadeInSeconds);
            BeginFade(State.FadeOutThenPlay, TrackTransitionFadeSeconds);
            return;
        }

        if (_state == State.Paused)
            HardStop(); // a paused track cannot become a different song — start clean

        StartTrack(path, loop, Math.Max(0f, fadeInSeconds));
    }

    /// <summary>
    /// Stops the music. With <paramref name="fadeOutSeconds"/> &gt; 0 the gain ramps down first
    /// (driven by <see cref="Update"/>); otherwise it stops immediately.
    /// </summary>
    public void Stop(float fadeOutSeconds = 0f)
    {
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
                break;

            case State.FadeOutThenPlay:
                _fadeElapsed += delta;
                _fadeFactor = FadeGain(_fadeFrom, 0f, _fadeElapsed, _fadeDuration);
                ApplyGain();
                if (_fadeElapsed >= _fadeDuration)
                {
                    var path = _pendingPath!;
                    var loop = _pendingLoop;
                    var fadeIn = _pendingFadeIn;
                    _pendingPath = null;
                    HardStop();
                    StartTrack(path, loop, fadeIn);
                }

                break;

            case State.FadeOutThenStop:
                _fadeElapsed += delta;
                _fadeFactor = FadeGain(_fadeFrom, 0f, _fadeElapsed, _fadeDuration);
                ApplyGain();
                if (_fadeElapsed >= _fadeDuration)
                    HardStop();
                break;

            case State.Playing:
                // Natural end of a non-looping track.
                if (_track is { } t && !t.Playing())
                    HardStop();
                break;
        }
    }

    /// <summary>Sets a bus volume on the shared table (clamped 0..1) and re-applies the gain.</summary>
    public void SetBusVolume(AudioBus bus, float volume)
    {
        _busses.SetVolume(bus, volume);
        ApplyGain();
    }

    /// <summary>Gets a bus volume from the shared table (0..1).</summary>
    public float GetBusVolume(AudioBus bus) => _busses.GetVolume(bus);

    /// <summary>The exact gain applied to the current track: Volume × fade × Music × Master.</summary>
    public float EffectiveGain() => _busses.Effective(_volume * _fadeFactor, AudioBus.Music);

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

        if (fadeInSeconds > 0f)
            BeginFade(State.FadingIn, fadeInSeconds);
        else
        {
            _fadeFactor = 1f;
            _state = State.Playing;
            ApplyGain();
        }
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

        _state = State.Idle;
        _pendingPath = null;
        _fadeFactor = 0f;
    }

    void ApplyGain()
    {
        if (_track is { } t)
            t.SetGain(_busses.Effective(_volume * _fadeFactor, AudioBus.Music));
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
