// AmoyFeels.Settings — the tolerant settings store.
//
// FILE FORMAT ("settings.ini", plain text, invariant culture):
//
//   # AmoyFeels settings — key=value, one per line. '#' starts a comment.
//   version=1
//   vsync=true
//   master_volume=1
//   music_volume=0.8
//   sfx_volume=1
//   ui_volume=1
//   window_width=1280
//   window_height=720
//   language=en
//   subtitles=true
//   camera_shake=true
//   text_speed=40
//   difficulty=hard          <- keys the engine does not know round-trip via Extra
//
// RULES: '#' starts a full-line comment (inline comments NOT supported — a value may
// contain '#'); blank lines ignored; one key=value per line, split on the FIRST '=';
// keys are case-sensitive snake_case; floats always use '.' as the decimal separator
// (invariant culture — a comma-decimal OS locale never corrupts the file); booleans
// are "true"/"false" (case-insensitive); duplicate keys: LAST occurrence wins. Values
// are single-line.
//
// TOLERANCE (a broken settings file must never brick a game): a missing file yields
// defaults; malformed lines and unparseable/invalid built-in values are SKIPPED and
// counted in LastLoadSkippedLineCount; unknown keys are NOT errors — they are kept in
// SettingsData.Extra and written back verbatim by Save (round-trip). Built-in keys win
// over Extra duplicates.
//
// STABILITY INVARIANT: Save never writes values Load would reject (invalid window
// sizes / text speed / language are replaced by the defaults on save; volumes clamp to
// 0..1), so a load->save->load cycle always yields the same effective settings.
//
// AOT-safe: zero reflection. See engine/ARCHITECTURE.md.

using System.Globalization;

namespace AmoyFeels.Settings;

/// <summary>
/// Reads and writes a game's settings file. Tolerant by design: defaults on a missing
/// file, skipped-and-counted corrupt lines, unknown keys preserved. Atomic writes
/// (temp file + move) so a crash mid-save never corrupts the previous settings.
/// </summary>
/// <param name="appName">
/// Application name, used for the platform config directory
/// (see <see cref="DefaultConfigDirectory"/>).
/// </param>
/// <param name="directory">
/// Explicit directory override (portable installs). Null = the platform config
/// directory for <paramref name="appName"/>.
/// </param>
public sealed class SettingsStore(string appName, string? directory = null)
{
    /// <summary>
    /// Version stamp written as the file's first data line (<c>version=1</c>).
    /// MIGRATION HOOK: when this grows, <see cref="Load"/> is where older files are
    /// upgraded (a <c>version=</c> line is recognised and otherwise ignored today;
    /// unknown/future versions load best-effort — known keys parse, the rest is
    /// skipped or kept in <see cref="SettingsData.Extra"/>).
    /// </summary>
    public const string FormatVersion = "1";

    /// <summary>Directory holding <see cref="FilePath"/> (created on <see cref="Save"/>). Named
    /// DirectoryPath (not Directory) to never shadow <c>System.IO.Directory</c>.</summary>
    public string DirectoryPath { get; } = directory ?? DefaultConfigDirectory(appName);

    /// <summary>Path of the settings file (<c>settings.ini</c> inside <see cref="DirectoryPath"/>).</summary>
    public string FilePath { get; } = Path.Combine(directory ?? DefaultConfigDirectory(appName), "settings.ini");

    /// <summary>
    /// Number of lines the last <see cref="Load"/> skipped as corrupt (malformed,
    /// unparseable or invalid built-in values). Unknown keys are preserved in
    /// <see cref="SettingsData.Extra"/> instead and do NOT count as skipped.
    /// </summary>
    public int LastLoadSkippedLineCount { get; private set; }

    /// <summary>Raised after every successful <see cref="Load"/> with the resulting snapshot.</summary>
    public event Action<SettingsData>? OnLoaded;

    /// <summary>
    /// The platform config directory for <paramref name="appName"/>:
    /// macOS <c>~/Library/Application Support/&lt;app&gt;</c>, Windows
    /// <c>%APPDATA%\&lt;app&gt;</c>, Linux/other Unix <c>$XDG_CONFIG_HOME/&lt;app&gt;</c>
    /// or <c>~/.config/&lt;app&gt;</c>.
    /// </summary>
    public static string DefaultConfigDirectory(string appName)
    {
        ArgumentException.ThrowIfNullOrEmpty(appName);

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        {
            // macOS: SpecialFolder.ApplicationSupport = ~/Library/Application Support.
            // Windows: SpecialFolder.ApplicationData = %APPDATA% (roaming).
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), appName);
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var root = string.IsNullOrEmpty(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : xdg;
        return Path.Combine(root, appName);
    }

