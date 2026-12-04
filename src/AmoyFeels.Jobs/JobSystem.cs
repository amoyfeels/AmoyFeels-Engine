using System.Runtime.ExceptionServices;
using Brutal.Concurrency.Jobs;

namespace AmoyFeels.Jobs;

/// <summary>
/// The engine's job system — the parallelism seam games use for CPU work. Schedule work at
/// any time, order it with <see cref="DependsOn"/>, and call <see cref="CompleteAll"/> at the
/// frame boundary so the draw pass stays single-threaded and deterministic.
/// </summary>
/// <remarks>
/// <para><b>Threading model (how this wraps BRUTAL):</b> jobs execute inside Brutal's
/// <see cref="JobScheduler"/> as cost-balanced <see cref="IJob"/> work items on its
/// ThreadPool-backed runners. The upstream scheduler is a <i>batch</i> executor: it refuses
/// new work while a batch runs, and it has no per-job handles, completion callbacks or
/// dependencies (and each runner drains its queue on a single thread, so a job may never
/// block on another job of the same wave). This class adds exactly those missing semantics
/// as a thin layer: a dispatcher thread feeds the scheduler waves of ready work, and per-job
/// records provide handles, dependency release, completion counting and exception capture.
/// One gate lock protects all bookkeeping; job bodies never hold it.</para>
/// <para><b>Dispatch timing:</b> work is collected into a wave about 5 ms after the last
/// <see cref="Schedule"/>/<see cref="ScheduleFor"/> call, so a scheduling burst can wire
/// <see cref="DependsOn"/> before anything starts. Sync calls (<see cref="CompleteAll"/>,
/// <see cref="TryComplete"/>, <see cref="WaitFor"/>) flush pending work immediately — the
/// frame-boundary path adds no latency. Background jobs therefore start within ~5 ms and
/// overlap the caller's own frame work.</para>
/// <para><b>Dependency semantics (ordering only, no data-flow analysis):</b> a dependent's
/// body never starts before every prerequisite has completed — even if the wiring lands
/// mid-flight the work item is re-pended instead of run. <see cref="DependsOn"/> must be
/// called before the dependent's body has STARTED (call it in the same burst as the
/// <see cref="Schedule"/>); after that it throws. Dependency cycles deadlock by design —
/// don't build one.</para>
/// <para><b>Concurrency contract:</b> job bodies must be safe to run concurrently — shared
/// state needs caller-side synchronisation. <see cref="ScheduleFor"/> partitions
/// [<c>start</c>,<c>end</c>) into disjoint batches, so per-batch slots (indexed by batch)
/// are the intended accumulation pattern.</para>
/// <para><b>Exceptions:</b> a body's exception is captured and rethrown by
/// <see cref="CompleteAll"/> and <see cref="WaitFor"/> — the original exception when exactly
/// one job failed, an <see cref="AggregateException"/> when several did. Each failure is
/// reported once; <see cref="TryComplete"/> never throws.</para>
/// <para><b>Frame rule:</b> schedule during update, <see cref="CompleteAll"/> before draw.
/// Never call <see cref="CompleteAll"/>, <see cref="WaitFor"/> or <see cref="Dispose"/> from
/// inside a job body (deadlock). <b>v1 limit:</b> job records live until
/// <see cref="Dispose"/> — budget roughly a million jobs per system, or create a fresh
/// <see cref="JobSystem"/> per level.</para>
/// </remarks>
public sealed class JobSystem : IDisposable
{
    /// <summary>How long the dispatcher waits after the last schedule before collecting a
    /// wave, so a scheduling burst can wire dependencies first. Sync calls flush immediately.</summary>
    private const int DispatchDebounceMs = 5;

    /// <summary>One scheduled job: a single action, or a range split into batch work items.</summary>
    private sealed class JobRecord
    {
        public long Id;
        public Action? Body;
        public Action<int, int>? RangeBody;
        public int RangeStart;
        public int RangeEnd;
        public int RangeBatch;
        public int RemainingItems;      // 1 for a single job; batch count for a range
        public int UnmetPrerequisites;
        public List<JobRecord>? Dependents;
        public bool Started;            // collected into a wave (may still be re-pended)
        public bool Running;            // its body has started — ordering can no longer be added
        public bool Completed;
        public bool Reported;           // its failures have been surfaced once
        public List<Exception>? Errors; // captured body exceptions (record-locked)

        public void AddError(Exception error)
        {
            lock (this)
                (Errors ??= []).Add(error);
        }

