// AmoyFeels.Audio — the mixer: one gain authority over every sound.
//
// The customer's picture (the whole surface):
//   var sfx   = Audio.CreateBus("sfx");
//   var steps = Audio.CreateBus("steps", sfx);      // any depth
//   Audio.Play(coin, steps);
//   Audio.Gain["steps"] = 0.6f;                      // live; playing voices follow
//
// Master is the base everything flows through; the buses below it are whatever the
// game makes. Mute/solo/duck rules all resolve here — the backends (OpenAL voices,
// the SDL_mixer streaming channel) only ever hear the resolved gain.
// AOT-safe: plain objects, hand-rolled decoding, zero reflection.

namespace AmoyFeels;

/// <summary>
/// The mixer — the single gain authority for the game's audio. Owned by
/// <see cref="Game"/> (<c>Audio</c>), created once; buses hang under
/// <see cref="Master"/> in whatever shape the game wants.
/// Works without an audio device (headless/CI): the tree, gains and settings behave
/// exactly the same, playback is simply silent.
/// </summary>
public sealed class Audio : IDisposable
{
    readonly Dictionary<string, Bus> _buses = new(StringComparer.Ordinal);
    readonly List<DuckRule> _ducks = [];
    readonly AudioPlayer? _voices;      // OpenAL one-shots (null = no device: silent)
    readonly MusicPlayer? _music;       // the SDL_mixer streaming channel (null = silent)
    readonly Dictionary<Sound, SoundHandle> _soundHandles = [];
    bool _soloActive;
    bool _disposed;

    /// <summary>Raised whenever the tree changes (gain/mute/solo/duck) — the settings
    /// glue and tools listen and persist. Not game vocabulary.</summary>
    public event Action? TreeChanged;

    sealed record DuckRule(Bus From, Bus To, float Factor);

    /// <summary>Creates the mixer. Without an audio device everything stays silent
    /// but the tree semantics are identical (headless-friendly).</summary>
    public Audio()
    {
        Master = new Bus(this, "master", null);
        _buses["master"] = Master;

        // Each backend fails independently: a machine without an output device runs
        // silently, one without a music device keeps its sfx (the P5 lesson: a device-less
        // machine runs silently, it does not crash — the tree behaves identically).
        try
        {
            _voices = new AudioPlayer();
        }
        catch (Exception)
        {
            _voices = null;
        }

        try
        {
            _music = new MusicPlayer(Master);
        }
        catch (Exception)
        {
            _music = null;
        }
    }

    /// <summary>The base. Every sound flows through it; it can never be removed.
    /// Its <see cref="Bus.Gain"/> scales everything.</summary>
    public Bus Master { get; }

    /// <summary>True when no one-shot voice device is available — sfx playback is
    /// silent (the tree still behaves exactly the same — headless-friendly).</summary>
    public bool Silent => _voices is null;

    /// <summary>The pooled OpenAL voice channel (one-shots, tones, listener). Null when
    /// the machine has no output device. Prefer <see cref="Play"/> — this accessor is
    /// for the low-level seams (procedural tones, listener position).</summary>
    public AudioPlayer? Voices => _voices;

    /// <summary>
    /// Creates a bus under <paramref name="parent"/> (default: <see cref="Master"/>).
    /// Any depth. Names are unique within the mixer (the settings file speaks them).
    /// </summary>
    /// <exception cref="ArgumentException">The name is empty or already taken.</exception>
    public Bus CreateBus(string name, Bus? parent = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_buses.ContainsKey(name))
            throw new ArgumentException($"AmoyFeels.Audio: a bus named '{name}' already exists.", nameof(name));

