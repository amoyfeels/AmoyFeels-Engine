/*
 * LoopEcsSmoke
 *
 * The loop × ECS composition law: the SystemScheduler is not a second loop —
 * it rides INSIDE Game.Update / Game.FixedUpdate. Pins: systems run strictly
 * inside their verbs (fixed-systems inside FixedUpdate, frame-systems inside
 * Update, both before Draw), fixed-step counts and the spiral cap THROUGH the
 * scheduler, the paused-clock zeroing seen by systems, and entity lifetime
 * across RunFrames. Prints "LoopEcsSmoke OK (N checks)".
 */
#:project ../../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj
#:project ../../src/AmoyFeels.Ecs/AmoyFeels.Ecs.csproj

using AmoyFeels;

var failures = 0;
var checks = 0;
void Require(bool ok, string what)
{
    checks++;
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok) failures++;
}

static bool Near(float a, float b) => MathF.Abs(a - b) < 1e-6f;


// ---- 1) COMPOSITION ORDER + COUNTS: RunFrames(3, 1/30) at 60 Hz fixed ----
{
    var game = new EcsProbeGame();
    game.RunFrames(3, 1f / 30f);

    // The composition law in one sequence: each fixed step's system runs INSIDE
    // FixedUpdate, the frame system runs INSIDE Update, both strictly before Draw.
    var expected = new List<string>();
    for (var f = 0; f < 3; f++)
        expected.AddRange(["fixed", "fixed-system", "fixed", "fixed-system",
                           "update", "update-system", "draw"]);
    Require(game.Calls.SequenceEqual(expected),
        "systems ride inside their verbs: fixed,fixed-system ×2,update,update-system,draw per frame");

    Require(game.FrameTicks == 3, "frame scheduler: 3 system calls over 3 frames (1 per Update)");
    Require(game.FixedTicks == 6, "fixed scheduler: 6 system calls (2 steps/frame at 30fps x 60Hz)");
    Require(game.UpdateDeltas.Count == 3 && game.UpdateDeltas.All(d => Near(d, 1f / 30f)),
        "frame system sees the synthetic frame Delta every frame");
    Require(game.StepDeltas.Count == 6 && game.StepDeltas.All(d => Near(d, 1f / 60f)),
        "fixed system sees the fixed step (1/60) on every call");

    // the world lives inside the loop's lifetime: an Initialize-time entity
    // accumulated exactly the system ticks across all frames (3 + 6 = 9)
    Require(game.TryTally(out var tally) && tally == 9,
        "entity created in Initialize survives RunFrames and counts every system tick (9)");
}

// ---- 2) SPIRAL CAP THROUGH THE ECS: a 2s stall runs exactly MaxStepsPerTick ----
{
    var game = new EcsProbeGame();
    game.RunFrames(1, 2.0f);   // clock clamps to MaxDelta 0.25 -> 15 pending steps
    Require(game.FixedTicks == 8,
        "spiral-of-death cap: a 2s stall runs exactly 8 fixed system calls (MaxStepsPerTick)");
    Require(game.StepDeltas.Count == 8 && game.StepDeltas.All(d => Near(d, 1f / 60f)),
        "capped steps are still full fixed steps (1/60 each)");
}

// ---- 3) PAUSE THROUGH THE ECS: zeroed deltas, zeroed steps, Draw lives ----
{
    var game = new EcsProbeGame();
    game.RunFrames(1, 1f / 60f);
    game.PauseGameplay();
    var fixedBefore = game.FixedTicks;
    var tallyBefore = game.TryTally(out var t0) ? t0 : -1;

    game.RunFrames(2, 1f / 60f);
    Require(game.FixedTicks == fixedBefore,
        "paused clock: zero fixed steps (the fixed scheduler stays silent)");
    Require(game.UpdateDeltas.TakeLast(2).All(d => d == 0f),
        "paused clock: the frame system receives Delta == 0 (Update runs, zeroed)");
    Require(game.Calls.TakeLast(6).SequenceEqual(
            ["update", "update-system", "draw", "update", "update-system", "draw"]),
        "paused clock: Draw and Update keep running around the silent fixed scheduler");
    Require(game.TryTally(out var tally) && tally == tallyBefore + 2,
        "paused frames still tick the frame system (tally grows by 2, nothing by fixed)");
}

if (failures > 0)
{
    Console.WriteLine($"LoopEcsSmoke FAIL ({failures} of {checks} checks)");
    Environment.Exit(1);
}

Console.WriteLine($"LoopEcsSmoke OK ({checks} checks)");


// the instrumented game: a World + two schedulers living inside the one loop
sealed class EcsProbeGame : Game
{
    public readonly World World = new();
    public readonly SystemScheduler FrameScheduler = new();
    public readonly SystemScheduler FixedScheduler = new();
    public readonly List<string> Calls = [];
    public readonly List<float> UpdateDeltas = [];
    public readonly List<float> StepDeltas = [];
    public int FrameTicks => _frameSystem.Ticks;
    public int FixedTicks => _fixedSystem.Ticks;

    private readonly TickingSystem _frameSystem;
    private readonly TickingSystem _fixedSystem;

    public EcsProbeGame() : base("EcsProbe")
    {
        _frameSystem = new TickingSystem("update-system", Calls, UpdateDeltas);
        _fixedSystem = new TickingSystem("fixed-system", Calls, StepDeltas);
        FrameScheduler.Add(_frameSystem);
        FixedScheduler.Add(_fixedSystem);
    }

    protected override void Initialize()
    {
        var entity = World.Create();
        World.Add(entity, new Tally { Count = 0 });
        _entity = entity;
    }

    protected override void FixedUpdate(float step)
    {
        Calls.Add("fixed");
        FixedScheduler.Update(World, new TimeInfo { Delta = step, Total = 0, Frame = 0 });
    }

    protected override void Update(TimeInfo time)
    {
        Calls.Add("update");
        FrameScheduler.Update(World, time);
    }

    protected override void Draw() => Calls.Add("draw");

    public void PauseGameplay() => Gameplay.Paused = true;

    /// <summary>The entity's accumulated tick count, if it survived — the lifetime probe.</summary>
    public bool TryTally(out int count)
    {
        count = 0;
        if (_entity is not { } e || !World.IsAlive(e) || !World.Has<Tally>(e))
            return false;
        count = World.Get<Tally>(e).Count;
        return true;
    }

    private Entity? _entity;
}

/// <summary>One system, two lives: counts its calls, records its Delta, bumps the world tally.</summary>
sealed class TickingSystem(string name, List<string> calls, List<float> deltas) : ISystem
{
    public int Ticks { get; private set; }

    public void Update(World world, in TimeInfo time)
    {
        Ticks++;
        calls.Add(name);
        deltas.Add(time.Delta);
        Span<Entity> buffer = stackalloc Entity[16];
        world.Query<Tally>(buffer, out var count);
        for (var i = 0; i < count; i++)
            world.Get<Tally>(buffer[i]).Count++;
    }
}

/// <summary>Smoke-local component: the entity-side accumulator of system ticks.</summary>
struct Tally
{
    public int Count;
}