        public List<Exception>? TakeErrors()
        {
            lock (this)
            {
                if (Errors == null || Errors.Count == 0)
                    return null;
                var copy = new List<Exception>(Errors);
                Errors.Clear();
                return copy;
            }
        }
    }

    /// <summary>The <see cref="IJob"/> wrapper the upstream scheduler runs.</summary>
    private sealed class WorkItem : IJob
    {
        public JobSystem Owner = null!;
        public JobRecord Record = null!;
        public Action? Body;
        public Action<int, int>? RangeBody;
        public int Start;
        public int End;

        public void Run()
        {
            // Under the gate: either the dependency is unmet (re-pend, never block a runner —
            // a runner drains its queue on one thread and would deadlock) or the body starts
            // atomically with Running=true, so a late DependsOn reliably throws instead of
            // silently violating the ordering.
            lock (Owner._gate)
            {
                if (Record.UnmetPrerequisites > 0)
                {
                    Record.Started = false;
                    Owner._pending.Add(Record);
                    return;
                }

                Record.Running = true;
            }

            try
            {
                if (Body != null)
                    Body();
                else
                    RangeBody!(Start, End);
            }
            catch (Exception error)
            {
                Record.AddError(error);
            }
            finally
            {
                Owner.OnWorkItemCompleted(Record);
            }
        }
    }

    private readonly JobScheduler _scheduler;
    private readonly Thread _dispatcher;
    private readonly object _gate = new();
    private readonly List<JobRecord> _pending = [];
    private readonly Dictionary<long, JobRecord> _records = [];
    private long _nextId = 1;
    private long _lastScheduleTicks;
    private int _incomplete;
    private bool _flush;
    private bool _shutdown;
    private bool _disposed;

    /// <summary>Runner slots jobs are balanced across (Brutal JobScheduler runners).
    /// Each runner drains its queue on a system ThreadPool thread, so true thread
    /// parallelism follows the ThreadPool (it injects threads as needed).</summary>
    public int WorkerCount { get; }

    /// <summary>Jobs completed so far — every finished <see cref="Schedule"/>/
    /// <see cref="ScheduleFor"/> counts once (a range is one job).</summary>
    public long CompletedJobs { get; private set; }

