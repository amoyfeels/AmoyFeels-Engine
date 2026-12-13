using System.IO;

namespace AmoyFeels;

/// <summary>
/// Locates a usable system font so samples and tools can run without shipping font files.
/// Returns the first existing candidate path for the current OS, or null when none is
/// found (callers should skip text work gracefully). The list is a best-effort set of
/// standard install locations — users with unusual setups can pass explicit paths.
/// </summary>
public static class SystemFont
{
    private static readonly string[] Candidates =
    [
        // macOS
        "/System/Library/Fonts/Helvetica.ttc",
        "/System/Library/Fonts/Supplemental/Arial.ttf",
        "/System/Library/Fonts/Supplemental/Arial Unicode.ttf",
        "/Library/Fonts/Arial.ttf",
        // Linux
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/TTF/DejaVuSans.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
        // Windows
        @"C:\Windows\Fonts\arial.ttf",
        @"C:\Windows\Fonts\segoeui.ttf",
    ];

    /// <summary>Returns the first standard font path that exists on this machine, or null.</summary>
    public static string? FindSystemFont()
    {
        foreach (var path in Candidates)
        {
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    /// <summary>Finds a system color-emoji font (sbix/CBDT) for the SDF fallback chain,
    /// or null when the platform has none at a known path.</summary>
    public static string? FindEmojiFont()
    {
        string[] candidates = OperatingSystem.IsMacOS()
            ? ["/System/Library/Fonts/Apple Color Emoji.ttc"]
            : OperatingSystem.IsWindows()
                ? [@"C:\Windows\Fonts\seguiemj.ttf"]
                : [
                    "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf",
                    "/usr/share/fonts/noto-color-emoji/NotoColorEmoji.ttf",
                    "/usr/share/fonts/truetype/noto/NotoColorEmoji-Regular.ttf",
                  ];

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return path;
        }

        return null;
    }
}
