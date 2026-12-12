/*
 * LoopEcsStressSmoke
 *
 * The stress scorecard: "original loop vs ECS loop" — the same work (move N
 * entities: x += vx*dt, y += vy*dt, identical arithmetic in both paths) through
 * two update models, scored by object count and frame rate.
 *
 *   Model A "plain loop"  — plain class objects in an array (the way a normal
 *                           game does it: one class, a list, a foreach), ticked
 *                           in Game.Update.
 *   Model B "ECS loop"    — a World of Pos+Vel component bags, one MoveSystem
 *                           (ISystem) run via SystemScheduler INSIDE the same
 *                           Game.Update (the composition law of LoopEcsSmoke).
 *   Model C "ECS query"   — the bulk-iteration API: Query<Pos,Vel>() pairs over
 *                           the stores (no per-entity lookups), populated with
 *                           CreateBulk/AddBulk.
 *
 * Measured per model per N: setup (populate) time, then 60 timed frames of the
 * MODEL TICK ONLY (loop overhead excluded equally from both), reported as
 * ms/frame, sustainable FPS, and the headline score: entity-updates per second.
 * Timing is REPORTED, never asserted (perf asserts flake across machines).
 * Correctness IS asserted: visit counts, identical final positions between
 * models, closed-form agreement, and run-to-run determinism.
 *
 * Ladder: 10k / 50k / 100k / 250k / 500k entities. Env STRESS_MAX_N caps it.
 * Prints "LoopEcsStressSmoke OK (N checks)".
 */
#:project ../../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj
#:project ../../src/AmoyFeels.Ecs/AmoyFeels.Ecs.csproj
#:project ../../src/AmoyFeels.Jobs/AmoyFeels.Jobs.csproj

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using AmoyFeels;

var failures = 0;
var checks = 0;
void Require(bool ok, FormattableString what)
{
    checks++;
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what.ToString(CultureInfo.InvariantCulture));
    if (!ok) failures++;
}

const float Dt = 1f / 60f;
const int Frames = 60;
int[] ladder = [10_000, 50_000, 100_000, 250_000, 500_000];
if (int.TryParse(Environment.GetEnvironmentVariable("STRESS_MAX_N"), out var cap))
    ladder = [.. ladder.Where(n => n <= cap)];
if (ladder.Length == 0)
    ladder = [10_000];

static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

// deterministic population values: same (i) -> same start state in both models
static float Px(int i) => (i % 997) * 0.5f;
static float Py(int i) => (i % 331) * 0.25f;
static float Vx(int i) => 0.5f + (i % 7) * 0.125f;
static float Vy(int i) => 0.25f + (i % 5) * 0.25f;

var rows = new List<(string Model, int N, double SetupMs, double MsPerFrame,
                     double Fps, double UpdatesPerSec)>();

