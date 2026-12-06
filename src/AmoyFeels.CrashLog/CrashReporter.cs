using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AmoyFeels.CrashLog;

/// <summary>
/// Panic and crash logging for AmoyFeels Engine games. Writes greppable plain-text
/// reports (header, breadcrumbs, log tail, exception) and detects unclean shutdowns
/// via a heartbeat marker file.
/// <para>
/// Honest limit: managed hooks cannot catch NATIVE faults (SIGSEGV inside a GPU driver,
/// for example). Every report therefore points at the OS-level crash locations — on
/// macOS we have debugged a real MoltenVK SIGSEGV via ~/Library/Logs/DiagnosticReports.
/// </para>
/// </summary>
public sealed class CrashReporter : IDisposable
{
    private const string EngineName = "AmoyFeels Engine";

    private readonly string _appName;
    private readonly string _directory;
    private readonly int _breadcrumbCapacity;
    private readonly Queue<string> _breadcrumbs = new();
    private Func<string?>? _logTail;
    private bool _installed;
    private bool _disposed;

    private static readonly object s_autoLock = new();

    /// <summary>The process-wide installed reporter, set by <see cref="Install"/>.</summary>
    public static CrashReporter? Current { get; private set; }

    /// <summary>True once an unhandled exception was reported by this reporter: the run
    /// crashed, so the heartbeat marker survives process exit.</summary>
    public bool HasCrashed { get; private set; }

    /// <summary>Application/game version string written into reports and the marker. Default "0.0.0".</summary>
    public string Version { get; set; } = "0.0.0";

    /// <summary>
    /// Creates a reporter writing to <paramref name="directory"/> (auto-created).
    /// <paramref name="breadcrumbCapacity"/> is the ring-buffer size kept for reports.
    /// </summary>
    public CrashReporter(string appName, string directory, int breadcrumbCapacity = 64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        if (breadcrumbCapacity < 1)
            throw new ArgumentOutOfRangeException(nameof(breadcrumbCapacity), breadcrumbCapacity, "Capacity must be at least 1.");

        _appName = appName;
        _directory = directory;
        _breadcrumbCapacity = breadcrumbCapacity;
        Directory.CreateDirectory(directory);
    }

