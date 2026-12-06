namespace AmoyFeels;

/// <summary>
/// Runs registered systems over a <see cref="World"/>, once per update.
///
/// SEQUENTIAL IS THE LAW BY DEFAULT: systems run in registration order — the
/// deterministic contract (asserted by LoopEcsSmoke). A system registered with
/// <c>parallel: true</c> opts into concurrency: consecutive parallel systems form
/// one BATCH that is fanned across a <see cref="JobSystem"/>' workers and joined
/// before the next system runs (the loop-attachment law — the update is over
/// before the frame continues).
///
/// THE PARALLEL PROMISE (the customer's side of the contract): parallel systems
/// must NOT touch each other's data. Within one batch, execution order and
/// interleaving are UNSPECIFIED — two systems writing the same component race,
/// and that is a game bug, not an engine one. Systems with no worker pool
/// (<c>jobs</c> null) run in order — honest sequential fallback, documented.
/// </summary>
public sealed class SystemScheduler
{
    private readonly List<ISystem> _systems = [];
    private readonly List<bool> _parallel = [];
    private readonly JobSystem? _jobs;

    /// <summary>
    /// Creates a scheduler. <paramref name="jobs"/> is the worker pool for parallel
    /// batches; without one, parallel systems simply run in order (no threads, no
    /// surprises).
    /// </summary>
    public SystemScheduler(JobSystem? jobs = null) => _jobs = jobs;

    /// <summary>
    /// Registers a system. Sequential (the default) preserves registration order;
    /// <paramref name="parallel"/> marks it for concurrent batch execution — see the
    /// class remarks for the promise that makes that safe.
    /// </summary>
    public void Add(ISystem system, bool parallel = false)
    {
        ArgumentNullException.ThrowIfNull(system);
        _systems.Add(system);
        _parallel.Add(parallel);
    }

    /// <summary>Runs every registered system once, in registration order.</summary>
    public void Update(World world, in TimeInfo time)
    {
        ArgumentNullException.ThrowIfNull(world);

        var i = 0;
        while (i < _systems.Count)
        {
            if (!_parallel[i])
            {
                _systems[i].Update(world, in time);
                i++;
                continue;
            }

            // one parallel batch: the consecutive parallel-flagged run
            var start = i;
            while (i < _systems.Count && _parallel[i])
                i++;
            var count = i - start;

            if (_jobs is null || _jobs.WorkerCount <= 1 || count == 1)
            {
                for (var k = start; k < i; k++)
                    _systems[k].Update(world, in time);
                continue;
            }

            var t = time;
            var batchStart = start;
            var handle = _jobs.ScheduleFor(0, count, 1, (s, e) =>
            {
                for (var k = s; k < e; k++)
                    _systems[batchStart + k].Update(world, t);
            });
            _jobs.WaitFor(handle);
        }
    }
}