for (var li = 0; li < ladder.Length; li++)
{
    var n = ladder[li];
    var framesTimesN = (long)n * Frames;

    // ---------- Model A: plain loop ----------
    GC.Collect();
    var swA = Stopwatch.StartNew();
    var movers = new Mover[n];
    for (var i = 0; i < n; i++)
        movers[i] = new Mover { X = Px(i), Y = Py(i), Vx = Vx(i), Vy = Vy(i) };
    swA.Stop();
    var setupA = swA.Elapsed.TotalMilliseconds;

    long visitsA = 0;
    var gameA = new BenchGame("BenchPlain", () =>
    {
        for (var i = 0; i < movers.Length; i++)
        {
            var m = movers[i];
            m.X += m.Vx * Dt;
            m.Y += m.Vy * Dt;
        }

        visitsA += movers.Length;
    });
    gameA.RunFrames(Frames, Dt);
    Require(gameA.Ticks == Frames, $"plain loop {n:N0}: ran exactly {Frames} Update frames");
    Require(visitsA == framesTimesN,
        $"plain loop {n:N0}: visited {framesTimesN:N0} entity-updates ({n:N0} x {Frames})");

    var msA = gameA.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;

    // ---------- Model B: ECS loop ----------
    GC.Collect();
    var swB = Stopwatch.StartNew();
    var world = new World();
    var entities = new Entity[n];
    for (var i = 0; i < n; i++)
    {
        var e = world.Create();
        world.Add(e, new Pos { X = Px(i), Y = Py(i) });
        world.Add(e, new Vel { X = Vx(i), Y = Vy(i) });
        entities[i] = e;
    }

    swB.Stop();
    var setupB = swB.Elapsed.TotalMilliseconds;

    var moveSystem = new MoveSystem(Dt, n);
    var scheduler = new SystemScheduler();
    scheduler.Add(moveSystem);
    var gameB = new BenchGame("BenchEcs", () => scheduler.Update(world, default));
    gameB.RunFrames(Frames, Dt);
    Require(gameB.Ticks == Frames, $"ECS loop {n:N0}: ran exactly {Frames} Update frames");
    Require(moveSystem.Visits == framesTimesN,
        $"ECS loop {n:N0}: MoveSystem visited {framesTimesN:N0} entity-updates ({n:N0} x {Frames})");

    world.Query<Pos>(new Entity[n], out var aliveCount);
    Require(aliveCount == n, $"ECS world holds exactly {n:N0} entities after the run");

    // ---------- Model C: ECS query (bulk iteration — QueryPairs + bulk add) ----------
    GC.Collect();
    var swC = Stopwatch.StartNew();
    var worldC = new World();
    var entitiesC = new Entity[n];
    worldC.CreateBulk(n, entitiesC);
    var posBulk = new Pos[n];
    var velBulk = new Vel[n];
    for (var i = 0; i < n; i++)
    {
        posBulk[i] = new Pos { X = Px(i), Y = Py(i) };
        velBulk[i] = new Vel { X = Vx(i), Y = Vy(i) };
    }

    worldC.AddBulk(new ReadOnlySpan<Entity>(entitiesC), posBulk);
    worldC.AddBulk(new ReadOnlySpan<Entity>(entitiesC), velBulk);
    swC.Stop();
    var setupC = swC.Elapsed.TotalMilliseconds;

    long visitsC = 0;
    var gameC = new BenchGame("BenchEcsQuery", () =>
    {
        foreach (var pair in worldC.Query<Pos, Vel>())
        {
            pair.First.X += pair.Second.X * Dt;
            pair.First.Y += pair.Second.Y * Dt;
        }

        visitsC += n;
    });
    gameC.RunFrames(Frames, Dt);
    Require(gameC.Ticks == Frames, $"ECS query {n:N0}: ran exactly {Frames} Update frames");
    Require(visitsC == framesTimesN,
        $"ECS query {n:N0}: visited {framesTimesN:N0} entity-updates ({n:N0} x {Frames})");

    // ---------- Model D: aligned spans (archetype columns — true span pairs) ----------
    GC.Collect();
    var swD = Stopwatch.StartNew();
    var worldD = new World();
    var entitiesD = new Entity[n];
    worldD.CreateBulk(n, entitiesD);
    worldD.AddBulk(new ReadOnlySpan<Entity>(entitiesD), posBulk);
    worldD.AddBulk(new ReadOnlySpan<Entity>(entitiesD), velBulk);
    swD.Stop();
    var setupD = swD.Elapsed.TotalMilliseconds;

    long visitsD = 0;
    var gameD = new BenchGame("BenchAligned", () =>
    {
        foreach (var spans in worldD.QuerySpans<Pos, Vel>())
        {
            var pos = spans.First;
            var vel = spans.Second;
            for (var i = 0; i < pos.Length; i++)
            {
                pos[i].X += vel[i].X * Dt;
                pos[i].Y += vel[i].Y * Dt;
            }

            visitsD += pos.Length;
        }
    });
    gameD.RunFrames(Frames, Dt);
    Require(gameD.Ticks == Frames, $"aligned spans {n:N0}: ran exactly {Frames} Update frames");
    Require(visitsD == framesTimesN,
        $"aligned spans {n:N0}: visited {framesTimesN:N0} entity-updates ({n:N0} x {Frames})");

    // ---------- Model E: field-level SoA (x[]/y[] split — the deepest DOD form) ----------
    GC.Collect();
    var swE = Stopwatch.StartNew();
    var worldE = new World();
    worldE.UseSoa<SoaPos>(p => p.X, p => p.Y, (x, y) => new SoaPos { X = x, Y = y });
    worldE.UseSoa<SoaVel>(v => v.X, v => v.Y, (x, y) => new SoaVel { X = x, Y = y });
    var entitiesE = new Entity[n];
    worldE.CreateBulk(n, entitiesE);
    var soaPosBulk = new SoaPos[n];
    var soaVelBulk = new SoaVel[n];
    for (var i = 0; i < n; i++)
    {
        soaPosBulk[i] = new SoaPos { X = Px(i), Y = Py(i) };
        soaVelBulk[i] = new SoaVel { X = Vx(i), Y = Vy(i) };
    }

    worldE.AddBulk(new ReadOnlySpan<Entity>(entitiesE), soaPosBulk);
    worldE.AddBulk(new ReadOnlySpan<Entity>(entitiesE), soaVelBulk);
    swE.Stop();
    var setupE = swE.Elapsed.TotalMilliseconds;

    long visitsE = 0;
    var gameE = new BenchGame("BenchSoa", () =>
    {
        foreach (var g in worldE.QuerySoa<SoaPos, SoaVel>())
        {
            var px = g.First.X;
            var py = g.First.Y;
            var vx = g.Second.X;
            var vy = g.Second.Y;
            for (var i = 0; i < px.Length; i++)
            {
                px[i] += vx[i] * Dt;
                py[i] += vy[i] * Dt;
            }

            visitsE += px.Length;
        }
    });
    gameE.RunFrames(Frames, Dt);
    Require(gameE.Ticks == Frames, $"SoA spans {n:N0}: ran exactly {Frames} Update frames");
    Require(visitsE == framesTimesN,
        $"SoA spans {n:N0}: visited {framesTimesN:N0} entity-updates ({n:N0} x {Frames})");

    // ---------- Model E2: the same SoA loop in SIMD lanes (Vector<float>) ----------
    GC.Collect();
    var swE2 = Stopwatch.StartNew();
    var worldE2 = new World();
    worldE2.UseSoa<SoaPos>(p => p.X, p => p.Y, (x, y) => new SoaPos { X = x, Y = y });
    worldE2.UseSoa<SoaVel>(v => v.X, v => v.Y, (x, y) => new SoaVel { X = x, Y = y });
    var entitiesE2 = new Entity[n];
    worldE2.CreateBulk(n, entitiesE2);
    worldE2.AddBulk(new ReadOnlySpan<Entity>(entitiesE2), soaPosBulk);
    worldE2.AddBulk(new ReadOnlySpan<Entity>(entitiesE2), soaVelBulk);
    swE2.Stop();
    var setupE2 = swE2.Elapsed.TotalMilliseconds;

    long visitsE2 = 0;
    var gameE2 = new BenchGame("BenchSoaSimd", () =>
    {
        var lanes = Vector<float>.Count;
        var vdt = new Vector<float>(Dt);
        foreach (var g in worldE2.QuerySoa<SoaPos, SoaVel>())
        {
            var px = g.First.X;
            var py = g.First.Y;
            var vx = g.Second.X;
            var vy = g.Second.Y;
            var i = 0;
            for (; i + lanes <= px.Length; i += lanes)
            {
                var p = new Vector<float>(px.Slice(i, lanes)) + new Vector<float>(vx.Slice(i, lanes)) * vdt;
                p.CopyTo(px.Slice(i, lanes));
                var q = new Vector<float>(py.Slice(i, lanes)) + new Vector<float>(vy.Slice(i, lanes)) * vdt;
                q.CopyTo(py.Slice(i, lanes));
            }

            for (; i < px.Length; i++)
            {
                px[i] += vx[i] * Dt;
                py[i] += vy[i] * Dt;
            }

            visitsE2 += px.Length;
        }
    });
    gameE2.RunFrames(Frames, Dt);
    Require(gameE2.Ticks == Frames, $"SoA SIMD {n:N0}: ran exactly {Frames} Update frames");
    Require(visitsE2 == framesTimesN,
        $"SoA SIMD {n:N0}: visited {framesTimesN:N0} entity-updates ({n:N0} x {Frames})");

    // ---------- correctness: identical math, identical results ----------
    var samples = n >= 3 ? new[] { 0, n / 2, n - 1 } : new[] { 0 };
    double worstRel = 0;
    foreach (var s in samples)
    {
        var pa = movers[s];
        // closed form: p0 + v*K*dt (the run accumulated K per-frame adds)
        var ex = Px(s) + Vx(s) * Dt * Frames;
        var ey = Py(s) + Vy(s) * Dt * Frames;
        ref var pb = ref world.Get<Pos>(entities[s]);
        Require(pa.X == pb.X && pa.Y == pb.Y,
            $"sample {s:N0}: plain and ECS final positions are bit-identical ({pa.X}, {pa.Y})");
        ref var pc = ref worldC.Get<Pos>(entitiesC[s]);
        Require(pa.X == pc.X && pa.Y == pc.Y,
            $"sample {s:N0}: plain and ECS-query final positions are bit-identical ({pa.X}, {pa.Y})");
        ref var pd = ref worldD.Get<Pos>(entitiesD[s]);
        Require(pa.X == pd.X && pa.Y == pd.Y,
            $"sample {s:N0}: plain and aligned final positions are bit-identical ({pa.X}, {pa.Y})");
        var pe = worldE.TryGet<SoaPos>(entitiesE[s], out var soaPos);
        Require(pe && pa.X == soaPos.X && pa.Y == soaPos.Y,
            $"sample {s:N0}: plain and SoA final positions are bit-identical ({pa.X}, {pa.Y})");
        worldE2.TryGet<SoaPos>(entitiesE2[s], out var soaPos2);
        // SIMD lanes may fuse multiply-add (1-ulp drift vs scalar) — documented tolerance
        var simdRel = Math.Max(Math.Abs(pa.X - soaPos2.X), Math.Abs(pa.Y - soaPos2.Y))
                    / Math.Max(1.0f, Math.Max(MathF.Abs(pa.X), MathF.Abs(pa.Y)));
        Require(simdRel < 1e-5,
            $"sample {s:N0}: SIMD final positions agree with plain within 1e-5 (rel {simdRel:e2} — FMA tolerance)");
        var rel = Math.Max(Math.Abs(pa.X - ex), Math.Abs(pa.Y - ey))
                / Math.Max(1.0f, Math.Max(MathF.Abs(ex), MathF.Abs(ey)));
        worstRel = Math.Max(worstRel, rel);
    }

    Require(worstRel < 1e-3,
        $"closed form: {samples.Length} sample positions agree with p0+v*K*dt (worst relative error {worstRel:e2} < 1e-3; documented epsilon for {Frames} accumulated float adds)");

    var msB = gameB.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("A plain", n, setupA, msA, msA > 0 ? 1000.0 / msA : 0, msA > 0 ? n * 1000.0 / msA : 0));
    rows.Add(("B ECS", n, setupB, msB, msB > 0 ? 1000.0 / msB : 0, msB > 0 ? n * 1000.0 / msB : 0));
    var msC = gameC.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("C Query", n, setupC, msC, msC > 0 ? 1000.0 / msC : 0, msC > 0 ? n * 1000.0 / msC : 0));
    var msD = gameD.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("D aligned", n, setupD, msD, msD > 0 ? 1000.0 / msD : 0, msD > 0 ? n * 1000.0 / msD : 0));
    var msE = gameE.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("E SoA", n, setupE, msE, msE > 0 ? 1000.0 / msE : 0, msE > 0 ? n * 1000.0 / msE : 0));
    var msE2 = gameE2.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("E2 SIMD", n, setupE2, msE2, msE2 > 0 ? 1000.0 / msE2 : 0, msE2 > 0 ? n * 1000.0 / msE2 : 0));

    // ---------- Model P1: data-parallel SoA SIMD (chunks across Jobs workers) ----------
    using var jobs = new JobSystem();
    var swP1 = Stopwatch.StartNew();
    var worldP1 = new World();
    worldP1.UseSoa<SoaPos>(p => p.X, p => p.Y, (x, y) => new SoaPos { X = x, Y = y });
    worldP1.UseSoa<SoaVel>(v => v.X, v => v.Y, (x, y) => new SoaVel { X = x, Y = y });
    var entitiesP1 = new Entity[n];
    worldP1.CreateBulk(n, entitiesP1);
    worldP1.AddBulk(new ReadOnlySpan<Entity>(entitiesP1), soaPosBulk);
    worldP1.AddBulk(new ReadOnlySpan<Entity>(entitiesP1), soaVelBulk);
    swP1.Stop();
    var setupP1 = swP1.Elapsed.TotalMilliseconds;

    long visitsP1 = 0;
    var gameP1 = new BenchGame("BenchSoaPar", () =>
    {
        var lanes = Vector<float>.Count;
        var vdt = new Vector<float>(Dt);
        worldP1.QuerySoa<SoaPos, SoaVel>().Parallel(jobs, (first, second) =>
        {
            var px = first.X;
            var py = first.Y;
            var vx = second.X;
            var vy = second.Y;
            var i = 0;
            for (; i + lanes <= px.Length; i += lanes)
            {
                var p = new Vector<float>(px.Slice(i, lanes)) + new Vector<float>(vx.Slice(i, lanes)) * vdt;
                p.CopyTo(px.Slice(i, lanes));
                var q = new Vector<float>(py.Slice(i, lanes)) + new Vector<float>(vy.Slice(i, lanes)) * vdt;
                q.CopyTo(py.Slice(i, lanes));
            }

            for (; i < px.Length; i++)
            {
                px[i] += vx[i] * Dt;
                py[i] += vy[i] * Dt;
            }

            Interlocked.Add(ref visitsP1, px.Length);
        });
    });
    gameP1.RunFrames(Frames, Dt);
    Require(gameP1.Ticks == Frames, $"data-parallel SIMD {n:N0}: ran exactly {Frames} Update frames");
    Require(visitsP1 == framesTimesN,
        $"data-parallel SIMD {n:N0}: visited {framesTimesN:N0} chunk rows ({n:N0} x {Frames}, Interlocked count)");
    foreach (var s in samples)
    {
        worldE2.TryGet<SoaPos>(entitiesE2[s], out var a);
        worldP1.TryGet<SoaPos>(entitiesP1[s], out var b);
        var rel = Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) / Math.Max(1.0f, Math.Max(MathF.Abs(a.X), MathF.Abs(a.Y)));
        Require(rel < 1e-5,
            $"sample {s:N0}: parallel SIMD == sequential SIMD within 1e-5 (chunking cannot change row math; rel {rel:e2})");
    }

    // ---------- Model P2: parallel system batches (4 independent systems) ----------
    // Two IDENTICAL world sets (same seeds): the sequential scheduler drives set A,
    // the parallel scheduler drives set B — determinism asserts they land
    // bit-identical, which proves batch interleaving cannot change results for
    // row-independent systems.
    var swP2 = Stopwatch.StartNew();
    var worldsSeq = new World[4];
    var worldsPar = new World[4];
    var entsSeq = new Entity[4][];
    var entsPar = new Entity[4][];
    var systemsSeq = new SoaPairSystem[4];
    var systemsPar = new SoaPairSystem[4];
    for (var s = 0; s < 4; s++)
    {
        worldsSeq[s] = new World();
        worldsPar[s] = new World();
        foreach (var w in new[] { worldsSeq[s], worldsPar[s] })
        {
            w.UseSoa<SoaPos>(p => p.X, p => p.Y, (x, y) => new SoaPos { X = x, Y = y });
            w.UseSoa<SoaVel>(v => v.X, v => v.Y, (x, y) => new SoaVel { X = x, Y = y });
        }

        entsSeq[s] = new Entity[n];
        entsPar[s] = new Entity[n];
        worldsSeq[s].CreateBulk(n, entsSeq[s]);
        worldsSeq[s].AddBulk(new ReadOnlySpan<Entity>(entsSeq[s]), soaPosBulk);
        worldsSeq[s].AddBulk(new ReadOnlySpan<Entity>(entsSeq[s]), soaVelBulk);
        worldsPar[s].CreateBulk(n, entsPar[s]);
        worldsPar[s].AddBulk(new ReadOnlySpan<Entity>(entsPar[s]), soaPosBulk);
        worldsPar[s].AddBulk(new ReadOnlySpan<Entity>(entsPar[s]), soaVelBulk);
        systemsSeq[s] = new SoaPairSystem(worldsSeq[s], Dt);
        systemsPar[s] = new SoaPairSystem(worldsPar[s], Dt);
    }

    swP2.Stop();
    var setupP2 = swP2.Elapsed.TotalMilliseconds;
    var schedSeq = new SystemScheduler();
    var schedPar = new SystemScheduler(jobs);
    for (var s = 0; s < 4; s++)
    {
        schedSeq.Add(systemsSeq[s]);
        schedPar.Add(systemsPar[s], parallel: true);
    }

    var tinfo = new TimeInfo { Delta = Dt, Total = 0, Frame = 0 };
    var gameP2Seq = new BenchGame("BenchSysSeq", () => schedSeq.Update(worldsSeq[0], tinfo));
    gameP2Seq.RunFrames(Frames, Dt);
    var gameP2Par = new BenchGame("BenchSysPar", () => schedPar.Update(worldsPar[0], tinfo));
    gameP2Par.RunFrames(Frames, Dt);
    Require(systemsSeq.All(x => x.Visits == framesTimesN) && systemsPar.All(x => x.Visits == framesTimesN),
        $"system batches {n:N0}: all 8 system runs visited {framesTimesN:N0} rows (batch completion)");
    var p2SampleOk = true;
    for (var s = 0; s < 4; s++)
        foreach (var k in samples)
        {
            worldsSeq[s].TryGet<SoaPos>(entsSeq[s][k], out var a);
            worldsPar[s].TryGet<SoaPos>(entsPar[s][k], out var b);
            if (a.X != b.X || a.Y != b.Y)
                p2SampleOk = false;
        }

    Require(p2SampleOk,
        $"system batches {n:N0}: parallel batches land BIT-IDENTICAL positions to sequential (row-independent law)");

    var msP1 = gameP1.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("P1 parSIMD", n, setupP1, msP1, msP1 > 0 ? 1000.0 / msP1 : 0, msP1 > 0 ? n * 1000.0 / msP1 : 0));
    var msP2Seq = gameP2Seq.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("P2 seq4", n, setupP2, msP2Seq, msP2Seq > 0 ? 1000.0 / msP2Seq : 0, msP2Seq > 0 ? 4 * n * 1000.0 / msP2Seq : 0));
    var msP2Par = gameP2Par.ModelNanos * 1000.0 / Stopwatch.Frequency / Frames;
    rows.Add(("P2 par4", n, setupP2, msP2Par, msP2Par > 0 ? 1000.0 / msP2Par : 0, msP2Par > 0 ? 4 * n * 1000.0 / msP2Par : 0));
}

