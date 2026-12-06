/*
 * TweenSmoke
 *
 * Headless smoke test for AmoyFeels.Tween: the easings.net curve set (spot-checked
 * against reference values recomputed at double precision from the published formulas),
 * tween lifecycle semantics, TweenManager, and TweenMath. Fully deterministic — all
 * time is passed in explicitly, no wall clock.
 *
 * NOTE ON REFERENCE VALUES: the values below were recomputed from the easings.net
 * formulas at double precision. Two illustrative values circulated in planning
 * (OutBack(0.5) ≈ 1.009, OutElastic(0.25) ≈ 1.106) do NOT match the published formulas;
 * the verified values are OutBack(0.5) ≈ 1.0876975 and OutElastic(0.25) ≈ 0.9116117,
 * and those are what this smoke asserts.
 */
#:project ../src/AmoyFeels.Tween/AmoyFeels.Tween.csproj

using AmoyFeels.Tween;
using AmoyFeels.Numerics;

var failures = 0;

void Check(bool ok, string label)
{
    Console.WriteLine($"{(ok ? "check: PASS" : "check: FAIL")} — {label}");
    if (!ok)
        failures++;
}

static bool Near(float a, float b, float eps = 1e-4f) => MathF.Abs(a - b) <= eps;

static bool Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
        return false;
    }
    catch (T)
    {
        return true;
    }
}

// ---- (1) Curve spot-checks against double-precision reference values ----
// (kind, t, expected)
var spots = new (EaseKind Kind, float T, float Expected)[]
{
    (EaseKind.Linear, 0.37f, 0.37f),
    (EaseKind.InSine, 0.5f, 0.29289322f),
    (EaseKind.OutSine, 0.5f, 0.70710678f),
    (EaseKind.InQuad, 0.5f, 0.25f),
    (EaseKind.OutQuad, 0.5f, 0.75f),
    (EaseKind.InOutQuad, 0.25f, 0.125f),
    (EaseKind.InCubic, 0.5f, 0.125f),
    (EaseKind.InOutCubic, 0.25f, 0.0625f),
    (EaseKind.InQuart, 0.5f, 0.0625f),
    (EaseKind.OutQuart, 0.5f, 0.9375f),
    (EaseKind.InQuint, 0.5f, 0.03125f),
    (EaseKind.InOutQuint, 0.5f, 0.5f),
    (EaseKind.InExpo, 0.25f, 0.0055242717f),
    (EaseKind.OutExpo, 0.25f, 0.82322330f),
    (EaseKind.InOutExpo, 0.25f, 0.015625f),
    (EaseKind.InCirc, 0.5f, 0.13397460f),
    (EaseKind.OutCirc, 0.5f, 0.86602540f),
    (EaseKind.InOutCirc, 0.25f, 0.06698730f),
    (EaseKind.InBack, 0.5f, -0.0876975f),
    (EaseKind.OutBack, 0.5f, 1.0876975f),
    (EaseKind.InOutBack, 0.25f, -0.09968184f),
    (EaseKind.InElastic, 0.25f, -0.0055242717f),
    (EaseKind.OutElastic, 0.25f, 0.91161165f),
    (EaseKind.InOutElastic, 0.25f, 0.0040440476f),
    (EaseKind.InBounce, 0.25f, 0.02734375f),
    (EaseKind.OutBounce, 0.5f, 0.765625f),
    (EaseKind.InOutBounce, 0.5f, 0.5f),
};
foreach (var (kind, t, expected) in spots)
    Check(Near(Ease.Evaluate(kind, t), expected), $"{kind}({t}) ≈ {expected}");

// Linear identity at three points.
Check(Near(Ease.Evaluate(EaseKind.Linear, 0.1f), 0.1f) &&
      Near(Ease.Evaluate(EaseKind.Linear, 0.5f), 0.5f) &&
      Near(Ease.Evaluate(EaseKind.Linear, 0.9f), 0.9f), "Linear is the identity");

