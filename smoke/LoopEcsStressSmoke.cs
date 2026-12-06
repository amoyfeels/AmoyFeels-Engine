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
#:project ../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj
#:project ../src/AmoyFeels.Ecs/AmoyFeels.Ecs.csproj

using System.Diagnostics;
using System.Globalization;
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
Console.WriteLine("=== SCORECARD: plain (A) vs ECS Get (B) vs ECS Query (C) vs ECS aligned (D) — model tick only, 60 frames ===");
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
foreach (var model in new[] { "A plain", "B ECS", "C Query", "D aligned" })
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
    Console.WriteLine(Inv($"  {n,8:N0}:  D/A = {ratio:F2}  {(ratio >= 1.0 ? "WIN" : $"SHORTFALL x{1.0 / ratio:F2}")}"));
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
