// AmoyFeels.Settings — the settings snapshot.
//
// AOT-safe: plain fields + a List of key/value pairs for game-specific values.
// Zero reflection. See engine/ARCHITECTURE.md.

namespace AmoyFeels.Settings;

/// <summary>
/// The settings snapshot: the tunables a shipped offline game typically needs, with
/// sane defaults. Plain mutable fields on purpose — options screens bind straight to
/// them. Volumes are 0..1 (clamped on save/load; <see cref="AmoyFeels.Audio.AudioBusses"/>
/// clamps again at apply time, so a slider can never crash the game).
/// </summary>
public sealed class SettingsData
{
    /// <summary>Present frames with vsync. Apply with <c>renderer.SetVsync(Vsync)</c>. Default true.</summary>
    public bool Vsync = true;

    /// <summary>Master bus volume 0..1. Default 1.</summary>
    public float MasterVolume = 1f;

    /// <summary>Music bus volume 0..1. Default 0.8.</summary>
    public float MusicVolume = 0.8f;

    /// <summary>Sfx bus volume 0..1. Default 1.</summary>
    public float SfxVolume = 1f;

    /// <summary>Ui bus volume 0..1. Default 1.</summary>
    public float UiVolume = 1f;

    /// <summary>Window width in pixels, applied at window creation. Default 1280.</summary>
    public int WindowWidth = 1280;

    /// <summary>Window height in pixels, applied at window creation. Default 720.</summary>
    public int WindowHeight = 720;

    /// <summary>Language tag ("en", "id", ...). Game-side consumption. Default "en".</summary>
    public string Language = "en";

    /// <summary>Show subtitles. Game-side consumption. Default true.</summary>
    public bool Subtitles = true;

    /// <summary>Screen shake and similar motion effects. Games should gate their
    /// <c>ScreenShake</c> on this. Default true.</summary>
    public bool CameraShake = true;

    /// <summary>Typewriter reveal speed in characters per second — maps to
    /// <c>DialogueRunner.CharactersPerSecond</c> (AmoyFeels.Story). Default 40.</summary>
    public float TextSpeed = 40f;

    /// <summary>
    /// Game-specific values as raw strings (AOT-safe: no reflection, no dictionary
    /// serialisation tricks). Keys a settings file contains that the engine does not
    /// know land here, and <see cref="SettingsStore.Save"/> writes them back verbatim —
    /// so hand-edited or newer-version files survive a load/save round-trip. Keys must
    /// not collide with the built-in names above (built-ins win on load); values must
    /// be single-line.
    /// </summary>
    public List<(string Key, string Value)> Extra = [];

    /// <summary>True if <paramref name="key"/> is present in <see cref="Extra"/> (ordinal match).</summary>
    public bool TryGetExtra(string key, out string value)
    {
        foreach (var (k, v) in Extra)
        {
            if (string.Equals(k, key, StringComparison.Ordinal))
            {
                value = v;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    /// <summary>Adds or replaces an <see cref="Extra"/> entry (first existing key is updated).</summary>
    public void SetExtra(string key, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);

        for (var i = 0; i < Extra.Count; i++)
        {
            if (string.Equals(Extra[i].Key, key, StringComparison.Ordinal))
            {
                Extra[i] = (key, value);
                return;
            }
        }

        Extra.Add((key, value));
    }
}
