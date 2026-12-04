/*
 * TimeSmoke
 *
 * Headless smoke test for AmoyFeels.Time: independent clocks (scale / pause / MaxDelta
 * clamp), the hit-stop recipe, and FixedStepAccumulator — everything driven with explicit
 * realDelta values, so no wall clock is involved and the run is deterministic.
 */
#:project ../src/AmoyFeels.Time/AmoyFeels.Time.csproj

using AmoyFeels.Time;

var failures = 0;

void Check(bool ok, string label)
{
    Console.WriteLine($"{(ok ? "check: PASS" : "check: FAIL")} — {label}");
    if (!ok)
        failures++;
}

static bool Near(float a, float b, float eps = 1e-3f) => MathF.Abs(a - b) <= eps;

// ---- (1) Independent clocks: scaled vs unscaled totals over 10 x 0.1s ticks ----
var time = new TimeSystem();
var gameplay = time.Create("gameplay", 0.5f);
var ui = time.Create("ui", 1.0f);

for (var i = 0; i < 10; i++)
    time.Tick(0.1f);

Check(Near(time.Real.Total, 1.0f), "real scaled total = 1.0 over 10x0.1s");
Check(Near(gameplay.Total, 0.5f), "gameplay scaled total = 0.5 (TimeScale 0.5)");
Check(Near(ui.Total, 1.0f), "ui scaled total = 1.0 (TimeScale 1.0)");
Check(Near(time.Real.TotalUnscaled, 1.0f) && Near(gameplay.TotalUnscaled, 1.0f) && Near(ui.TotalUnscaled, 1.0f),
    "unscaled totals all 1.0");
Check(time.Real.Frame == 10 && gameplay.Frame == 10 && ui.Frame == 10, "Frame = 10 on all clocks");

// ---- (2) Pause: Delta 0, Total frozen, Frame + TotalUnscaled advance, ui keeps running ----
gameplay.Paused = true;
var frozenTotal = gameplay.Total;
for (var i = 0; i < 5; i++)
    time.Tick(0.1f);

Check(gameplay.Delta == 0f, "paused clock: Delta == 0");
Check(Near(gameplay.Total, frozenTotal), "paused clock: Total frozen");
Check(Near(ui.Total, 1.5f), "ui clock keeps advancing during the gameplay pause");
Check(Near(gameplay.TotalUnscaled, 1.5f), "paused clock: TotalUnscaled still advances");
Check(gameplay.Frame == 15 && ui.Frame == 15, "Frame advances on every clock while paused");
gameplay.Paused = false;

// ---- (3) MaxDelta clamp: a 5s spike collapses to MaxDelta before scaling ----
var burst = time.Create("burst", 2f); // MaxDelta default 0.25
burst.Tick(5f);
Check(Near(burst.UnscaledDelta, 0.25f), "5s spike: UnscaledDelta clamped to MaxDelta 0.25");
Check(Near(burst.Delta, 0.5f), "5s spike: Delta == MaxDelta x TimeScale == 0.5");
Check(Near(burst.Total, 0.5f), "5s spike: Total only gains the clamped amount");

// ---- (4) Hit-stop recipe: freeze gameplay for 0.3s of REAL time, then restore ----
var stopUntil = time.Real.TotalUnscaled + 0.3f;
gameplay.TimeScale = 0f;
for (var i = 0; i < 10 && time.Real.TotalUnscaled < stopUntil; i++)
    time.Tick(0.1f);
gameplay.TimeScale = 0.5f;

Check(Near(gameplay.Total, frozenTotal), "hit-stop: gameplay Total unchanged through the freeze");
time.Tick(0.1f);
Check(Near(gameplay.Delta, 0.05f), "hit-stop: Delta resumes at TimeScale after restore");
Console.WriteLine($"hit-stop recipe: froze gameplay ~0.3s of real time (real total {time.Real.TotalUnscaled:F2}s), then resumed");

// ---- (5) FixedStepAccumulator: exact fit, then cap + dropped backlog ----
var physics = time.Create("physics", 1f);
var fixedStep = new FixedStepAccumulator(1f / 60f, 8);
var stepsRun = 0;

physics.Tick(0.05f);
var n = fixedStep.Advance(physics, _ => stepsRun++);
Check(n == stepsRun, $"step callback ran exactly N ({n}) times");
Check(Near(n + fixedStep.Alpha, 3.0f, 2e-3f), $"0.05s at 1/60 = N({n}) + Alpha({fixedStep.Alpha:F3}) == 3 steps worth");
Console.WriteLine($"fixed-step: 0.05s -> {n} step(s), Alpha {fixedStep.Alpha:F3}");

physics.MaxDelta = 10f; // let a big delta through the clamp for the cap test
physics.Tick(1.0f);
n = fixedStep.Advance(physics, _ => stepsRun++);
Check(n == 8, $"huge delta: steps capped at maxStepsPerTick (got {n})");
Check(fixedStep.Alpha >= 0f && fixedStep.Alpha < 1f, $"Alpha stays in 0..1 after the cap (got {fixedStep.Alpha:F3})");
Console.WriteLine($"fixed-step: 1.0s -> {n} step(s) (capped), Alpha {fixedStep.Alpha:F3}, excess dropped");

physics.Tick(1f / 60f);
n = fixedStep.Advance(physics, _ => stepsRun++);
Check(n <= 2, $"backlog was dropped: next tick runs ~1 step, not the lost 50+ (got {n})");
Console.WriteLine($"fixed-step: after the spike, 1/60s -> {n} step(s), Alpha {fixedStep.Alpha:F3}");

// ---- (6) Guard semantics: unpausable master, duplicate names, unknown lookup ----
var threw = false;
try { time.Real.Paused = true; }
catch (InvalidOperationException) { threw = true; }
Check(threw, "master 'real' clock refuses to pause (InvalidOperationException)");

threw = false;
try { time.Create("gameplay"); }
catch (ArgumentException) { threw = true; }
Check(threw, "duplicate clock name rejected (ArgumentException)");

threw = false;
try { time.Get("missing"); }
catch (ArgumentException) { threw = true; }
Check(threw, "Get(unknown name) rejected (ArgumentException)");

time.Tick(5f);
Check(Near(time.Real.Delta, 0.25f), "master 'real' clock clamps spikes to its MaxDelta too");

// ---- Result ----
if (failures == 0)
{
    Console.WriteLine("TimeSmoke OK");
    return 0;
}

Console.WriteLine($"TimeSmoke FAIL — {failures} check(s) failed");
return 1;
