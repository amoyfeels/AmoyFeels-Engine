using System.Globalization;
using AmoyFeels.Settings;

namespace AmoyFeels;

/// <summary>How the window is shown. The only display choice the config carries —
/// everything finer-grained is a feature's own setting, added when the feature
/// ships (the settings law: basic platform config lives here, feature settings
/// are feature-owned).</summary>
public enum WindowMode
{
    /// <summary>A normal resizable desktop window.</summary>
    Windowed,

    /// <summary>Borderless fullscreen on the current monitor.</summary>
    BorderlessFullscreen,
}

/// <summary>
/// Basic platform configuration for a game: window mode, window size and vsync.
/// These are the ship defaults written on first run and editable afterwards —
/// the file is the customer's settings surface, not the C# source.
/// </summary>
public sealed class GameConfig
{
    /// <summary>Windowed or borderless-fullscreen.</summary>
    public WindowMode WindowMode = WindowMode.Windowed;

    /// <summary>Window content width in pixels (windowed mode).</summary>
    public int Width = 1280;

    /// <summary>Window content height in pixels (windowed mode).</summary>
    public int Height = 720;

    /// <summary>Present with vsync when the surface supports it.</summary>
    public bool Vsync = true;
}

/// <summary>
/// Reads and writes <see cref="GameConfig"/> as a tiny INI file
/// (<c>game_config.ini</c>) in the platform config directory AmoyFeels.Settings
/// already uses. Parsing is tolerant, exactly like SettingsStore: a corrupt or
/// partial file keeps the defaults for the broken lines and never fails a boot.
/// </summary>
public static class GameConfigStore
{
    /// <summary>The config file path for a game (by its title).</summary>
    public static string FilePath(string appName, string? directory = null) =>
        Path.Combine(directory ?? SettingsStore.DefaultConfigDirectory(appName), "game_config.ini");

    /// <summary>
    /// Loads the config, layering the file over <paramref name="defaults"/>. A
    /// missing file is written once (the defaults become the customer's file).
    /// </summary>
    public static GameConfig Load(string appName, GameConfig defaults, string? directory = null)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        var config = new GameConfig
        {
            WindowMode = defaults.WindowMode,
            Width = defaults.Width,
            Height = defaults.Height,
            Vsync = defaults.Vsync,
        };

        var path = FilePath(appName, directory);
        if (!File.Exists(path))
        {
            Save(appName, config, directory);
            return config;
        }

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
                continue;
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            switch (key)
            {
                case "window_mode":
                    config.WindowMode = value.ToLowerInvariant() switch
                    {
                        "borderless_fullscreen" or "fullscreen" => WindowMode.BorderlessFullscreen,
                        "windowed" => WindowMode.Windowed,
                        _ => config.WindowMode,
                    };
                    break;
                case "width":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) && w > 0)
                        config.Width = w;
                    break;
                case "height":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && h > 0)
                        config.Height = h;
                    break;
                case "vsync":
                    config.Vsync = value.ToLowerInvariant() switch
                    {
                        "true" or "1" or "on" => true,
                        "false" or "0" or "off" => false,
                        _ => config.Vsync,
                    };
                    break;
            }
        }

        return config;
    }

    /// <summary>Writes the config atomically-enough for a settings file (create/truncate).</summary>
    public static void Save(string appName, GameConfig config, string? directory = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var path = FilePath(appName, directory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writer = new StreamWriter(path);
        writer.WriteLine("# AmoyFeels game settings — basic platform config.");
        writer.WriteLine("window_mode=" + (config.WindowMode == WindowMode.BorderlessFullscreen
            ? "borderless_fullscreen" : "windowed"));
        writer.WriteLine("width=" + config.Width.ToString(CultureInfo.InvariantCulture));
        writer.WriteLine("height=" + config.Height.ToString(CultureInfo.InvariantCulture));
        writer.WriteLine("vsync=" + (config.Vsync ? "true" : "false"));
    }
}
