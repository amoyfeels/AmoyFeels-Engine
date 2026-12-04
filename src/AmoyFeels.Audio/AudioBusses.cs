// AmoyFeels.Audio — volume busses.
//
// AOT-safe: plain enum + float table, zero reflection. See engine/ARCHITECTURE.md.

namespace AmoyFeels.Audio;

/// <summary>
/// Mixing busses. Every played sound is scaled by its bus volume AND <see cref="AudioBus.Master"/>.
/// Effective gain = per-play volume × bus volume × master volume.
/// </summary>
public enum AudioBus
{
    /// <summary>Global mute/volume knob — multiplies every other bus.</summary>
    Master,

    /// <summary>Streamed music (<see cref="MusicPlayer"/>).</summary>
    Music,

    /// <summary>Gameplay one-shots: footsteps, impacts, pickups.</summary>
    Sfx,

    /// <summary>Interface feedback: clicks, confirms, alerts.</summary>
    Ui,
}

/// <summary>
/// Shared volume table for the mixing busses. Values are clamped to 0..1 (no throw — a
/// settings slider should never crash the game). Create ONE instance and pass it to both
/// <see cref="AudioPlayer"/> and <see cref="MusicPlayer"/> so a single
/// <c>SetVolume</c> reaches every sound; each class also forwards
/// <c>SetBusVolume/GetBusVolume</c> here for convenience.
/// </summary>
public sealed class AudioBusses
{
    // Master, Music, Sfx, Ui — indexed by (int)AudioBus.
    readonly float[] _volumes = [1f, 1f, 1f, 1f];

    /// <summary>Sets a bus volume, clamped to 0..1.</summary>
    public void SetVolume(AudioBus bus, float volume) => _volumes[(int)bus] = Math.Clamp(volume, 0f, 1f);

    /// <summary>Gets a bus volume (0..1).</summary>
    public float GetVolume(AudioBus bus) => _volumes[(int)bus];

    /// <summary>
    /// The gain actually applied to a play: <paramref name="baseGain"/> × bus × master.
    /// <paramref name="baseGain"/> is the per-play (or per-track) volume, clamped to 0..1.
    /// </summary>
    public float Effective(float baseGain, AudioBus bus) =>
        Math.Clamp(baseGain, 0f, 1f) * _volumes[(int)bus] * _volumes[(int)AudioBus.Master];
}