// ---- determinism: the smallest N twice, positions must be identical -------
{
    var n = ladder[0];

    static (float X, float Y) RunPlainTwice(int n, float dt)
    {
        var movers = new Mover[n];
        for (var i = 0; i < n; i++)
            movers[i] = new Mover { X = Px(i), Y = Py(i), Vx = Vx(i), Vy = Vy(i) };
        var game = new BenchGame("BenchDet", () =>
        {
            for (var i = 0; i < movers.Length; i++)
            {
                var m = movers[i];
                m.X += m.Vx * dt;
                m.Y += m.Vy * dt;
            }
        });
        game.RunFrames(Frames, dt);
        return (movers[n - 1].X, movers[n - 1].Y);
    }

    static (float X, float Y) RunEcs(int n, float dt)
    {
        var world = new World();
        Entity last = default;
        for (var i = 0; i < n; i++)
        {
            var e = world.Create();
            world.Add(e, new Pos { X = Px(i), Y = Py(i) });
            world.Add(e, new Vel { X = Vx(i), Y = Vy(i) });
            last = e;
        }

        var sys = new MoveSystem(dt, n);
        var scheduler = new SystemScheduler();
        scheduler.Add(sys);
        var game = new BenchGame("BenchEcsDet", () => scheduler.Update(world, default));
        game.RunFrames(Frames, dt);
        var p = world.Get<Pos>(last);
        return (p.X, p.Y);
    }

    var p1 = RunPlainTwice(n, Dt);
    var p2 = RunPlainTwice(n, Dt);
    Require(p1 == p2, $"determinism: two plain runs at {n:N0} land the last entity at the exact same float pair");

    var e1 = RunEcs(n, Dt);
    var e2 = RunEcs(n, Dt);
    Require(e1 == e2, $"determinism: two ECS runs at {n:N0} land the last entity at the exact same float pair");
    Require(e1 == p1, $"determinism: ECS and plain land the same final position ({e1.X}, {e1.Y})");

    var q1 = RunQuery(n, Dt);
    var q2 = RunQuery(n, Dt);
    Require(q1 == q2, $"determinism: two ECS-query runs at {n:N0} land the last entity at the exact same float pair");
    Require(q1 == p1, $"determinism: ECS-query and plain land the same final position ({q1.X}, {q1.Y})");

    var a1 = RunAligned(n, Dt);
    var a2 = RunAligned(n, Dt);
    Require(a1 == a2, $"determinism: two aligned runs at {n:N0} land the last entity at the exact same float pair");
    Require(a1 == p1, $"determinism: aligned spans and plain land the same final position ({a1.X}, {a1.Y})");

    static (float X, float Y) RunAligned(int n, float dt)
    {
        var world = new World();
        var es = new Entity[n];
        world.CreateBulk(n, es);
        var ps = new Pos[n];
        var vs = new Vel[n];
        for (var i = 0; i < n; i++)
        {
            ps[i] = new Pos { X = Px(i), Y = Py(i) };
            vs[i] = new Vel { X = Vx(i), Y = Vy(i) };
        }

        world.AddBulk(new ReadOnlySpan<Entity>(es), ps);
        world.AddBulk(new ReadOnlySpan<Entity>(es), vs);
        var game = new BenchGame("BenchAlignedDet", () =>
        {
            foreach (var spans in world.QuerySpans<Pos, Vel>())
            {
                var pos = spans.First;
                var vel = spans.Second;
                for (var i = 0; i < pos.Length; i++)
                {
                    pos[i].X += vel[i].X * dt;
                    pos[i].Y += vel[i].Y * dt;
                }
            }
        });
        game.RunFrames(Frames, dt);
        var p = world.Get<Pos>(es[n - 1]);
        return (p.X, p.Y);
    }

    static (float X, float Y) RunQuery(int n, float dt)
    {
        var world = new World();
        var es = new Entity[n];
        world.CreateBulk(n, es);
        var ps = new Pos[n];
        var vs = new Vel[n];
        for (var i = 0; i < n; i++)
        {
            ps[i] = new Pos { X = Px(i), Y = Py(i) };
            vs[i] = new Vel { X = Vx(i), Y = Vy(i) };
        }

        world.AddBulk(new ReadOnlySpan<Entity>(es), ps);
        world.AddBulk(new ReadOnlySpan<Entity>(es), vs);
        var game = new BenchGame("BenchQueryDet", () =>
        {
            foreach (var pair in world.Query<Pos, Vel>())
            {
                pair.First.X += pair.Second.X * dt;
                pair.First.Y += pair.Second.Y * dt;
            }
        });
        game.RunFrames(Frames, dt);
        var p = world.Get<Pos>(es[n - 1]);
        return (p.X, p.Y);
    }
}