// Endpoints exact + clamping, for EVERY kind (explicit list — zero reflection).
var allKinds = new[]
{
    EaseKind.Linear, EaseKind.InSine, EaseKind.OutSine, EaseKind.InOutSine,
    EaseKind.InQuad, EaseKind.OutQuad, EaseKind.InOutQuad,
    EaseKind.InCubic, EaseKind.OutCubic, EaseKind.InOutCubic,
    EaseKind.InQuart, EaseKind.OutQuart, EaseKind.InOutQuart,
    EaseKind.InQuint, EaseKind.OutQuint, EaseKind.InOutQuint,
    EaseKind.InExpo, EaseKind.OutExpo, EaseKind.InOutExpo,
    EaseKind.InCirc, EaseKind.OutCirc, EaseKind.InOutCirc,
    EaseKind.InBack, EaseKind.OutBack, EaseKind.InOutBack,
    EaseKind.InElastic, EaseKind.OutElastic, EaseKind.InOutElastic,
    EaseKind.InBounce, EaseKind.OutBounce, EaseKind.InOutBounce,
};
var endpointsExact = true;
var clampOk = true;
foreach (var kind in allKinds)
{
    endpointsExact &= Ease.Evaluate(kind, 0f) == 0f && Ease.Evaluate(kind, 1f) == 1f;
    clampOk &= Ease.Evaluate(kind, -0.5f) == Ease.Evaluate(kind, 0f) &&
               Ease.Evaluate(kind, 1.5f) == Ease.Evaluate(kind, 1f);
}
Check(allKinds.Length == 31, "curve set = 31 kinds (Linear + 30 easings.net curves)");
Check(endpointsExact, "every kind: f(0) == 0 and f(1) == 1 exactly");
Check(clampOk, "every kind: t clamped to [0,1]");

// Overshoot is intentional for Back/Elastic.
Check(Ease.Evaluate(EaseKind.OutBack, 0.5f) > 1f && Ease.Evaluate(EaseKind.InBack, 0.5f) < 0f,
    "Back overshoots by design (OutBack(0.5) > 1, InBack(0.5) < 0)");

// ---- (2) Tween lifecycle: 0 → 10 over 1s, OutCubic ----
var value = 0f;
var completes = 0;
var tween = new Tween(v => value = v, 0f, 10f, 1f, EaseKind.OutCubic);
tween.OnComplete += () => completes++;

Check(tween.Update(0.25f), "Update(0.25) still alive");
Check(Near(value, 5.78125f), $"value at t=0.25 is 10·OutCubic(0.25) = 5.78125 (got {value})");
Check(Near(tween.NormalizedTime, 0.25f), "NormalizedTime = 0.25");

Check(tween.Update(0.25f), "Update(0.25) still alive");
Check(Near(value, 8.75f), $"value at t=0.5 is 10·OutCubic(0.5) = 8.75 (got {value})");

Check(!tween.Update(0.5f), "Update(0.5) completes → returns false");
Check(value == 10f, "completion sets the EXACT target value (no overshoot)");
Check(completes == 1, "OnComplete fired exactly once");
Check(!tween.IsAlive && tween.Completed, "IsAlive false, Completed true");
Check(tween.Elapsed == 1f && tween.NormalizedTime == 1f, "Elapsed clamped to duration, NormalizedTime = 1");

Check(!tween.Update(0.1f), "Update after complete returns false");
Check(completes == 1 && value == 10f, "no double completion, value stable");

// ---- (3) Huge delta completes immediately with exact target ----
var huge = 0f;
var hugeTween = new Tween(v => huge = v, 0f, 5f, 1f);
Check(!hugeTween.Update(999f), "huge delta → completes in one update");
Check(huge == 5f && hugeTween.Elapsed == 1f, "huge delta: target exact, Elapsed clamped");

// ---- (4) Cancel / Complete semantics ----
var cancelledValue = 0f;
var cancelledDone = 0;
var cancelled = new Tween(v => cancelledValue = v, 0f, 10f, 1f);
cancelled.OnComplete += () => cancelledDone++;
cancelled.Update(0.5f);
cancelled.Cancel();
Check(!cancelled.Update(1f) && cancelledDone == 0 && !cancelled.Completed,
    "Cancel: no OnComplete, Update returns false after");
