/*
 * CrashLogSmoke
 *
 * Headless smoke test for AmoyFeels.CrashLog: verifies report content (header,
 * breadcrumbs ring, log tail, exception chain + data), the Panic API, unclean-shutdown
 * detection via the heartbeat marker, and best-effort cleanup. Prints "CrashLogSmoke OK".
 */
#:project ../../src/AmoyFeels.CrashLog/AmoyFeels.CrashLog.csproj


using AmoyFeels;
var root = Path.Combine(Path.GetTempPath(), "crashlog-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var failures = 0;

void Require(bool ok, string what)
{
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok)
        failures++;
}

string[] CrashFiles(string dir) => Directory.GetFiles(dir, "crash-*.txt");

string ReadNewest(string dir) =>
    File.ReadAllText(CrashFiles(dir).OrderBy(File.GetLastWriteTimeUtc).Last());

// ---- 1) report content: header, breadcrumb ring, tail, exception chain + data ----
var dir1 = Path.Combine(root, "reports");
using (var reporter = new CrashReporter("smoke-app", dir1, breadcrumbCapacity: 4))
{
    reporter.Version = "1.2.3";
    reporter.Install();
    reporter.Startup();
    for (var i = 0; i < 10; i++)
        reporter.Breadcrumb($"event-{i}");
    reporter.SetLogTail(() => "tail-line-1\ntail-line-2");
    var ex = new InvalidOperationException("boom", new Exception("inner-exception"));
    ex.Data["smoke-key"] = "smoke-value";
    reporter.WriteReport("smoke test", ex);

    Require(CrashFiles(dir1).Length == 1, "exactly one report written");
    var report = ReadNewest(dir1);
    Console.WriteLine($"  report file: {Path.GetFileName(CrashFiles(dir1)[0])} ({report.Length} bytes)");
    Require(report.Contains("reason: smoke test"), "header contains reason");
    Require(report.Contains("AmoyFeels Engine"), "header contains engine name");
    Require(report.Contains("version: 1.2.3"), "header contains version");
    Require(report.Contains("codegen:"), "header contains codegen hint");
    Require(report.Contains("event-9") && report.Contains("event-6"), "ring kept the last 4 breadcrumbs");
    Require(!report.Contains("event-5"), "ring dropped breadcrumbs beyond capacity");
    Require(report.Contains("tail-line-1") && report.Contains("tail-line-2"), "log tail included");
    Require(report.Contains("InvalidOperationException") && report.Contains("boom"), "exception type + message included");
    Require(report.Contains("inner-exception"), "inner exception included");
    Require(report.Contains("smoke-key = smoke-value"), "exception data included");
    Require(report.Contains("DiagnosticReports"), "unmanaged-crash note points at macOS reports");

    // ---- 2) Panic API ----
    var beforeFiles = CrashFiles(dir1).ToHashSet(StringComparer.OrdinalIgnoreCase);
    try
    {
        CrashReporter.Panic("deliberate");
        Require(false, "Panic threw PanicException");
    }
    catch (PanicException e)
    {
        Require(e.Message == "deliberate", "PanicException carries the message");
    }

    var afterFiles = CrashFiles(dir1);
    Require(afterFiles.Length == beforeFiles.Count + 1, "Panic wrote one report");
    var panicFile = afterFiles.FirstOrDefault(p => !beforeFiles.Contains(p))
        ?? afterFiles.OrderBy(File.GetLastWriteTimeUtc).Last();
    var panicReport = File.ReadAllText(panicFile);
    Require(panicReport.Contains("panic: deliberate"), "panic report carries the reason");
    Console.WriteLine($"  panic report: {Path.GetFileName(panicFile)}");
}

// ---- 3) unclean shutdown detection (marker left by a "crashed" run) ----
var dir2 = Path.Combine(root, "unclean");
var crashedRun = new CrashReporter("unclean-app", dir2); // never Shutdown/Disposed: simulates a crash
crashedRun.Startup();
using (var nextRun = new CrashReporter("unclean-app", dir2))
{
    nextRun.Startup();
    var unclean = CrashFiles(dir2).FirstOrDefault(p => p.Contains("unclean-shutdown"));
    Require(unclean != null, "unclean-shutdown report written on Startup with a stale marker");
    if (unclean != null)
    {
        var text = File.ReadAllText(unclean);
        Console.WriteLine($"  unclean report: {Path.GetFileName(unclean)}");
        Require(text.Contains("did not exit cleanly"), "unclean report explains the reason");
        Require(text.Contains("app=unclean-app"), "unclean report includes the stale marker");
    }
}