    /// <summary>
    /// Hooks AppDomain.UnhandledException and TaskScheduler.UnobservedTaskException:
    /// each writes a crash report, then the process behaves as it normally would.
    /// Unhandled exceptions still terminate the process (after the report is written);
    /// unobserved task exceptions do not terminate it (modern .NET policy).
    /// Sets <see cref="Current"/> for <see cref="Panic"/>.
    /// </summary>
    public void Install()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_installed)
            return;

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        Current = this;
        _installed = true;
    }

    /// <summary>
    /// Installs process-wide crash diagnostics automatically — the engine's window
    /// bootstrap calls this so every game gets crash reports, breadcrumbs and
    /// unclean-shutdown detection without wiring anything. Idempotent and thread-safe:
    /// the first call creates the default reporter (reports in <c>./crash-reports</c>,
    /// app name = process name unless <paramref name="appName"/> is given); a manually
    /// installed reporter (created and installed before this call) always wins; later
    /// calls return whatever is active. Opt out with the environment variable
    /// <c>AMOYFEELS_CRASHLOG=0</c> (also accepts <c>false</c>/<c>off</c>/<c>no</c>) —
    /// for shipping builds that install their own handlers. Returns null when opted out.
    /// The active reporter is also available as <see cref="Current"/>.
    /// </summary>
    public static CrashReporter? AutoAttach(string? appName = null, string? directory = null, string? version = null)
    {
        lock (s_autoLock)
        {
            if (Current is { } existing)
                return existing;

            // Opt-out is re-read on every call — the environment variable is the game's
            // launch-time choice, no sticky state (so a host can flip it before boot).
            if (IsOptOutSet())
                return null;

            appName ??= Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "amoyfeels-game";
            // Diagnostics must NEVER take the host down: the report directory can be
            // unwritable (an .app launched by launchd runs with cwd = /), so fall back to
            // a temp directory and, failing that, simply run without crash logging.
            directory ??= Path.Combine(Environment.CurrentDirectory, "crash-reports");
            foreach (var dir in new[] { directory, Path.Combine(Path.GetTempPath(), "amoyfeels-crash", appName) })
            {
                try
                {
                    var reporter = new CrashReporter(appName, dir) { Version = version ?? "0.0.0" };
                    reporter.Startup();
                    reporter.Install();

                    // Clean process exits remove the heartbeat marker (Shutdown); a crashed run
                    // keeps it — that leftover IS the unclean-shutdown evidence for the next run.
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => reporter.NotifyCleanExit();
                    return reporter;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Unwritable candidate — try the next one.
                }
            }

            return null;
        }
    }

    private static bool IsOptOutSet()
    {
        var value = Environment.GetEnvironmentVariable("AMOYFEELS_CRASHLOG");
        return value is not null
            && (value.Equals("0", StringComparison.OrdinalIgnoreCase)
                || value.Equals("false", StringComparison.OrdinalIgnoreCase)
                || value.Equals("off", StringComparison.OrdinalIgnoreCase)
                || value.Equals("no", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Writes the heartbeat marker <c>&lt;directory&gt;/&lt;appName&gt;.running</c> (pid, UTC
    /// timestamp, versions). If a marker from a previous run is still present, that run
    /// never shut down cleanly: an <c>-unclean-shutdown</c> report is written first,
    /// including the stale marker's contents.
    /// </summary>
    public void Startup()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var marker = MarkerPath;
        if (File.Exists(marker))
        {
            string stale;
            try
            {
                stale = File.ReadAllText(marker);
            }
            catch (Exception e)
            {
                stale = $"(marker unreadable: {e.Message})";
            }

            WriteReportCore("previous run did not exit cleanly", null, "-unclean-shutdown",
                extra: $"-- previous run marker --\n{stale}");
        }

        File.WriteAllText(marker,
            $"app={_appName}\n" +
            $"pid={Environment.ProcessId}\n" +
            $"started-utc={DateTime.UtcNow:O}\n" +
            $"version={Version}\n" +
            $"engine={EngineName}\n" +
            $"runtime={RuntimeInformation.FrameworkDescription}\n");
    }

    /// <summary>Clean exit: removes the heartbeat marker. Called by <see cref="Dispose"/>.</summary>
    public void Shutdown()
    {
        try
        {
            File.Delete(MarkerPath);
        }
        catch (IOException)
        {
            // Best effort: a leftover marker is detected as an unclean shutdown next run.
        }
    }

    /// <summary>Records an event in the breadcrumb ring buffer (timestamped, most recent kept).</summary>
    public void Breadcrumb(string evt)
    {
        lock (_breadcrumbs)
        {
            _breadcrumbs.Enqueue($"{DateTime.UtcNow:HH:mm:ss.fff}Z {evt}");
            while (_breadcrumbs.Count > _breadcrumbCapacity)
                _breadcrumbs.Dequeue();
        }
    }

    /// <summary>Registers a provider returning recent log lines to include in reports.</summary>
    public void SetLogTail(Func<string?> provider) => _logTail = provider ?? throw new ArgumentNullException(nameof(provider));

    /// <summary>
    /// Writes a plain-text crash report (<c>crash-&lt;yyyyMMdd-HHmmss&gt;-&lt;pid&gt;.txt</c>).
    /// Never throws: a crash reporter must not turn a crash into a different crash.
    /// </summary>
    public void WriteReport(string reason, Exception? ex = null) =>
        WriteReportCore(reason, ex, suffix: null, extra: null);

    /// <summary>
    /// Fatal programmer call: writes a report (via <see cref="Current"/>, or best-effort
    /// to <c>./crash-reports</c> when not installed) and throws <see cref="PanicException"/>.
    /// Unhandled, it surfaces as a crash report on exit; engines may catch
    /// <see cref="PanicException"/> in the main loop.
    /// </summary>
    public static void Panic(string message)
    {
        try
        {
            if (Current is { } reporter)
                reporter.WriteReport("panic: " + message);
            else
                using (var fallback = new CrashReporter("panic", Path.Combine(Environment.CurrentDirectory, "crash-reports")))
                    fallback.WriteReport("panic: " + message);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"CrashReporter: panic report failed to write: {e.Message}");
        }

        throw new PanicException(message);
    }

    /// <summary>
    /// The clean-exit half of the heartbeat-marker lifecycle: removes the marker unless
    /// this run crashed (<see cref="HasCrashed"/>) — then the leftover marker is exactly
    /// the unclean-shutdown evidence <see cref="Startup"/> reports next run.
    /// <see cref="AutoAttach"/> wires this as the process-exit hook; hosts with custom
    /// exit paths and tests can call it deterministically.
    /// </summary>
    public void NotifyCleanExit()
    {
        if (!HasCrashed && !_disposed)
            Shutdown();
    }

    /// <summary>
    /// Documented TEST SEAM (CrashLogSmoke): runs the unhandled-exception hook's exact
    /// code path — marks the run crashed and writes the report — without terminating the
    /// process. Pair with <see cref="NotifyCleanExit"/> to assert the marker lifecycle.
    /// </summary>
    public void SimulateCrashForTests(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        OnUnhandledException(this, new UnhandledExceptionEventArgs(ex, isTerminating: true));
    }

    /// <summary>Unhooks the handlers and removes the marker.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        Shutdown();
        if (_installed)
        {
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            _installed = false;
        }

        if (ReferenceEquals(Current, this))
            Current = null;
    }

    private string MarkerPath => Path.Combine(_directory, _appName + ".running");

    private void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        // A crash exit must leave the heartbeat marker behind (the next Startup() then
        // reports the unclean shutdown) — AutoAttach's ProcessExit net consults this.
        HasCrashed = true;
        TryWrite("unhandled exception", e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e) =>
        TryWrite("unobserved task exception", e.Exception);

    private void TryWrite(string reason, Exception? ex)
    {
        try
        {
            WriteReportCore(reason, ex, suffix: null, extra: null);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"CrashReporter: report write failed: {e.Message}");
        }
    }

    [SuppressMessage("Design", "CA1031", Justification = "A crash reporter must never throw.")]
    private void WriteReportCore(string reason, Exception? ex, string? suffix, string? extra)
    {
        try
        {
            var text = BuildReport(reason, ex, extra);
            var name = $"crash-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}{suffix}.txt";
            var path = Path.Combine(_directory, name);
            for (var n = 2; File.Exists(path); n++)
                path = Path.Combine(_directory, $"crash-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}{suffix}-{n}.txt");
            File.WriteAllText(path, text);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"CrashReporter: report write failed: {e.Message}");
        }
    }

    private string BuildReport(string reason, Exception? ex, string? extra)
    {
        var sb = new System.Text.StringBuilder(2048);
        sb.AppendLine($"=== {EngineName} crash report ===");
        sb.AppendLine($"reason: {reason}");
        sb.AppendLine($"time (utc): {DateTime.UtcNow:O}");
        sb.AppendLine($"app: {_appName}");
        sb.AppendLine($"version: {Version}");
        sb.AppendLine($"pid: {Environment.ProcessId}");
        sb.AppendLine($"process: {Environment.ProcessPath ?? "unknown"}");
        sb.AppendLine($"runtime: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"os: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}, {RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"codegen: {(RuntimeFeature.IsDynamicCodeCompiled ? "managed JIT (dynamic code compiled)" : "native AOT (no dynamic code)")}");

        sb.AppendLine();
        sb.AppendLine($"-- breadcrumbs (last {_breadcrumbCapacity}, most recent last) --");
        lock (_breadcrumbs)
        {
            if (_breadcrumbs.Count == 0)
                sb.AppendLine("(none)");
            else
                foreach (var crumb in _breadcrumbs)
                    sb.AppendLine(crumb);
        }

        sb.AppendLine();
        sb.AppendLine("-- log tail --");
        var tail = _logTail?.Invoke();
        sb.AppendLine(string.IsNullOrEmpty(tail) ? "(none)" : tail);

        sb.AppendLine();
        sb.AppendLine("-- exception --");
        if (ex is null)
        {
            sb.AppendLine("(none)");
        }
        else
        {
            sb.AppendLine(ex.ToString());
            if (ex.Data.Count > 0)
            {
                sb.AppendLine("exception data:");
                foreach (System.Collections.DictionaryEntry entry in ex.Data)
                    sb.AppendLine($"  {entry.Key} = {entry.Value}");
            }
        }

        if (!string.IsNullOrEmpty(extra))
        {
            sb.AppendLine();
            sb.AppendLine(extra);
        }

        sb.AppendLine();
        sb.AppendLine("-- unmanaged crashes (NOT catchable by managed hooks) --");
        sb.AppendLine("Native faults — e.g. SIGSEGV inside a GPU driver — bypass managed exception");
        sb.AppendLine("hooks entirely; nothing above can capture those. Check the OS-level reports:");
        sb.AppendLine("  macOS:   ~/Library/Logs/DiagnosticReports  (a MoltenVK SIGSEGV was debugged there)");
        sb.AppendLine("  Windows: Event Viewer (eventvwr.msc) and WER reports");
        sb.AppendLine("  Linux:   coredumps (coredumpctl, or ulimit -c)");
        return sb.ToString();
    }
}
