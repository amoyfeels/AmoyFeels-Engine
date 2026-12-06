// AmoyFeels.Audio — the engine's audio layer on BRUTAL's OpenAL bindings (Brutal.OpenAlApi).
//
// AOT-safe: zero reflection anywhere (source/buffer names are plain structs,
// the WAV parser is hand-rolled over spans). See ARCHITECTURE.md.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Brutal.OpenAlApi;
using Brutal.OpenAlApi.Params;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>Opaque reference to a loaded sound. 0 is invalid.</summary>
public struct SoundHandle
{
    public int Id;
}

/// <summary>
/// Opens the default audio device and plays one-shot sounds on a pooled set of
/// OpenAL sources. Fire-and-forget: <see cref="Play"/> never blocks.
/// </summary>
public sealed class AudioPlayer : IDisposable
{
    const int SampleRate = 44_100;
    const int SourcePoolSize = 16;

    readonly Device _device;
    readonly Context _context;
    readonly List<AlBuffer> _buffers = [];
    readonly AlSource[] _sources = new AlSource[SourcePoolSize];
    int _nextSource;
    readonly float[] _sourceBase = new float[SourcePoolSize];
    readonly Bus[] _sourceBus = new Bus[SourcePoolSize];
    bool _disposed;

    /// <summary>Opens the default output device and makes its context current.</summary>
    /// <exception cref="InvalidOperationException">No audio device is available.</exception>
    public AudioPlayer()
    {
        try
        {
            _device = Alc.OpenDevice();
        }
        catch (AlcException ex)
        {
            throw new InvalidOperationException("AmoyFeels.Audio: no default audio device available (alcOpenDevice failed).", ex);
        }

        _context = _device.CreateContext();
        _context.MakeCurrent();
        Al.GenSources(_sources.AsSpan());
    }

    /// <summary>Synthesises a sine tone (44.1 kHz, 16-bit mono) and uploads it as a one-shot buffer.</summary>
    public SoundHandle LoadTone(float frequencyHz, float seconds, float volume = 0.5f)
    {
        if (seconds <= 0f)
            throw new ArgumentOutOfRangeException(nameof(seconds), "AmoyFeels.Audio: tone length must be positive.");
        if (frequencyHz <= 0f)
            throw new ArgumentOutOfRangeException(nameof(frequencyHz), "AmoyFeels.Audio: tone frequency must be positive.");

        var sampleCount = (int)(SampleRate * seconds);
        var pcm = new short[sampleCount];
        var amplitude = short.MaxValue * Math.Clamp(volume, 0f, 1f);
        for (var i = 0; i < sampleCount; i++)
            pcm[i] = (short)(Math.Sin(2 * Math.PI * frequencyHz * i / SampleRate) * amplitude);

        return Upload(AlFormat.Mono16, MemoryMarshal.AsBytes(pcm.AsSpan()), SampleRate);
    }