Check(Near(cancelledValue, 5f), "Cancel keeps the last-set value (linear 0→10 at t=0.5 = 5)");

var completedDone = 0;
var jumped = new Tween(v => value = v, 3f, 7f, 1f);
jumped.OnComplete += () => completedDone++;
jumped.Complete();
Check(value == 7f && completedDone == 1 && jumped.Completed, "Complete(): exact target, OnComplete once");
jumped.Complete();
Check(completedDone == 1, "Complete() again does not re-fire");

var instant = new Tween(v => value = v, 0f, 7f, 0f);
Check(!instant.Update(0f) && value == 7f, "zero-duration tween completes on first Update");

Check(Throws<ArgumentOutOfRangeException>(() => new Tween(_ => { }, 0f, 1f, -1f)),
    "negative duration throws ArgumentOutOfRangeException");

var negativeDelta = new Tween(v => value = v, 0f, 10f, 1f);
Check(negativeDelta.Update(-5f) && negativeDelta.Elapsed == 0f,
    "negative delta treated as 0 (no backward time)");

// ---- (5) TweenManager ----
var manager = new TweenManager();
var aValue = 0f;
var bValue = 0f;
var cValue = 0f;
var cDone = 0;
manager.Add(v => aValue = v, 0f, 1f, 1f);
manager.Add(v => bValue = v, 0f, 1f, 1f, EaseKind.OutQuad);
var tracked = manager.Add(new Tween(v => cValue = v, 0f, 1f, 1f));
tracked.OnComplete += () => cDone++;

Check(manager.Update(0.5f) == 0 && manager.AliveCount == 3, "manager: 3 alive after half a second");
Check(manager.Update(0.5f) == 3 && manager.AliveCount == 0, "manager: 3 completed in one frame");
Check(cDone == 1 && aValue == 1f && bValue == 1f && cValue == 1f, "manager: all hit targets, OnComplete fired");

manager.Add(v => { }, 0f, 1f, 1f);
manager.Add(v => { }, 0f, 1f, 1f);
manager.KillAll();
Check(manager.AliveCount == 0, "KillAll empties without completions");
Check(manager.Update(1f) == 0, "Update on empty manager returns 0");

// ---- (6) TweenMath ----
Check(Near(TweenMath.Lerp(0f, 10f, 0.25f), 2.5f), "Lerp(float)");
var l2 = TweenMath.Lerp(new float2(0f, 0f), new float2(2f, 4f), 0.5f);
Check(l2.X == 1f && l2.Y == 2f, "Lerp(float2)");
var l3 = TweenMath.Lerp(new float3(0f, 0f, 0f), new float3(1f, 2f, 3f), 0.25f);
Check(l3.X == 0.25f && l3.Y == 0.5f && l3.Z == 0.75f, "Lerp(float3)");
var l4 = TweenMath.Lerp(new float4(0f, 0f, 0f, 0f), new float4(1f, 1f, 1f, 1f), 0.1f);
Check(Near(l4.X, 0.1f) && Near(l4.W, 0.1f), "Lerp(float4)");
Check(Near(TweenMath.Remap(5f, 0f, 10f, 0f, 100f), 50f), "Remap(5) in [0,10] → [0,100] = 50");
Check(Near(TweenMath.Remap(15f, 0f, 10f, 0f, 100f), 150f), "Remap extrapolates beyond the input range");
Check(Near(TweenMath.Remap(-5f, 0f, 10f, 0f, 100f), -50f), "Remap extrapolates below the input range");
Check(Throws<ArgumentException>(() => TweenMath.Remap(1f, 2f, 2f, 0f, 1f)), "Remap throws on a degenerate input range");

Console.WriteLine(failures == 0 ? "TweenSmoke OK" : $"TweenSmoke FAILED ({failures} checks)");
return failures == 0 ? 0 : 1;