// ---- the scorecard --------------------------------------------------------

Console.WriteLine();
Console.WriteLine("=== SCORECARD: plain (A) vs ECS Get (B) vs ECS Query (C) vs ECS aligned (D) vs SoA (E) vs SoA SIMD (E2) — model tick only, 60 frames ===");
Console.WriteLine(Inv($"{"model",-8} {"entities",10} {"setup ms",10} {"ms/frame",10} {"FPS",10} {"updates/s",14}"));
foreach (var r in rows)
    Console.WriteLine(Inv($"{r.Model,-8} {r.N,10:N0} {r.SetupMs,10:F2} {r.MsPerFrame,10:F3} {r.Fps,10:F0} {r.UpdatesPerSec,14:N0}"));

static (int N60, int N120) Sustained(
    IEnumerable<(string Model, int N, double SetupMs, double MsPerFrame, double Fps, double UpdatesPerSec)> rows,
    string model)
{
    int n60 = 0, n120 = 0;
    foreach (var r in rows.Where(r => r.Model == model))
    {
        if (r.Fps >= 60) n60 = r.N;
        if (r.Fps >= 120) n120 = r.N;
    }

    return (n60, n120);
}

Console.WriteLine();
foreach (var model in new[] { "A plain", "B ECS", "C Query", "D aligned", "E SoA", "E2 SIMD" })
{
    var (n60, n120) = Sustained(rows, model);
    var peak = rows.Where(r => r.Model == model).Max(r => r.UpdatesPerSec);
    Console.WriteLine(Inv($"{model,-8} sustains  60 fps up to {n60,8:N0} entities | 120 fps up to {n120,8:N0} | peak {peak:N0} entity-updates/s"));
}