// ---- 4) unobserved task exception hook (best-effort, non-assertive: GC timing) ----
var dir3 = Path.Combine(root, "unobserved");
using (var reporter = new CrashReporter("unobserved-app", dir3))
{
    reporter.Install();
    _ = Task.Run(() => throw new Exception("unobserved-task-boom"));
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    Thread.Sleep(200);
    var fired = CrashFiles(dir3).Any(p => File.ReadAllText(p).Contains("unobserved-task-boom"));
    Console.WriteLine(fired
        ? "  ok: unobserved task exception handler fired and wrote a report"
        : "  note: unobserved event did not fire this run (GC timing) — hook is installed and covered by the write path");
}

// ---- 5) auto-attach: opt-out, idempotence, manual-wins, marker fields ----
var optoutDir = Path.Combine(root, "optout");
Environment.SetEnvironmentVariable("AMOYFEELS_CRASHLOG", "0");
Require(CrashReporter.AutoAttach("opted-out", optoutDir) == null, "AMOYFEELS_CRASHLOG=0 opts out (returns null)");
Require(!Directory.Exists(optoutDir), "opt-out leaves no directory behind");
Environment.SetEnvironmentVariable("AMOYFEELS_CRASHLOG", null);

var dir5 = Path.Combine(root, "auto");
var auto = CrashReporter.AutoAttach("smoke-auto", dir5, "7.7.7");
Require(auto != null, "AutoAttach creates the default reporter");
Require(ReferenceEquals(auto, CrashReporter.AutoAttach("ignored", "ignored")), "AutoAttach is idempotent (same instance back)");
var markerPath = Path.Combine(dir5, "smoke-auto.running");
Require(File.Exists(markerPath), "AutoAttach writes the heartbeat marker (Startup)");
var markerText = File.ReadAllText(markerPath);
Require(markerText.Contains("app=smoke-auto") && markerText.Contains("version=7.7.7"), "marker carries app + version");
Require(CrashReporter.Current != null, "AutoAttach publishes Current for Panic + breadcrumbs");
auto!.Dispose();

var manualDir = Path.Combine(root, "manual");
var manual = new CrashReporter("manual-app", manualDir);
manual.Install();
Require(ReferenceEquals(manual, CrashReporter.AutoAttach("auto-loses", Path.Combine(root, "loses"))),
    "manually installed reporter wins over AutoAttach");
manual.Dispose();

// ---- 6) marker lifecycle: clean exit removes the marker, crash KEEPS it ----
// The clean run comes first: the crash run below intentionally leaves its reporter
// un-disposed (a crashed process never disposes), so AutoAttach would rightly return
// that same reporter to any later call — by design (manual-wins / idempotent).
var dir7 = Path.Combine(root, "clean");
var clean = CrashReporter.AutoAttach("clean-app", dir7);
Require(File.Exists(Path.Combine(dir7, "clean-app.running")), "marker present during a clean run");
clean!.NotifyCleanExit();
Require(!File.Exists(Path.Combine(dir7, "clean-app.running")), "clean exit REMOVES the marker");
clean.Dispose();

var dir6 = Path.Combine(root, "lifecycle");
var life = CrashReporter.AutoAttach("life-app", dir6);
life!.Breadcrumb("boot");
life.Breadcrumb("level:store");
life.SimulateCrashForTests(new InvalidOperationException("simulated crash")); // documented test seam: the real hook path
var lifeReport = ReadNewest(dir6);
Require(lifeReport.Contains("reason: unhandled exception"), "crash seam writes the unhandled-exception report");
Require(lifeReport.Contains("simulated crash") && lifeReport.Contains("InvalidOperationException"), "report carries the exception stack");
Require(lifeReport.Contains("boot") && lifeReport.Contains("level:store"), "breadcrumbs included in the crash report");
life.NotifyCleanExit(); // the ProcessExit hook's own entry point
Require(File.Exists(Path.Combine(dir6, "life-app.running")), "crashed run KEEPS the marker (next Startup reports unclean shutdown)");
// (life stays un-disposed on purpose — see the note above.)

// ---- cleanup ----
try
{
    Directory.Delete(root, recursive: true);
    Console.WriteLine($"  cleaned up {root}");
}
catch (Exception e)
{
    Console.WriteLine($"  cleanup note: {e.Message}");
}

if (failures > 0)
{
    Console.WriteLine($"CrashLogSmoke FAIL ({failures} checks)");
    Environment.Exit(1);
}

Console.WriteLine("CrashLogSmoke OK");
