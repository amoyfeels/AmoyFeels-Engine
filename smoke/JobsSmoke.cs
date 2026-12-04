/*
 * JobsSmoke
 *
 * Headless smoke for AmoyFeels.Jobs: one-off jobs on disjoint state, ScheduleFor batches
 * (exact sums + batch counts), parallel-for vs serial wall-clock (evidence only — nothing
 * asserts on speedup), DependsOn ordering, TryComplete / WaitFor / PendingCount, and the
 * exception policy (captured, rethrown once at CompleteAll).
 */
#:project ../src/AmoyFeels.Jobs/AmoyFeels.Jobs.csproj

using System.Diagnostics;
using AmoyFeels.Jobs;

var failures = 0;

void Check(bool ok, string label)
{
    if (ok)
        Console.WriteLine($"  ok   {label}");
    else
    {
        Console.WriteLine($"  FAIL {label}");
        failures++;
    }
}

using var jobs = new JobSystem();
Console.WriteLine($"JobSystem: {jobs.WorkerCount} worker slots (Brutal JobScheduler runners)");
Check(jobs.WorkerCount >= 1, "worker count >= 1");

// ---- 1. one-off jobs on disjoint state --------------------------------------
var counters = new int[8];
var handles = new JobHandle[8];
for (var i = 0; i < 8; i++)
{
    var slot = i; // capture copy — disjoint state per job
    handles[i] = jobs.Schedule(() => counters[slot]++);
}

jobs.CompleteAll();

var sum = 0;
var allOnce = true;
for (var i = 0; i < counters.Length; i++)
{
    sum += counters[i];
    if (counters[i] != 1)
        allOnce = false;
}

Check(allOnce, "8 one-off jobs each ran exactly once");
Check(sum == 8, $"disjoint counters sum to 8 (got {sum})");
Check(jobs.CompletedJobs == 8, $"CompletedJobs == 8 after the burst (got {jobs.CompletedJobs})");
Check(jobs.TryComplete(handles[0]), "handle valid and complete after CompleteAll");

// ---- 2. ScheduleFor: exact sum and batch count ------------------------------
const int rangeEnd = 100_000;
const int batch = 1024;
const int expectedBatches = (rangeEnd + batch - 1) / batch; // 98
var batchesRun = 0;
var partials = new long[expectedBatches];
var rangeHandle = jobs.ScheduleFor(0, rangeEnd, batch, (start, end) =>
{
    long acc = 0;
    for (var i = start; i < end; i++)
        acc += i;
    partials[start / batch] = acc;
    Interlocked.Increment(ref batchesRun);
});
jobs.CompleteAll();

long gotSum = 0;
for (var i = 0; i < partials.Length; i++)
    gotSum += partials[i];
var expectedSum = (long)(rangeEnd - 1) * rangeEnd / 2;
Check(gotSum == expectedSum, $"ScheduleFor sum {gotSum} == {expectedSum}");
Check(batchesRun == expectedBatches,
    $"batches run {batchesRun} == ceil(100000/1024) = {expectedBatches}");
Check(jobs.TryComplete(rangeHandle), "a range is one handle and completes as one job");

// Parallel-for vs serial wall-clock over identical work — printed as evidence only.
const int timingItems = 2_000_000;
const int timingBatch = 16_384;

long Mix(long i) => (i * 2654435761L) ^ (i >> 5);

long Work(int start, int end)
{
    long acc = 0;
    for (var i = start; i < end; i++)
        acc += Mix(i);
    return acc;
}

var timingPartials = new long[(timingItems + timingBatch - 1) / timingBatch];
var stopwatch = Stopwatch.StartNew();
jobs.ScheduleFor(0, timingItems, timingBatch,
    (start, end) => timingPartials[start / timingBatch] = Work(start, end));
jobs.CompleteAll();
stopwatch.Stop();
var parallelMs = stopwatch.Elapsed.TotalMilliseconds;
long parallelTotal = 0;
for (var i = 0; i < timingPartials.Length; i++)
    parallelTotal += timingPartials[i];

stopwatch.Restart();
var serialTotal = Work(0, timingItems);
stopwatch.Stop();
var serialMs = stopwatch.Elapsed.TotalMilliseconds;

Check(parallelTotal == serialTotal, $"parallel result == serial result ({parallelTotal})");
Console.WriteLine(
    $"  perf parallel {parallelMs:F1} ms vs serial {serialMs:F1} ms ({jobs.WorkerCount} workers)" +
    $" — speedup x{serialMs / Math.Max(parallelMs, 0.001):F2}, evidence only");

// ---- 3. DependsOn ordering, including a chain -------------------------------
// The whole burst is wired before the dispatcher's debounce lapses, so the ordering is
// structural: a dependent that got collected mid-flight is re-pended, never run early.
var aDone = false;
var bSawA = false;
var cSawB = false;
var bHandle = jobs.Schedule(() => bSawA = Volatile.Read(ref aDone));
var aHandle = jobs.Schedule(() =>
{
    Thread.Sleep(30); // give any cheating dispatcher plenty of rope
    Volatile.Write(ref aDone, true);
});
jobs.DependsOn(bHandle, aHandle);
var cHandle = jobs.Schedule(() => cSawB = bSawA);
jobs.DependsOn(cHandle, bHandle);
jobs.CompleteAll();

Check(aDone, "prerequisite ran");
Check(bSawA, "dependent ran after prerequisite (flag observed set)");
Check(cSawB, "chained dependency respected (c after b after a)");

// ---- 4. TryComplete / WaitFor / PendingCount --------------------------------
using var gate = new ManualResetEventSlim(false);
var gatedHandle = jobs.Schedule(() => gate.Wait(TimeSpan.FromSeconds(5)));
Check(jobs.PendingCount == 1, $"PendingCount == 1 while gated (got {jobs.PendingCount})");
Check(!jobs.TryComplete(gatedHandle), "TryComplete false while the job is running");
gate.Set();
jobs.WaitFor(gatedHandle);
Check(jobs.TryComplete(gatedHandle), "TryComplete true after WaitFor returns");
Check(jobs.PendingCount == 0, "PendingCount == 0 when idle");

// ---- 5. exception policy: captured once, rethrown at CompleteAll ------------
var single = jobs.Schedule(() => throw new InvalidOperationException("boom-expected"));
var rethrewOriginal = false;
try
{
    jobs.CompleteAll();
}
catch (InvalidOperationException e)
{
    rethrewOriginal = e.Message == "boom-expected";
}

Check(rethrewOriginal, "single job failure rethrown at CompleteAll as its original exception");
Check(jobs.TryComplete(single), "a failed job still counts as completed");

jobs.CompleteAll(); // the reported-once rule: same failure must not rethrow
Check(true, "each failure reported exactly once (second CompleteAll silent)");

jobs.Schedule(() => throw new InvalidOperationException("boom-1"));
jobs.Schedule(() => throw new InvalidOperationException("boom-2"));
var aggregateCount = 0;
try
{
    jobs.CompleteAll();
}
catch (AggregateException e)
{
    aggregateCount = e.InnerExceptions.Count;
}

Check(aggregateCount == 2, $"two failures surface as AggregateException (got {aggregateCount})");

Console.WriteLine(failures == 0 ? "JobsSmoke OK" : $"JobsSmoke FAILED ({failures} failures)");
if (failures > 0)
    Environment.ExitCode = 1;
