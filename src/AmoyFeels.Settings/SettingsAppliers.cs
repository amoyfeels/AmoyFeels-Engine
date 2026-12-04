// AmoyFeels.Settings — one-line wiring helpers.
//
// STATED REFERENCE EXCEPTION (engine/ARCHITECTURE.md): this package references
// AmoyFeels.Audio (AudioBus / AudioBusses) so ApplyAudio is a one-liner. Nothing else —
// the renderer, story and window application stay CALLER-SIDE on purpose: a settings
// package must not drag the whole engine in. The exact one-liners are in the XML docs
// below.
//
// AOT-safe: zero reflection. See engine/ARCHITECTURE.md.

using AmoyFeels.Audio;

namespace AmoyFeels.Settings;

/// <summary>
/// Glue helpers so a game wires a loaded <see cref="SettingsData"/> in a few lines:
/// <code>
/// var settings = store.Load();
/// SettingsAppliers.ApplyAudio(settings, busses);
/// renderer.SetVsync(settings.Vsync);            // caller-side, see below
/// </code>
/// </summary>
public static class SettingsAppliers
{
    /// <summary>
    /// Applies the four volume settings to a shared <see cref="AudioBusses"/> table
    /// (Master, Music, Sfx, Ui). Volumes are clamped 0..1 by the table itself.
    /// </summary>
    public static void ApplyAudio(SettingsData settings, AudioBusses busses)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(busses);

        busses.SetVolume(AudioBus.Master, settings.MasterVolume);
        busses.SetVolume(AudioBus.Music, settings.MusicVolume);
        busses.SetVolume(AudioBus.Sfx, settings.SfxVolume);
        busses.SetVolume(AudioBus.Ui, settings.UiVolume);
    }

    // The remaining settings are applied CALLER-SIDE — the one-liners:
    //
    //   Vsync:        renderer.SetVsync(settings.Vsync);               // AmoyFeels.Render
    //   Window size:  new AppWindow(title,
    //                     new int2(settings.WindowWidth, settings.WindowHeight))
    //   TextSpeed:    runner.CharactersPerSecond = settings.TextSpeed;  // AmoyFeels.Story
    //   CameraShake:  gate your ScreenShake / motion effects on settings.CameraShake
    //   Subtitles:    game-side (dialogue/UI)
    //   Language:     game-side (AmoyFeels.Localization / your own tables)
    //
    // Kept out of this package on purpose (stated-reference-exceptions rule): Settings
    // references AmoyFeels.Audio and nothing else.
}
