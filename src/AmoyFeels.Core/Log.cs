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
            builder.AddConsole();
        });
    }
}
