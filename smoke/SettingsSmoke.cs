/*
 * SettingsSmoke
 *
 * Tolerance test for AmoyFeels.Settings: (1) defaults on a missing file, (2) a
 * save/load round-trip incl. Extra keys, window size and invariant-culture floats on a
 * comma-decimal OS locale (the FILE must say "0.5", never "0,5"), (3) a corrupt file
 * that must load anyway — broken values fall back to defaults, garbage lines are
 * skipped AND counted, unknown keys are preserved, (4) unknown-key preservation across
 * Load->Save->Load, (5) platform config-dir resolution, (6) the version line. Plus the
 * OnLoaded event and the save/load stability invariant. Prints "SettingsSmoke OK".
 */
#:project ../src/AmoyFeels.Settings/AmoyFeels.Settings.csproj

using System.Globalization;
using AmoyFeels.Settings;

var checks = 0;

void Check(bool ok, string what)
{
    checks++;
    if (!ok)
        throw new Exception($"CHECK FAILED: {what}");
    Console.WriteLine($"  ok: {what}");
}

var dir = Path.Combine(Path.GetTempPath(), $"amoyfeels-settings-{Guid.NewGuid():N}");
try
{
    // (1) Defaults on a missing file — never an error.
    var store = new SettingsStore("SettingsSmoke", dir);
    var d = store.Load();
    Check(store.LastLoadSkippedLineCount == 0, "missing file: 0 skipped lines");
    Check(d.Vsync && d.MasterVolume == 1f && d.MusicVolume == 0.8f && d.SfxVolume == 1f && d.UiVolume == 1f,
        "missing file: volume defaults (1 / 0.8 / 1 / 1)");
    Check(d.WindowWidth == 1280 && d.WindowHeight == 720, "missing file: window defaults 1280x720");
    Check(d.Language == "en" && d.Subtitles && d.CameraShake && d.TextSpeed == 40f,
        "missing file: gameplay defaults (en / subs / shake / 40 cps)");
    Check(d.Extra.Count == 0, "missing file: no extras");
    Console.WriteLine("defaults on missing file OK");

    // (2) Round-trip: mutate everything, save, reload. Invariant culture is asserted on
    // the FILE TEXT — this machine's locale is comma-decimal (en-ID).
    d.Vsync = false;
    d.MusicVolume = 0.5f;
    d.TextSpeed = 12.25f;
    d.WindowWidth = 1920;
    d.WindowHeight = 1080;
    d.Language = "id";
    d.Subtitles = false;
    d.CameraShake = false;
    d.SetExtra("difficulty", "hard");
    d.SetExtra("player_name", "Restu");
    store.Save(d);

    var text = File.ReadAllText(store.FilePath);
    Check(text.Contains("music_volume=0.5", StringComparison.Ordinal),
        "save writes invariant floats ('0.5', not '0,5')");
    Check(text.Contains("text_speed=12.25", StringComparison.Ordinal), "save writes '12.25' invariant");
    Check(text.Contains("vsync=false", StringComparison.Ordinal) && text.Contains("language=id", StringComparison.Ordinal),
        "save writes bools and strings");
    Check(text.Contains("difficulty=hard", StringComparison.Ordinal) && text.Contains("player_name=Restu", StringComparison.Ordinal),
        "save writes Extra verbatim");

    var loaded = store.Load();
    Check(store.LastLoadSkippedLineCount == 0, "round-trip: nothing skipped");
    Check(!loaded.Vsync && !loaded.Subtitles && !loaded.CameraShake, "round-trip: bools");
    Check(loaded.MasterVolume == 1f && loaded.MusicVolume == 0.5f && loaded.SfxVolume == 1f && loaded.UiVolume == 1f,
        "round-trip: volumes byte-exact");
    Check(loaded.WindowWidth == 1920 && loaded.WindowHeight == 1080, "round-trip: window size");
    Check(loaded.Language == "id" && loaded.TextSpeed == 12.25f, "round-trip: language + text speed");
    Check(loaded.TryGetExtra("difficulty", out var diff) && diff == "hard", "round-trip: extra 'difficulty'");
    Check(loaded.TryGetExtra("player_name", out var pname) && pname == "Restu", "round-trip: extra 'player_name'");
    Console.WriteLine("save/load round-trip OK");

    // (3) Corrupt file tolerated: broken values -> defaults, garbage -> skipped + counted,
    // unknown keys -> Extra (preserved, NOT counted).
    File.WriteAllText(store.FilePath, string.Join('\n',
        "# comment is ignored",
        "version=1",
        "vsync=banana",           // broken bool      -> default true, skipped
        "master_volume=0.25",     // good
        "music_volume=notafloat", // broken float     -> default 0.8, skipped
        "window_width=-5",        // invalid int      -> default 1280, skipped
        "garbage line no equals", // malformed        -> skipped
        "future_feature=on",      // unknown key      -> Extra, NOT skipped
        "=orphanvalue"));         // empty key        -> skipped
    var c = store.Load();
    Check(store.LastLoadSkippedLineCount == 5, "corrupt file: exactly 5 skipped lines counted");
    Check(c.Vsync, "corrupt file: broken bool falls back to default");
    Check(c.MasterVolume == 0.25f && c.MusicVolume == 0.8f, "corrupt file: good value kept, broken one defaulted");
    Check(c.WindowWidth == 1280, "corrupt file: invalid int falls back to default");
    Check(c.TryGetExtra("future_feature", out var ff) && ff == "on", "corrupt file: unknown key preserved in Extra");
    Console.WriteLine("corrupt file tolerated OK");

    // (4) Unknown-key preservation across Load -> Save -> Load.
    c.SetExtra("custom_key", "custom value");
    store.Save(c);
    var c2 = store.Load();
    Check(store.LastLoadSkippedLineCount == 0, "preservation: clean re-save loads with 0 skipped");
    Check(c2.TryGetExtra("future_feature", out var f2) && f2 == "on", "preservation: unknown key survives Save");
    Check(c2.TryGetExtra("custom_key", out var ck) && ck == "custom value", "preservation: SetExtra survives Save");
    Check(c2.MasterVolume == 0.25f, "preservation: parsed value survives too");
    Console.WriteLine("unknown-key round-trip OK");

    // (5) Platform config-dir resolution (printed; lightly asserted).
    var platformDir = SettingsStore.DefaultConfigDirectory("SomeGame");
    Console.WriteLine($"platform config dir: {platformDir}");
    Check(Path.IsPathRooted(platformDir) && platformDir.EndsWith("SomeGame", StringComparison.Ordinal),
        "platform dir is absolute and ends with the app name");

    // (6) Version line: written first among data lines, FormatVersion == "1".
    var firstData = text.Split('\n').Select(l => l.Trim())
        .First(l => l.Length > 0 && l[0] != '#');
    Check(firstData == "version=1", "version is the file's first data line");
    Check(SettingsStore.FormatVersion == "1", "FormatVersion is 1");

    // OnLoaded fires exactly once per Load.
    var events = 0;
    var store2 = new SettingsStore("SettingsSmoke", dir);
    store2.OnLoaded += _ => events++;
    store2.Load();
    Check(events == 1, "OnLoaded fired exactly once per Load");

    // Stability invariant: Save never writes values Load would reject.
    var bad = store.Load();
    bad.TextSpeed = 0f;
    bad.WindowWidth = -3;
    bad.Language = "";
    bad.MasterVolume = 7f; // clamped, not rejected
    store.Save(bad);
    var fixedUp = store.Load();
    Check(fixedUp.TextSpeed == 40f && fixedUp.WindowWidth == 1280 && fixedUp.Language == "en" && fixedUp.MasterVolume == 1f,
        "stability: invalid values saved as defaults, volume clamped");

    // ---- cross-platform config-dir contract (ship: paths must be OS-agnostic) ----
    // Locks that SettingsStore picks the OS-appropriate config root via SpecialFolder, not a
    // hardcoded path, so Windows/Linux ship builds write settings where the platform expects.
    var cfg = SettingsStore.DefaultConfigDirectory("SmokeApp");
    var expectedRoot = (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
    Check(cfg == Path.Combine(expectedRoot, "SmokeApp"),
        $"config dir is the OS-appropriate root (got {cfg})");

    Console.WriteLine($"SettingsSmoke OK ({checks} checks)");
}
finally
{
    if (Directory.Exists(dir))
        Directory.Delete(dir, recursive: true);
}
