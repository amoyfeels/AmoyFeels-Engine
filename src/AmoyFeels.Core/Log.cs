using Brutal.Logging;
using Microsoft.Extensions.Logging;

namespace AmoyFeels;

/// <summary>
/// Minimal logging facade over Brutal.Logging's default category. Initializes a
/// console logger on first use, so callers do not need any setup.
/// </summary>
public static class Log
{
    private static bool s_initialized;

    public static void Info(string message)
    {
        EnsureInitialized();
        DefaultCategory.Log.Info(message);
    }

    /// <summary>Warnings map to Brutal.Logging's "Warning" level.</summary>
    public static void Warn(string message)
    {
        EnsureInitialized();
        DefaultCategory.Log.Warning(message);
    }

    public static void Error(string message)
    {
        EnsureInitialized();
        DefaultCategory.Log.Error(message);
    }

    private static void EnsureInitialized()
    {
        if (s_initialized)
            return;

        s_initialized = true;
        LogSystem.Initialize(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            // Third-party TRACE/DEBUG spam (GLFW window events, SDL/SDL_mixer ticks) floods logs —
            // ~140k lines per run drown the engine's own messages. Raise just those noisy upstream
            // categories to Warning; engine categories keep full Trace visibility. Engine-side
            // filter (no upstream patch). The console prints them as "Glfw"/"SdlMixer" but the
            // underlying categories are the Brutal.* namespaces, so match on the fragment to be
            // robust to the exact bridge name. Tune here if a quieted category needs traces back.
            builder.AddFilter((category, level) =>
                level >= LogLevel.Warning || !IsNoisyThirdParty(category));
            builder.AddConsole();
        });
    }

    /// <summary>True for the chatty third-party categories we quiet to Warning.</summary>
    private static bool IsNoisyThirdParty(string? category) =>
        category is not null &&
        (category.Contains("Glfw", StringComparison.OrdinalIgnoreCase) ||
         category.Contains("Sdl", StringComparison.OrdinalIgnoreCase));
}