    /// <summary>Scheduled jobs that have not completed yet (includes dependency-blocked ones).</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _incomplete;
        }
    }

    /// <summary>Creates a job system and starts its dispatcher.</summary>
    /// <param name="workerCount">Runner slots to balance jobs across.
    /// 0 = <c>Environment.ProcessorCount - 1</c>, clamped to at least 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="workerCount"/> is negative.</exception>
    public JobSystem(int workerCount = 0)
    {
        if (workerCount < 0)
            throw new ArgumentOutOfRangeException(nameof(workerCount), "Worker count must be 0 (auto) or positive.");
        if (workerCount == 0)
            workerCount = Math.Max(1, Environment.ProcessorCount - 1);

        WorkerCount = workerCount;
        _scheduler = new JobScheduler((uint)workerCount, "AmoyFeels.Jobs");
        _dispatcher = new Thread(DispatchLoop)
        {
            Name = "AmoyFeels.Jobs dispatcher",
            IsBackground = true,
        };
        _dispatcher.Start();
    }

    /// <summary>Schedules one background job and returns its handle.</summary>
    /// <remarks>Callable at any time from the game thread (or a job body): the work starts on
    /// the next wave (~<see cref="DispatchDebounceMs"/> ms) and overlaps the caller's work.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The job system is disposed.</exception>
    public JobHandle Schedule(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var record = new JobRecord { Id = _nextId++, Body = work, RemainingItems = 1 };
            _records.Add(record.Id, record);
            _pending.Add(record);
            _incomplete++;
            _lastScheduleTicks = Environment.TickCount64;
            Monitor.PulseAll(_gate);
            return new JobHandle(record.Id);
        }
    }

    /// <summary>Schedules a parallel-for: the range [<paramref name="start"/>,
    /// <paramref name="end"/>) split into batches of <paramref name="batchSize"/>, balanced
    /// across the workers. Returns ONE handle covering the whole range.</summary>
    /// <param name="rangeWork">Called once per batch as (batchStart, batchEndExclusive).
    /// Batches are disjoint — accumulate into per-batch slots, never shared state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="rangeWork"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="end"/> &lt;=
    /// <paramref name="start"/>, or <paramref name="batchSize"/> &lt; 1.</exception>
    /// <exception cref="ObjectDisposedException">The job system is disposed.</exception>
    public JobHandle ScheduleFor(int start, int end, int batchSize, Action<int, int> rangeWork)
    {
        ArgumentNullException.ThrowIfNull(rangeWork);
        if (end <= start)
            throw new ArgumentOutOfRangeException(nameof(end), "Empty range: end must be greater than start.");
        if (batchSize < 1)
            throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be at least 1.");

        var batchCount = (end - start + batchSize - 1) / batchSize;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var record = new JobRecord
            {
                Id = _nextId++,
                RangeBody = rangeWork,
                RangeStart = start,
                RangeEnd = end,
                RangeBatch = batchSize,
                RemainingItems = batchCount,
            };
            _records.Add(record.Id, record);
            _pending.Add(record);
            _incomplete++;
            _lastScheduleTicks = Environment.TickCount64;
            Monitor.PulseAll(_gate);
            return new JobHandle(record.Id);
        }
    }

    /// <summary>Orders two jobs: the <paramref name="dependent"/>'s body will not start before
    /// the <paramref name="prerequisite"/> has completed. Ordering only — no data-flow
    /// analysis, and a job may gain several prerequisites (all must complete).</summary>
    /// <remarks>Call it in the same scheduling burst as the dependent's
    /// <see cref="Schedule"/>. If the dependent's body has already STARTED the ordering can
    /// no longer be added and this throws; if it merely got collected mid-flight it is
    /// re-pended and the ordering still holds.</remarks>
    /// <exception cref="ArgumentException">Unknown handle, or a job depending on itself.</exception>
    /// <exception cref="InvalidOperationException">The dependent's body has already started
    /// or completed.</exception>
    public void DependsOn(JobHandle dependent, JobHandle prerequisite)
    {
        lock (_gate)
        {
            if (!_records.TryGetValue(dependent.Id, out var dependentRecord))
                throw new ArgumentException("Unknown dependent handle.", nameof(dependent));
            if (!_records.TryGetValue(prerequisite.Id, out var prerequisiteRecord))
                throw new ArgumentException("Unknown prerequisite handle.", nameof(prerequisite));
            if (dependent.Id == prerequisite.Id)
                throw new ArgumentException("A job cannot depend on itself.", nameof(dependent));
            if (dependentRecord.Running || dependentRecord.Completed)
                throw new InvalidOperationException(
                    "DependsOn must be called before the dependent job's body starts.");
            if (prerequisiteRecord.Completed)
                return; // already satisfied

            (prerequisiteRecord.Dependents ??= []).Add(dependentRecord);
            dependentRecord.UnmetPrerequisites++;
        }
    }


    /// <summary>Blocks until every scheduled job has finished — the frame-boundary rule:
    /// call before the draw pass. Flushes pending dispatch immediately, then rethrows any
    /// captured job failures (see the class remarks).</summary>
    /// <exception cref="AggregateException">Several job bodies threw (a single failure
    /// rethrows its original exception instead).</exception>
    public void CompleteAll()
    {
        List<Exception>? errors;
        lock (_gate)
        {
            _flush = true;
            Monitor.PulseAll(_gate);
            while (_incomplete > 0)
                Monitor.Wait(_gate);
            errors = CollectUnreportedErrorsLocked();
        }

        Rethrow(errors);
    }

    /// <summary>True when the job has completed. Never throws — failures surface at
    /// <see cref="CompleteAll"/>/<see cref="WaitFor"/>. Unknown or invalid handles are false.</summary>
    public bool TryComplete(JobHandle handle)
    {
        lock (_gate)
        {
            _flush = true;
            Monitor.PulseAll(_gate);
            return _records.TryGetValue(handle.Id, out var record) && record.Completed;
        }
    }

    /// <summary>Blocks until the given job completes, then rethrows its captured failure (if
    /// any and not yet reported).</summary>
    /// <exception cref="ArgumentException">Unknown handle.</exception>
    /// <exception cref="AggregateException">Several of the job's batches threw (a single
    /// failure rethrows its original exception instead).</exception>
    public void WaitFor(JobHandle handle)
    {
        List<Exception>? errors;
        lock (_gate)
        {
            if (!_records.TryGetValue(handle.Id, out var record))
                throw new ArgumentException("Unknown job handle.", nameof(handle));
            _flush = true;
            Monitor.PulseAll(_gate);
            while (!record.Completed)
                Monitor.Wait(_gate);
            errors = TakeUnreportedErrorsLocked(record);
        }

        Rethrow(errors);
    }

    /// <summary>Stops the dispatcher after draining already-schedulable work; further
    /// scheduling throws. Dependency-blocked records are abandoned (never call this with
    /// live dependency cycles — those never drain). Safe to call more than once.</summary>
    public void Dispose()
    {
        Thread dispatcher;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _shutdown = true;
            dispatcher = _dispatcher;
            Monitor.PulseAll(_gate);
        }

        dispatcher.Join();
    }

    /// <summary>Feeds the upstream scheduler waves of ready work until nothing is left.
    /// Waits out the dispatch debounce (sync calls flush past it), never holds the gate
    /// while the upstream scheduler runs — job completions need it.</summary>
    private void DispatchLoop()
    {
        var wave = new List<WorkItem>();
        while (true)
        {
            lock (_gate)
            {
                while (true)
                {
                    if (!HasReadyLocked())
                    {
                        _flush = false; // nothing pending: the next schedule debounces again
                        if (_shutdown)
                            return;
                        Monitor.Wait(_gate);
                        continue;
                    }

                    if (_flush || _shutdown)
                        break;

                    var debounceRemaining =
                        DispatchDebounceMs - (Environment.TickCount64 - _lastScheduleTicks);
                    if (debounceRemaining <= 0)
                        break;
                    Monitor.Wait(_gate, (int)debounceRemaining);
                }

                _flush = false;
                for (var i = _pending.Count - 1; i >= 0; i--)
                {
                    var record = _pending[i];
                    if (record.UnmetPrerequisites > 0)
                        continue;
                    _pending.RemoveAt(i);
                    record.Started = true;
                    if (record.Body != null)
                    {
                        wave.Add(new WorkItem { Owner = this, Record = record, Body = record.Body });
                    }
                    else
                    {
                        for (var start = record.RangeStart; start < record.RangeEnd; start += record.RangeBatch)
                        {
                            wave.Add(new WorkItem
                            {
                                Owner = this,
                                Record = record,
                                RangeBody = record.RangeBody,
                                Start = start,
                                End = Math.Min(start + record.RangeBatch, record.RangeEnd),
                            });
                        }
                    }
                }
            }

            // The upstream scheduler refuses new work while it runs and its Wait() busy-spins
            // the caller — both kept outside our gate so completions can proceed.
            foreach (var item in wave)
                _scheduler.Queue(item, item.Body != null ? 1 : item.End - item.Start);
            _scheduler.ExecuteJobs();
            _scheduler.Wait();
            wave.Clear();
        }
    }

    /// <summary>True when any pending record has all prerequisites satisfied.</summary>
    private bool HasReadyLocked()
    {
        foreach (var record in _pending)
        {
            if (record.UnmetPrerequisites == 0)
                return true;
        }

        return false;
    }

    /// <summary>Called by every work item when it finishes (success or failure).</summary>
    private void OnWorkItemCompleted(JobRecord record)
    {
        lock (_gate)
        {
            if (--record.RemainingItems == 0)
                CompleteRecordLocked(record);
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Marks a record complete and releases its dependents (they become ready;
    /// the dispatcher picks them up on the next wave).</summary>
    private void CompleteRecordLocked(JobRecord record)
    {
        record.Completed = true;
        _incomplete--;
        CompletedJobs++;
        if (record.Dependents == null)
            return;
        foreach (var dependent in record.Dependents)
            dependent.UnmetPrerequisites--;
    }

    /// <summary>Collects failures not yet surfaced, marking every completed record reported.</summary>
    private List<Exception>? CollectUnreportedErrorsLocked()
    {
        List<Exception>? errors = null;
        foreach (var record in _records.Values)
        {
            if (!record.Completed || record.Reported)
                continue;
            record.Reported = true;
            var recordErrors = record.TakeErrors();
            if (recordErrors != null)
                (errors ??= []).AddRange(recordErrors);
        }

        return errors;
    }

    /// <summary>Takes one record's unsurfaced failures (reported-once rule).</summary>
    private static List<Exception>? TakeUnreportedErrorsLocked(JobRecord record)
    {
        if (record.Reported)
            return null;
        record.Reported = true;
        return record.TakeErrors();
    }

    /// <summary>Surfaces captured failures: the original exception when exactly one job
    /// failed, an <see cref="AggregateException"/> otherwise. Failures are reported once.</summary>
    private static void Rethrow(List<Exception>? errors)
    {
        if (errors == null || errors.Count == 0)
            return;
        if (errors.Count == 1)
            ExceptionDispatchInfo.Capture(errors[0]).Throw();
        throw new AggregateException("One or more jobs failed.", errors);
    }
}