    /// <summary>
    /// Loads the settings file. A missing file returns defaults (not an error).
    /// Corrupt lines are skipped and counted in <see cref="LastLoadSkippedLineCount"/>;
    /// unknown keys are preserved in <see cref="SettingsData.Extra"/>.
    /// </summary>
    public SettingsData Load()
    {
        var data = new SettingsData();
        var skipped = 0;

        if (File.Exists(FilePath))
        {
            foreach (var raw in File.ReadLines(FilePath))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                var eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    skipped++; // malformed: no key, or no '=' at all
                    continue;
                }

                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim();

                switch (key)
                {
                    case "version":
                        // Recognised; migration hook documented on FormatVersion.
                        break;

                    case "vsync":
                        if (bool.TryParse(value, out var vsync))
                            data.Vsync = vsync;
                        else
                            skipped++;
                        break;

                    case "master_volume":
                        if (TryParseVolume(value, out var master))
                            data.MasterVolume = master;
                        else
                            skipped++;
                        break;

                    case "music_volume":
                        if (TryParseVolume(value, out var music))
                            data.MusicVolume = music;
                        else
                            skipped++;
                        break;

                    case "sfx_volume":
                        if (TryParseVolume(value, out var sfx))
                            data.SfxVolume = sfx;
                        else
                            skipped++;
                        break;

                    case "ui_volume":
                        if (TryParseVolume(value, out var ui))
                            data.UiVolume = ui;
                        else
                            skipped++;
                        break;

                    case "window_width":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) && w > 0)
                            data.WindowWidth = w;
                        else
                            skipped++;
                        break;

                    case "window_height":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && h > 0)
                            data.WindowHeight = h;
                        else
                            skipped++;
                        break;

                    case "language":
                        if (value.Length > 0)
                            data.Language = value;
                        else
                            skipped++;
                        break;

                    case "subtitles":
                        if (bool.TryParse(value, out var subs))
                            data.Subtitles = subs;
                        else
                            skipped++;
                        break;

                    case "camera_shake":
                        if (bool.TryParse(value, out var shake))
                            data.CameraShake = shake;
                        else
                            skipped++;
                        break;

                    case "text_speed":
                        if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) && speed > 0)
                            data.TextSpeed = speed;
                        else
                            skipped++;
                        break;

                    default:
                        // Unknown key (game-specific, or a newer engine version): keep
                        // it — Save writes it back verbatim. Not an error.
                        data.SetExtra(key, value);
                        break;
                }
            }
        }

        LastLoadSkippedLineCount = skipped;
        OnLoaded?.Invoke(data);
        return data;
    }

    /// <summary>
    /// Saves <paramref name="data"/> atomically (temp file + move). Never writes values
    /// <see cref="Load"/> would reject — invalid window sizes, text speed and language
    /// are written as the defaults; volumes are clamped to 0..1 (documented on
    /// <see cref="SettingsData"/>). <see cref="SettingsData.Extra"/> entries are written
    /// verbatim (built-in keys win and are skipped from Extra).
    /// </summary>
    public void Save(SettingsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Directory.CreateDirectory(DirectoryPath);

        var tmp = FilePath + ".tmp";
        using (var writer = new StreamWriter(tmp))
        {
            writer.WriteLine("# AmoyFeels settings — key=value, one per line. '#' starts a comment.");
            writer.Write("version=");
            writer.WriteLine(FormatVersion);

            writer.Write("vsync=");
            writer.WriteLine(data.Vsync ? "true" : "false");

            WriteFloat(writer, "master_volume", Math.Clamp(data.MasterVolume, 0f, 1f));
            WriteFloat(writer, "music_volume", Math.Clamp(data.MusicVolume, 0f, 1f));
            WriteFloat(writer, "sfx_volume", Math.Clamp(data.SfxVolume, 0f, 1f));
            WriteFloat(writer, "ui_volume", Math.Clamp(data.UiVolume, 0f, 1f));

            writer.Write("window_width=");
            writer.WriteLine(data.WindowWidth > 0 ? data.WindowWidth : 1280);
            writer.Write("window_height=");
            writer.WriteLine(data.WindowHeight > 0 ? data.WindowHeight : 720);

            writer.Write("language=");
            writer.WriteLine(data.Language.Length > 0 ? data.Language : "en");

            writer.Write("subtitles=");
            writer.WriteLine(data.Subtitles ? "true" : "false");
            writer.Write("camera_shake=");
            writer.WriteLine(data.CameraShake ? "true" : "false");

            WriteFloat(writer, "text_speed", data.TextSpeed > 0 ? data.TextSpeed : 40f);

            foreach (var (key, value) in data.Extra)
            {
                if (IsBuiltInKey(key))
                    continue; // built-ins win; their canonical form is written above

                writer.Write(key);
                writer.Write('=');
                writer.WriteLine(value);
            }
        }

        // Atomic-ish: the previous file survives a crash during the write above.
        File.Move(tmp, FilePath, overwrite: true);
    }

    static void WriteFloat(StreamWriter writer, string key, float value)
    {
        writer.Write(key);
        writer.Write('=');
        writer.WriteLine(value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Volume parse: invariant float, clamped to 0..1. Unparseable = corrupt.</summary>
    static bool TryParseVolume(string value, out float volume)
    {
        if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            volume = Math.Clamp(parsed, 0f, 1f);
            return true;
        }

        volume = 0f;
        return false;
    }

    static bool IsBuiltInKey(string key) => key is "version" or "vsync" or "master_volume" or "music_volume"
        or "sfx_volume" or "ui_volume" or "window_width" or "window_height" or "language"
        or "subtitles" or "camera_shake" or "text_speed";
}
