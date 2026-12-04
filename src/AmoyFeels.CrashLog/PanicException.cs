namespace AmoyFeels.CrashLog;

/// <summary>
/// Thrown by <see cref="CrashReporter.Panic"/>. Catch it in a main loop if the game
/// wants to recover; unhandled, it surfaces as a crash report when the process exits.
/// </summary>
public sealed class PanicException : Exception
{
    /// <summary>Creates a panic exception with the given message.</summary>
    public PanicException(string message)
        : base(message)
    {
    }
}
