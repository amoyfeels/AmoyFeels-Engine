/*
 * CrashLogSmoke
 *
 * Headless smoke test for AmoyFeels.CrashLog: verifies report content (header,
 * breadcrumbs ring, log tail, exception chain + data), the Panic API, unclean-shutdown
 * detection via the heartbeat marker, and best-effort cleanup. Prints "CrashLogSmoke OK".
 */
#:project ../src/AmoyFeels.CrashLog/AmoyFeels.CrashLog.csproj

using AmoyFeels.CrashLog;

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
    var before = CrashFiles(dir1).Length;
    try
    {
        CrashReporter.Panic("deliberate");
        Require(false, "Panic threw PanicException");
    }
    catch (PanicException e)
    {
        Require(e.Message == "deliberate", "PanicException carries the message");
    }

    Require(CrashFiles(dir1).Length == before + 1, "Panic wrote one report");
    var panicReport = ReadNewest(dir1);
    Require(panicReport.Contains("panic: deliberate"), "panic report carries the reason");
    Console.WriteLine($"  panic report: {Path.GetFileName(CrashFiles(dir1).OrderBy(File.GetLastWriteTimeUtc).Last())}");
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