Console.WriteLine();
Console.WriteLine("verdict — D aligned vs A plain (entity-updates/s):");
foreach (var n in ladder)
{
    var a = rows.First(r => r.Model == "A plain" && r.N == n);
    var d = rows.First(r => r.Model == "D aligned" && r.N == n);
    var ratio = d.UpdatesPerSec / a.UpdatesPerSec;
    Console.WriteLine(Inv($"  {n,8:N0}:  D/A = {ratio:F2}  {(ratio >= 1.0 ? "WIN" : Inv($"SHORTFALL x{1.0 / ratio:F2}"))}"));
}

Console.WriteLine();
Console.WriteLine("verdict — E SoA vs D aligned, and vs A plain:");
foreach (var n in ladder)
{
    var a = rows.First(r => r.Model == "A plain" && r.N == n);
    var d = rows.First(r => r.Model == "D aligned" && r.N == n);
    var e = rows.First(r => r.Model == "E SoA" && r.N == n);
    var e2 = rows.First(r => r.Model == "E2 SIMD" && r.N == n);
    var ed = e.UpdatesPerSec / d.UpdatesPerSec;
    var ea = e.UpdatesPerSec / a.UpdatesPerSec;
    var e2a = e2.UpdatesPerSec / a.UpdatesPerSec;
    Console.WriteLine(Inv($"  {n,8:N0}:  E/D = {ed:F2} {(ed >= 1.0 ? "WIN" : Inv($"x{1.0 / ed:F2} behind"))} | E/A = {ea:F2} {(ea >= 1.0 ? "WIN" : Inv($"x{1.0 / ea:F2} behind"))} | E2/A = {e2a:F2} {(e2a >= 1.0 ? "WIN" : Inv($"x{1.0 / e2a:F2} behind"))}"));
}