        var bus = new Bus(this, name, parent ?? Master);
        (parent ?? Master).AddChild(bus);
        _buses[name] = bus;
        NotifyTreeChanged(bus);   // tools/persistence see the new node
        return bus;
    }

    /// <summary>Every bus in the mixer (master included), for settings/tools.</summary>
    public IEnumerable<Bus> Buses => _buses.Values;

    /// <summary>Looks a bus up by name (what settings and docs speak), or null.</summary>
    public Bus? FindBus(string name) =>
        name is not null && _buses.TryGetValue(name, out var bus) ? bus : null;

    /// <summary>
    /// Plays a sound on a bus. OnLoad sounds fire-and-forget on pooled voices (the
    /// pool steals the oldest slot when busy); Stream sounds ride the streaming
    /// channel (one at a time — crossfade territory, see <see cref="Music"/>).
    /// </summary>
    public void Play(Sound sound, Bus bus, float gain = 1f, float pitch = 1f)
    {
        ArgumentNullException.ThrowIfNull(sound);
        ArgumentNullException.ThrowIfNull(bus);
        if (_disposed)
            return;

        if (sound.Policy == SoundLoad.Stream)
        {
            if (_music is null)
                return;
            _music.Target = bus;
            _music.Play(sound.Path, loop: false);
            return;
        }

        if (_voices is null)
            return;
        if (!sound.TryDecode())
            throw new NotSupportedException(
                $"AmoyFeels.Audio: '{System.IO.Path.GetFileName(sound.Path)}' cannot decode to memory with the bundled codecs; " +
                "load it with SoundLoad.Stream (the natural home of compressed formats).");

        if (!_soundHandles.TryGetValue(sound, out var handle))
        {
            handle = _voices.UploadDecoded(sound.Pcm!, sound.PcmFormat, sound.SampleRate);
            _soundHandles[sound] = handle;
        }
        _voices.Play(handle, gain, bus, pitch);
    }

    /// <summary>The streaming channel (music/ambience): fades, queue, crossfade.
    /// Streams play on its <see cref="MusicPlayer.Target"/> bus. Null when no audio
    /// device — a machine without an output device runs silently.</summary>
    public MusicPlayer? Music => _music;

    /// <summary>
    /// A duck rule: while anything sounds under <paramref name="from"/>,
    /// <paramref name="to"/> plays at ×<paramref name="factor"/> (0..1). The classic
    /// "music ducks under voices". Live — evaluated as playback starts and stops.
    /// </summary>
    public void AddDuck(Bus from, Bus to, float factor = 0.5f)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        _ducks.Add(new DuckRule(from, to, Math.Clamp(factor, 0f, 1f)));
        NotifyTreeChanged(to);
    }

    /// <summary>Sets a bus's own gain — the indexed sugar of <see cref="Bus.Gain"/>.</summary>
    public float this[string busName]
    {
        get => FindBus(busName)?.Gain ?? throw new KeyNotFoundException($"AmoyFeels.Audio: no bus '{busName}'.");
        set
        {
            var bus = FindBus(busName) ?? throw new KeyNotFoundException($"AmoyFeels.Audio: no bus '{busName}'.");
            bus.Gain = value;
        }
    }

    /// <summary>
    /// Advances duck evaluation and music fades/crossfades/queues (the owned loop calls
    /// this each frame — games never need to). Harmless to call yourself.
    /// </summary>
    public void Update(float deltaSeconds)
    {
        RecomputeDucks();
        _music?.Update(deltaSeconds);
    }

    // ---- the gain engine -------------------------------------------------

    internal void NotifyTreeChanged(Bus changed)
    {
        _ = changed;
        RecomputeDucks();
        TreeChanged?.Invoke();
    }

    internal bool IsSilenced(Bus bus)
    {
        // Mute anywhere up the chain silences the whole subtree.
        for (Bus? b = bus; b is not null; b = b.Parent)
            if (b.Mute)
                return true;
        return _soloActive && !UnderAnySolo(bus);
    }

    bool UnderAnySolo(Bus bus)
    {
        foreach (var kv in _buses)
            if (kv.Value.Solo && bus.IsUnder(kv.Value))
                return true;
        return false;
    }

    void RecomputeDucks()
    {
        var soloActive = false;
        foreach (var kv in _buses)
            if (kv.Value.Solo)
                soloActive = true;
        _soloActive = soloActive;

        foreach (var kv in _buses)
            kv.Value.DuckFactor = 1f;
        foreach (var rule in _ducks)
        {
            if (!AnyPlayingUnder(rule.From))
                continue;
            rule.To.Walk(b => b.DuckFactor *= rule.Factor);
        }
        RecomputeGains(Master);
    }

    void RecomputeGains(Bus root)
    {
        // The cached chain product: own gain × ancestors × master × duck.
        root.Walk(b => b._cached = b.ChainGain() * b.DuckFactor);
        _voices?.RefreshSourceGains();
        _music?.RefreshGain();
    }

    bool AnyPlayingUnder(Bus bus)
    {
        if (_voices is not null && _voices.AnyPlayingUnder(bus))
            return true;
        return _music is { IsPlaying: true } && _music.Target.IsUnder(bus);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _voices?.Dispose();
        _music?.Dispose();
    }
}
