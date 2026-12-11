// AssetWatcher — hot-reload detection for asset files. The dev-loop feel: edit a
// sprite/tilemap/font on disk and the running game picks it up without a restart.
//
// Mechanism (documented honestly): a STAT-POLL loop, NOT FileSystemWatcher.
// FSW is unreliable in write bursts on macOS (events lost or doubled) and
// delivers from OS threads, which would break the engine's single-threaded
// model. Instead this watcher keeps a cached file table and re-stats it from
// Update(): structure changes (create/delete/rename) bump DIRECTORY mtimes,
// which triggers a cheap re-enumeration; content edits are caught by per-file
// mtime reads over the cached paths — no re-enumeration, steady-state
// allocation-free (verified by AssetWatchSmoke).
//
// Threading contract: call Update() once per frame, at FRAME START. Changed
// events fire SYNCHRONOUSLY on the thread that called Update() — the game
// thread by construction — so handlers may touch rendering state (Renderer's
// CreateTexture2D requires being outside Begin/EndFrame; frame start satisfies
// it). No background threads, no locks; single-threaded like the engine itself.
//
// Deletions: a deleted file is silently dropped from the table (no event).
// A deleted-then-recreated file (editor atomic save) fires exactly once: the
// directory mtime bump triggers the re-enumeration and the new mtime is seen.

using System.Diagnostics;

namespace AmoyFeels;

/// <summary>Options for <see cref="AssetWatcher"/>. Defaults suit a game project:
/// 0.5 s poll, 0.2 s quiet period, common art/audio/font extensions.</summary>
public sealed class WatchOptions
{
    /// <summary>How often <c>Update()</c> re-stats the tree, in seconds.</summary>
    public double PollSeconds = 0.5;

    /// <summary>Quiet period before a change is reported, in seconds. Editors write
    /// files in several steps; a path only fires once its mtime has settled.</summary>
    public double DebounceSeconds = 0.2;

    /// <summary>Participating file extensions (lowercase, no dot).</summary>
    public HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "bmp", "tga", "ttf", "otf", "csv", "wav", "ogg", "mp3"
    };
}

/// <summary>
/// Watches one directory tree for asset changes. See the file header for the
/// polling mechanism, the threading contract and the deletion semantics.
/// </summary>
public sealed class AssetWatcher : IDisposable
{
    readonly string _root;
    readonly WatchOptions _options;
    readonly Stopwatch _clock = Stopwatch.StartNew();

    // Structure table: directories and their mtime signatures (re-enumeration trigger).
    readonly List<string> _dirs = [];
    readonly List<DirectoryInfo> _dirStats = [];
    readonly List<long> _dirSigs = [];

    // File table: parallel arrays, reused across polls (steady state: zero alloc).
    readonly List<string> _paths = [];
    readonly List<FileInfo> _stats = [];
    readonly List<long> _mtimes = [];
    readonly List<byte> _pending = [];        // 0 = stable, 1 = awaiting quiet period
    readonly List<double> _pendingSince = [];

    double _lastPoll = double.NegativeInfinity;
    bool _disposed;

    /// <summary>Raised synchronously on the <c>Update()</c> caller's thread with the
    /// full path of a changed asset, once its mtime has been quiet for
    /// <see cref="WatchOptions.DebounceSeconds"/>.</summary>
    public event Action<string>? Changed;

    /// <summary>Number of asset files currently tracked.</summary>
    public int FileCount => _paths.Count;

    public AssetWatcher(string root, WatchOptions? options = null)
    {
        _root = Path.GetFullPath(root);
        if (!Directory.Exists(_root))
            throw new DirectoryNotFoundException($"Asset root does not exist: {_root}");
        _options = options ?? new WatchOptions();
        if (_options.PollSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "PollSeconds must be >= 0.");
        Rescan(fireEvents: false);
    }

    /// <summary>Poll tick. Call once per frame at frame start; events fire here,
    /// on the caller's thread, for changes past their quiet period.</summary>
    public void Update()
    {
        if (_disposed) return;
        var now = _clock.Elapsed.TotalSeconds;
        if (now - _lastPoll < _options.PollSeconds) return;
        _lastPoll = now;

        if (StructureChanged())
            Rescan(fireEvents: true);

        for (var i = 0; i < _paths.Count; i++)
        {
            _stats[i].Refresh();
            var seen = _stats[i].Exists ? _stats[i].LastWriteTimeUtc.Ticks : _mtimes[i];
            if (seen != _mtimes[i])
            {
                _mtimes[i] = seen;
                _pending[i] = 1;
                _pendingSince[i] = now;
            }
            else if (_pending[i] == 1 && now - _pendingSince[i] >= _options.DebounceSeconds)
            {
                _pending[i] = 0;
                Changed?.Invoke(_paths[i]);
            }
        }
    }

    /// <summary>Stops the watcher. After disposal no further events fire.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _paths.Clear();
        _stats.Clear();
        _mtimes.Clear();
        _pending.Clear();
        _pendingSince.Clear();
        _dirs.Clear();
        _dirStats.Clear();
        _dirSigs.Clear();
    }

    // ------------------------------------------------------------------ internals

    /// <summary>True when any watched directory's mtime moved — i.e. entries were
    /// created, deleted or renamed. Content edits do NOT touch directory mtimes,
    /// so the common case stays a pure per-file stat pass.</summary>
    bool StructureChanged()
    {
        for (var i = 0; i < _dirs.Count; i++)
        {
            _dirStats[i].Refresh();
            if (!_dirStats[i].Exists || _dirStats[i].LastWriteTimeUtc.Ticks != _dirSigs[i])
                return true;
        }
        return false;
    }

    void Rescan(bool fireEvents)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var prev = new Dictionary<string, (long Mtime, byte Pending, double PendingSince)>(_paths.Count, StringComparer.Ordinal);
        for (var i = 0; i < _paths.Count; i++)
            prev[_paths[i]] = (_mtimes[i], _pending[i], _pendingSince[i]);

        _paths.Clear();
        _stats.Clear();
        _mtimes.Clear();
        _pending.Clear();
        _pendingSince.Clear();
        _dirs.Clear();
        _dirStats.Clear();
        _dirSigs.Clear();

        foreach (var dir in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories)
                     .Prepend(_root))
        {
            var d = new DirectoryInfo(dir);
            _dirs.Add(dir);
            _dirStats.Add(d);
            _dirSigs.Add(d.LastWriteTimeUtc.Ticks);
        }

        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            if (!_options.Extensions.Contains(Path.GetExtension(file).TrimStart('.')))
                continue;
            var info = new FileInfo(file);
            var mtime = info.LastWriteTimeUtc.Ticks;
            _paths.Add(file);
            _stats.Add(info);
            _mtimes.Add(mtime);
            // Preserve in-flight pending state and detect both new files and atomic
            // write-tmp+rename replacements (same path, bumped mtime).
            if (fireEvents && (!prev.TryGetValue(file, out var old) || old.Mtime != mtime))
            {
                _pending.Add(1);
                _pendingSince.Add(now);
            }
            else if (prev.TryGetValue(file, out var kept))
            {
                _pending.Add(kept.Pending);
                _pendingSince.Add(kept.PendingSince);
            }
            else
            {
                _pending.Add(0);
                _pendingSince.Add(0);
            }
        }
    }
}