    /// <summary>
    /// Uploads a minimal PCM WAV (RIFF/WAVE, 8- or 16-bit mono/stereo). Throws on
    /// anything else — no reflection, just span parsing.
    /// </summary>
    public SoundHandle LoadWav(byte[] wavFileBytes)
    {
        ArgumentNullException.ThrowIfNull(wavFileBytes);
        var span = wavFileBytes.AsSpan();

        if (span.Length < 44 || !span[..4].SequenceEqual("RIFF"u8) || !span.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new ArgumentException("AmoyFeels.Audio: not a RIFF/WAVE file.", nameof(wavFileBytes));

        var haveFmt = false;
        var channels = 0;
        var sampleRate = 0;
        var bitsPerSample = 0;
        var data = ReadOnlySpan<byte>.Empty;

        var offset = 12;
        while (offset + 8 <= span.Length)
        {
            var chunkId = span.Slice(offset, 4);
            var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset + 4));
            if (chunkSize < 0)
                throw new ArgumentException("AmoyFeels.Audio: corrupt WAV chunk size.", nameof(wavFileBytes));
            var body = span.Slice(offset + 8, Math.Min(chunkSize, span.Length - offset - 8));

            if (chunkId.SequenceEqual("fmt "u8))
            {
                if (body.Length < 16)
                    throw new ArgumentException("AmoyFeels.Audio: WAV fmt chunk too small.", nameof(wavFileBytes));
                var formatTag = BinaryPrimitives.ReadInt16LittleEndian(body[..2]);
                if (formatTag != 1)
                    throw new NotSupportedException($"AmoyFeels.Audio: only PCM WAV supported (format tag {formatTag}).");
                channels = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(4, 4));
                bitsPerSample = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(14, 2));
                haveFmt = true;
            }
            else if (chunkId.SequenceEqual("data"u8))
            {
                data = body;
            }

            offset += 8 + chunkSize + (chunkSize & 1); // chunks are word-aligned
        }

        if (!haveFmt || data.IsEmpty)
            throw new ArgumentException("AmoyFeels.Audio: WAV is missing a fmt or data chunk.", nameof(wavFileBytes));

        var alFormat = (channels, bitsPerSample) switch
        {
            (1, 8) => AlFormat.Mono8,
            (1, 16) => AlFormat.Mono16,
            (2, 8) => AlFormat.Stereo8,
            (2, 16) => AlFormat.Stereo16,
            _ => throw new NotSupportedException($"AmoyFeels.Audio: unsupported WAV layout ({channels} ch, {bitsPerSample}-bit)."),
        };

        return Upload(alFormat, data, sampleRate);
    }

    /// <summary>Fire-and-forget playback on the next pooled source (the pool steals the
    /// oldest slot when busy).</summary>
    /// <param name="sound">The loaded sound.</param>
    /// <param name="volume">Per-play volume 0..1 (clamped).</param>
    /// <param name="bus">Mixing bus; effective gain = volume × the bus's chain to master.</param>
    /// <param name="pitch">Playback pitch multiplier (clamped 0.01..4).</param>
    public void Play(SoundHandle sound, float volume = 1f, Bus? bus = null, float pitch = 1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var slot = _nextSource;
        var source = _sources[slot];
        _nextSource = (_nextSource + 1) % _sources.Length;

        _sourceBase[slot] = Math.Clamp(volume, 0f, 1f);
        _sourceBus[slot] = bus ?? throw new ArgumentNullException(nameof(bus), "AmoyFeels.Audio: Play needs a bus (the mixer's tree is the gain authority).");

        if (source.State == AlSourceState.Playing)
            source.Stop();

        source.Buffer = GetBuffer(sound);
        source.Gain = EffectiveGain(_sourceBase[slot], _sourceBus[slot]);
        source.Set(AlSourcef.Pitch, Math.Clamp(pitch, 0.01f, 4f));
        source.Play();
    }

    /// <summary>Sets the listener's world position and facing (world up is +Y).</summary>
    public void SetListener(float3 position, float3 forward)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Al.Listener.Position = position;

        var length = MathF.Sqrt(forward.X * forward.X + forward.Y * forward.Y + forward.Z * forward.Z);
        var at = length > 1e-6f
            ? new float3(forward.X / length, forward.Y / length, forward.Z / length)
            : new float3(0, 0, -1);

        var up = new float3(0, 1, 0);
        if (MathF.Abs(at.X * up.X + at.Y * up.Y + at.Z * up.Z) > 0.99f)
            up = new float3(0, 0, 1);

        Al.Listener.Orientation = (at, up);
    }

    /// <summary>Stops every playing source.</summary>
    public void StopAll()
    {
        foreach (var source in _sources)
            if (source.State == AlSourceState.Playing)
                source.Stop();
    }

    /// <summary>The exact gain <see cref="Play"/> applies: baseVolume × the bus's
    /// effective gain (chain to master; mute/solo/duck honoured). Verification seam.</summary>
    public float EffectiveGain(float baseVolume, Bus bus) => Math.Clamp(baseVolume, 0f, 1f) * bus.EffectiveGain;

    /// <summary>Re-applies gains to playing voices — the mixer calls this when the tree
    /// changes; a running sound ducks live when a bus turns down.</summary>
    public void RefreshSourceGains()
    {
        for (var i = 0; i < _sources.Length; i++)
            if (_sources[i].State == AlSourceState.Playing)
                _sources[i].Gain = EffectiveGain(_sourceBase[i], _sourceBus[i]);
    }

    /// <summary>True when any playing voice sits on <paramref name="bus"/> or under it —
    /// the duck rules' activity probe.</summary>
    public bool AnyPlayingUnder(Bus bus)
    {
        for (var i = 0; i < _sources.Length; i++)
            if (_sources[i].State == AlSourceState.Playing && _sourceBus[i].IsUnder(bus))
                return true;
        return false;
    }

    /// <summary>The live backend gain of a pooled voice slot — the verification seam:
    /// what the hardware actually received (asserts that tree changes reach playing
    /// voices, not just the cached numbers).</summary>
    public float SourceGain(int slot) => _sources[Math.Clamp(slot, 0, _sources.Length - 1)].Gain;

    /// <summary>Uploads already-decoded linear PCM as a playable sound. The packed
    /// format follows the engine convention (channels &lt;&lt; 8) | bits — see Sound.</summary>
    public SoundHandle UploadDecoded(byte[] pcm, int packedFormat, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        var alFormat = packedFormat switch
        {
            0x108 => AlFormat.Mono8,
            0x110 => AlFormat.Mono16,
            0x208 => AlFormat.Stereo8,
            0x210 => AlFormat.Stereo16,
            _ => throw new NotSupportedException($"AmoyFeels.Audio: unsupported PCM layout (packed format {packedFormat})."),
        };
        return Upload(alFormat, pcm, sampleRate);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        StopAll();
        Al.DeleteSources(_sources);
        Al.DeleteBuffers(CollectionsMarshal.AsSpan(_buffers));
        Context.MakeCurrent(null); // release the context before it is destroyed
        _context.Dispose();
        _device.Dispose();
    }

    AlBuffer GetBuffer(SoundHandle sound)
    {
        if (sound.Id < 1 || sound.Id > _buffers.Count)
            throw new ArgumentException($"AmoyFeels.Audio: invalid SoundHandle ({sound.Id}).", nameof(sound));
        return _buffers[sound.Id - 1];
    }

    SoundHandle Upload(AlFormat format, ReadOnlySpan<byte> pcm, int sampleRate)
    {
        var buffer = Al.GenBuffer();
        buffer.SetData(format, pcm, sampleRate);
        _buffers.Add(buffer);
        return new SoundHandle { Id = _buffers.Count };
    }
}
