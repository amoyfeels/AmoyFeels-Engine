namespace AmoyFeels;

/// <summary>
/// A data-parallel kernel over one aligned group's span pair — one call per ROW
/// CHUNK, potentially from several worker threads at once.
///
/// THE KERNEL CONTRACT (the law that makes parallel safe and deterministic): rows
/// are INDEPENDENT — the kernel may freely read/write row <c>i</c> of its spans but
/// must never touch any row outside them, and must not touch entities, groups or
/// components beyond the given spans. A kernel that follows the rule produces
/// BIT-IDENTICAL results to the same loop run sequentially, whatever the chunking
/// (each row's arithmetic is its own).
/// </summary>
public delegate void SpanKernel<T1, T2>(Span<T1> first, Span<T2> second)
    where T1 : struct
    where T2 : struct;

/// <summary>
/// A data-parallel kernel over one aligned group's SoA field spans — the same
/// row-independence contract as <see cref="SpanKernel{T1, T2}"/>: write only the
/// rows inside your spans, and the result is bit-identical to a sequential sweep.
/// </summary>
public delegate void SoaKernel(SoaSpans first, SoaSpans second);

/// <summary>
/// Shared chunking + join for the parallel sweeps: rows are split into chunks of at
/// least <c>minChunkRows</c> (about two per worker) and handed to the
/// <see cref="JobSystem"/> pool; the caller's sweep returns only when EVERY chunk
/// has completed (the loop-attachment law: a parallel sweep is over before the
/// frame continues). Small sweeps and single-worker pools run inline — thread
/// handoff would only cost.
/// </summary>
internal static class ParallelSweep
{
    internal static void Run(JobSystem jobs, int rows, int minChunkRows, Action<int, int> rangeWork)
    {
        if (rows <= 0)
            return;

        if (jobs.WorkerCount <= 1 || rows <= minChunkRows)
        {
            rangeWork(0, rows);
            return;
        }

        var chunk = Math.Max(minChunkRows, (rows + jobs.WorkerCount * 2 - 1) / (jobs.WorkerCount * 2));
        var handle = jobs.ScheduleFor(0, rows, chunk, rangeWork);
        jobs.WaitFor(handle);
    }
}
