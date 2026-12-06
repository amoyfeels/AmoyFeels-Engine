using AmoyFeels;
// AmoyFeels.Settings — one-line wiring helpers.
//
// STATED REFERENCE EXCEPTION (ARCHITECTURE.md): this package references
// AmoyFeels.Audio (the mixer) so ApplyAudio is a one-liner. Nothing else —
// the renderer, story and window application stay CALLER-SIDE on purpose: a settings
// package must not drag the whole engine in. The exact one-liners are in the XML docs
// below.
//
// AOT-safe: zero reflection. See ARCHITECTURE.md.


namespace AmoyFeels;

/// <summary>
/// Glue helpers so a game wires a loaded <see cref="SettingsData"/> in a few lines:
/// <code>
/// var settings = store.Load();
/// SettingsAppliers.ApplyAudio(settings, audio);
/// renderer.SetVsync(settings.Vsync);            // caller-side, see below
/// </code>
/// </summary>
public static class SettingsAppliers
{
    /// <summary>
    /// Applies the four volume settings to the mixer's named buses: "master" always;
    /// "music", "sfx" and "ui" when the game created buses by those names. The mixer
    /// is the game's own tree — this maps the legacy settings shortcuts onto whatever
    /// exists (creating the buses is <c>Audio.CreateBus</c>'s job, never ours).
    /// Volumes are clamped 0..1 by the tree itself.
    /// </summary>
    public static void ApplyAudio(SettingsData settings, Audio audio)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);

        audio.Master.Gain = settings.MasterVolume;
        if (audio.FindBus("music") is { } music) music.Gain = settings.MusicVolume;
        if (audio.FindBus("sfx") is { } sfx) sfx.Gain = settings.SfxVolume;
        if (audio.FindBus("ui") is { } ui) ui.Gain = settings.UiVolume;
    }

    /// <summary>
    /// Binds the mixer to the game's settings file — the feature-owned persistence,
    /// in one line: <c>SettingsAppliers.BindMixer(audio, store);</c>. Restores
    /// <c>mixer.gain.&lt;bus&gt;</c>/<c>mixer.mute.&lt;bus&gt;</c> keys on bind and writes
    /// every tree change back (immediate — settings writes are cheap and lossless).
    /// </summary>
    public static void BindMixer(Audio audio, SettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(store);

        var data = store.Load();
        foreach (var bus in audio.Buses)
        {
            foreach (var (key, value) in data.Extra)
            {
                if (key == $"mixer.gain.{bus.Name}" &&
                    float.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var gain))
                    bus.Gain = gain;
                else if (key == $"mixer.mute.{bus.Name}")
                    bus.Mute = value is "1" or "true";
            }
        }

        audio.TreeChanged += () =>
        {
            var d = store.Load();
            foreach (var bus in audio.Buses)
            {
                d.SetExtra($"mixer.gain.{bus.Name}", bus.Gain.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                d.SetExtra($"mixer.mute.{bus.Name}", bus.Mute ? "1" : "0");
            }
            store.Save(d);
        };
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
