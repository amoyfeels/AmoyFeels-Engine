// AmoyFeels.Audio — a loaded sound and its loading policy.
//
// The engine serves whatever the game brings: WAV/ADPCM one-shots decode to memory
// (instant play), compressed streams (ogg/mp3/opus …) ride the streaming channel.
// Defaults follow the house recommendation; the game's explicit choice always wins.
// AOT-safe: hand-rolled span decoding, zero reflection.

using System.Buffers.Binary;

namespace AmoyFeels;

/// <summary>
/// How a sound is loaded. <see cref="Sound.Load"/> picks by file extension when the
/// game does not say (the recommendation: one-shots decode to memory, long-form
/// audio streams) — an explicit value here always wins.
/// </summary>
public enum SoundLoad
{
    /// <summary>
    /// Decode the whole file into memory at load — instant playback, no streaming
    /// cost. Default for one-shot sfx (.wav/.adpcm). The natural home of footsteps,
    /// coins, UI blips.
    /// </summary>
    OnLoad,

    /// <summary>
    /// Streamed while playing — constant tiny memory, right for music, ambience and
    /// long voice lines. Default for compressed formats (.opus/.ogg/.mp3).
    /// </summary>
    Stream,
}

/// <summary>
/// A loaded sound. Create with <see cref="Load"/>, play with <see cref="Audio.Play"/>.
/// Sample rate and channels are whatever the file carries — the engine never resamples
/// behind the game's back (mono sounds stay the 3D-friendly choice for positioned
/// effects; that is a suggestion, not a gate).
/// </summary>
public sealed class Sound
{
    Sound(string path, SoundLoad policy, byte[] fileBytes)
    {
        Path = path;
        Policy = policy;
        _file = fileBytes;
    }

    readonly byte[] _file;

    // Decoded on first play (on-load sounds): linear PCM + OpenAL layout facts.
    internal byte[]? Pcm;
    internal int PcmFormat;      // 0x1100..0x1103-style layout id understood by Audio
    internal int SampleRate;
    internal bool Decoded;

    /// <summary>The file the sound was loaded from.</summary>
    public string Path { get; }

    /// <summary>The loading policy in force (explicit, or the extension default).</summary>
    public SoundLoad Policy { get; }

    /// <summary>
    /// Loads a sound file. With <paramref name="policy"/> omitted the file extension
    /// decides (the house recommendation): <c>.wav</c>/<c>.adpcm</c> → OnLoad,
    /// <c>.opus</c>/<c>.ogg</c>/<c>.mp3</c> → Stream, anything else → OnLoad.
    /// An explicit policy always wins.
    /// </summary>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    public static Sound Load(string path, SoundLoad? policy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new FileNotFoundException($"AmoyFeels.Audio: sound file not found: {path}", path);

        var bytes = File.ReadAllBytes(path);
        return new Sound(path, policy ?? DefaultPolicyFor(path), bytes);
    }

    /// <summary>The house recommendation, by file extension: one-shots to memory,
    /// compressed long-form to the stream. Public so tools/docs can show the table.</summary>
    public static SoundLoad DefaultPolicyFor(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".opus" or ".ogg" or ".mp3" => SoundLoad.Stream,
            _ => SoundLoad.OnLoad,   // .wav, .adpcm and the unknown (honest default)
        };
    }

    /// <summary>Decodes this sound's bytes to linear PCM on first use (OnLoad policy).
    /// WAV (8/16-bit PCM) and IMA-ADPCM WAV are decoded here; other codecs report
    /// false and the caller points the game at Stream (the codecs' natural home).</summary>
    internal bool TryDecode()
    {
        if (Decoded)
            return Pcm is not null;
        Decoded = true;
        return WavDecode.TryDecode(_file, out Pcm, out PcmFormat, out SampleRate);
    }

    /// <summary>The raw file bytes (the streaming channel feeds decoders with these).</summary>
    internal ReadOnlySpan<byte> FileBytes => _file;
}