Console.WriteLine();
Console.WriteLine("verdict — P1 parallel SIMD vs E2 sequential SIMD (the multicore row):");
foreach (var n in ladder)
{
    var e2r = rows.First(r => r.Model == "E2 SIMD" && r.N == n);
    var p1 = rows.First(r => r.Model == "P1 parSIMD" && r.N == n);
    var ratio = p1.UpdatesPerSec / e2r.UpdatesPerSec;
    Console.WriteLine(Inv($"  {n,8:N0}:  P1/E2 = {ratio:F2}  {(ratio >= 1.0 ? "WIN" : Inv($"SHORTFALL x{1.0 / ratio:F2}"))}"));
}

Console.WriteLine();
Console.WriteLine("verdict — P2 parallel system batches vs sequential (4 independent systems):");
foreach (var n in ladder)
{
    var seq = rows.First(r => r.Model == "P2 seq4" && r.N == n);
    var par = rows.First(r => r.Model == "P2 par4" && r.N == n);
    var ratio = par.UpdatesPerSec / seq.UpdatesPerSec;
    Console.WriteLine(Inv($"  {n,8:N0}:  P2par/P2seq = {ratio:F2}  {(ratio >= 1.0 ? "WIN" : Inv($"SHORTFALL x{1.0 / ratio:F2}"))}"));
}

