// ReloadRegistry — maps asset paths to reload actions via explicit delegate
// registration (AOT-safe, zero reflection: no type scanning, no string dispatch).
// The game wires AssetWatcher.Changed to Reload(); handlers then run on the
// watcher's Update() thread — the game thread (see AssetWatcher's contract).

namespace AmoyFeels.Assets;

/// <summary>
/// Per-path reload handlers. A handler that throws is reported through
/// <see cref="ReloadFailed"/> and never propagates into the game loop: one bad
/// asset must not take the session down.
/// </summary>
public sealed class ReloadRegistry
{
    readonly Dictionary<string, Action> _handlers = new(StringComparer.Ordinal);

    /// <summary>Raised when a handler throws: (path, exception).</summary>
    public event Action<string, Exception>? ReloadFailed;

    /// <summary>How many reload handlers are registered.</summary>
    public int Count => _handlers.Count;

    /// <summary>Registers (or replaces) the reload action for an asset path.
    /// Paths are compared as full paths (ordinal).</summary>
    public void Register(string path, Action reload)
    {
        ArgumentNullException.ThrowIfNull(reload);
        _handlers[Path.GetFullPath(path)] = reload;
    }

    /// <summary>Removes the handler for a path. True when one was present.</summary>
    public bool Unregister(string path) => _handlers.Remove(Path.GetFullPath(path));

    /// <summary>Runs the handler for a changed path. True when a handler ran
    /// without throwing; false for unknown paths (not an error) or failures.</summary>
    public bool Reload(string path)
    {
        if (!_handlers.TryGetValue(Path.GetFullPath(path), out var action))
            return false;
        try
        {
            action();
            return true;
        }
        catch (Exception e)
        {
            ReloadFailed?.Invoke(path, e);
            return false;
        }
    }
}