/// <summary>
/// The one-shot decoder: RIFF/WAVE containers with PCM (format 1) or IMA-ADPCM
/// (format 0x11). Hand-rolled over spans — deterministic, AOT-safe, no dependencies.
/// </summary>
internal static class WavDecode
{
    /// <summary>OpenAL-style layout: (channels, bits) packed — 1/2 channels × 8/16 bit.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> file, out byte[] pcm, out int format, out int sampleRate)
    {
        pcm = [];
        format = 0;
        sampleRate = 0;

        if (file.Length < 44 || !file[..4].SequenceEqual("RIFF"u8) || !file.Slice(8, 4).SequenceEqual("WAVE"u8))
            return false;

        var channels = 0;
        var bits = 0;
        var formatTag = 0;
        ReadOnlySpan<byte> data = default;

        var offset = 12;
        while (offset + 8 <= file.Length)
        {
            var chunkId = file.Slice(offset, 4);
            var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(file.Slice(offset + 4));
            if (chunkSize < 0)
                return false;
            var body = file.Slice(offset + 8, Math.Min(chunkSize, file.Length - offset - 8));

            if (chunkId.SequenceEqual("fmt "u8))
            {
                if (body.Length < 16)
                    return false;
                formatTag = BinaryPrimitives.ReadInt16LittleEndian(body[..2]);
                channels = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(4, 4));
                bits = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(14, 2));
            }
            else if (chunkId.SequenceEqual("data"u8))
            {
                data = body;
            }

            offset += 8 + chunkSize + (chunkSize & 1);
        }

        if (channels is not (1 or 2) || data.IsEmpty || sampleRate <= 0)
            return false;

        if (formatTag == 1 && bits is 8 or 16)
        {
            pcm = data.ToArray();
            format = Packed(channels, bits);
            return true;
        }

        if (formatTag == 0x11 && bits == 4)
            return DecodeImaAdpcm(data, channels, out pcm, out format, sampleRate);

        return false;
    }

    static int Packed(int channels, int bits) => (channels << 8) | bits;

    // IMA-ADPCM → 16-bit PCM. The classic game-sfx compression: tiny files, tiny decode.
    static bool DecodeImaAdpcm(ReadOnlySpan<byte> data, int channels, out byte[] pcm, out int format, int sampleRate)
    {
        pcm = [];
        format = Packed(channels, 16);
        _ = sampleRate;

        // Per-channel step tables (standard 89-entry IMA-ADPCM table, indices 0..88).
        ReadOnlySpan<int> stepTable =
        [
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31,
            34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
            724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024,
            3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
        ];
        ReadOnlySpan<int> indexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

        var blockAlign = channels * 256; // standard 256-byte blocks (4-bit mono pairs)
        if (blockAlign <= 0)
            return false;

        var output = new List<short>(data.Length * 2);
        var predictor = new int[channels];
        var stepIndex = new int[channels];

        for (var blockStart = 0; blockStart + blockAlign <= data.Length; blockStart += blockAlign)
        {
            var block = data.Slice(blockStart, blockAlign);
            // Block preamble: per channel 4 bytes (predictor int16, stepIndex int16, reserved).
            for (var ch = 0; ch < channels; ch++)
            {
                predictor[ch] = BinaryPrimitives.ReadInt16LittleEndian(block.Slice(ch * 4, 2));
                stepIndex[ch] = Math.Clamp((int)BinaryPrimitives.ReadInt16LittleEndian(block.Slice(ch * 4 + 2, 2)), 0, 88);
                output.Add((short)predictor[ch]);
            }

            var body = block.Slice(channels * 4);
            var nibbleChannel = 0;
            foreach (var b in body)
            {
                for (var half = 0; half < 2; half++)
                {
                    var nibble = half == 0 ? b & 0xF : b >> 4;
                    var ch = nibbleChannel++ % channels;

                    var step = stepTable[stepIndex[ch]];
                    var diff = step >> 3;
                    if ((nibble & 1) != 0) diff += step >> 2;
                    if ((nibble & 2) != 0) diff += step >> 1;
                    if ((nibble & 4) != 0) diff += step;
                    predictor[ch] = (nibble & 8) != 0 ? predictor[ch] - diff : predictor[ch] + diff;
                    predictor[ch] = Math.Clamp(predictor[ch], short.MinValue, short.MaxValue);
                    stepIndex[ch] = Math.Clamp(stepIndex[ch] + indexTable[nibble], 0, 88);
                    output.Add((short)predictor[ch]);
                }
            }
        }

        if (output.Count == 0)
            return false;

        pcm = new byte[output.Count * 2];
        for (var i = 0; i < output.Count; i++)
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), output[i]);
        return true;
    }
}