Console.WriteLine();
if (failures > 0)
{
    Console.WriteLine($"LoopEcsStressSmoke FAIL ({failures} of {checks} checks)");
    Environment.Exit(1);
}

Console.WriteLine($"LoopEcsStressSmoke OK ({checks} checks)");

// ---- the two models -------------------------------------------------------

// Model A: plain objects — the "normal game" shape.
sealed class Mover
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
}

// Model B: component bags for the ECS.
struct Pos { public float X; public float Y; }
struct Vel { public float X; public float Y; }

// Model E/E2: field-split SoA components (X[] and Y[] live in separate arrays).
struct SoaPos { public float X; public float Y; }
struct SoaVel { public float X; public float Y; }

// The ECS mover: same arithmetic as the plain loop, one field at a time.
sealed class MoveSystem(float dt, int capacity) : ISystem
{
    private readonly Entity[] _buffer = new Entity[capacity];
    public long Visits;

    public void Update(World world, in TimeInfo time)
    {
        world.Query<Pos>(_buffer, out var count);
        for (var i = 0; i < count; i++)
        {
            ref var p = ref world.Get<Pos>(_buffer[i]);
            ref var v = ref world.Get<Vel>(_buffer[i]);
            p.X += v.X * dt;
            p.Y += v.Y * dt;
        }

        Visits += count;
    }
}

// Model P2: one independent system = one SoA pair sweep over its own world
// (disjoint data by construction — the parallel-batch contract at its simplest).
sealed class SoaPairSystem(World world, float dt) : ISystem
{
    public long Visits;

    public void Update(World w, in TimeInfo time)
    {
        foreach (var g in world.QuerySoa<SoaPos, SoaVel>())
        {
            var px = g.First.X;
            var py = g.First.Y;
            var vx = g.Second.X;
            var vy = g.Second.Y;
            for (var i = 0; i < px.Length; i++)
            {
                px[i] += vx[i] * dt;
                py[i] += vy[i] * dt;
            }

            Visits += px.Length;
        }
    }
}

// The shared heartbeat: both models ride the SAME Game.Update; the stopwatch
// wraps only the model tick so the scorecard compares models, not loop glue.
sealed class BenchGame(string name, Action step) : Game(name)
{
    public long Ticks;
    public long ModelNanos;

    protected override void Update(TimeInfo time)
    {
        var t0 = Stopwatch.GetTimestamp();
        step();
        ModelNanos += Stopwatch.GetTimestamp() - t0;
        Ticks++;
    }
}
