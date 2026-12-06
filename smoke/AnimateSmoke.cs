/*
 * AnimateSmoke
 *
 * Headless smoke for AmoyFeels.Animate: sprite-sheet slicing (row-0-is-TOP UVs,
 * padding), clip timelines (loop / ping-pong / non-loop), frame-exact animator
 * timing (exact boundaries, huge deltas, speed multipliers, loop events), and
 * stable y-sorting. Everything is driven with explicit deltas — deterministic,
 * no wall clock, no GPU.
 */
#:project ../src/AmoyFeels.Animate/AmoyFeels.Animate.csproj

using AmoyFeels.Animate;
using AmoyFeels.Numerics;

var failures = 0;

void Check(bool ok, string label)
{
    Console.WriteLine($"{(ok ? "check: PASS" : "check: FAIL")} — {label}");
    if (!ok)
        failures++;
}

static bool Near(float a, float b, float eps = 1e-4f) => MathF.Abs(a - b) <= eps;

static bool Near2(float2 v, float x, float y, float eps = 1e-4f) =>
    Near(v.X, x, eps) && Near(v.Y, y, eps);

static AnimationFrame F(float duration) =>
    new() { UvMin = new float2(0, 0), UvMax = new float2(1, 1), Duration = duration };

// ---- (1) SpriteSheet slicing: 256x64 sheet, 32x32 frames, 8 frames (one full row) ----
var sheet = new SpriteSheet(256, 64, 32, 32, 8);
Check(sheet.FrameCount == 8, "sheet: 8 frames");
var f0 = sheet.Frame(0);
var f1 = sheet.Frame(1);
var f7 = sheet.Frame(7);
Check(Near2(f0.UvMin, 0f, 0f) && Near2(f0.UvMax, 0.125f, 0.5f),
    "frame 0 uv (0,0)-(0.125,0.5) — row 0 is TOP (v=0)");
Check(Near2(f1.UvMin, 0.125f, 0f) && Near2(f1.UvMax, 0.25f, 0.5f),
    "frame 1 uv (0.125,0)-(0.25,0.5) — row-major left to right");
Check(Near2(f7.UvMin, 0.875f, 0f) && Near2(f7.UvMax, 1f, 0.5f),
    "frame 7 uv (0.875,0)-(1,0.5)");
Console.WriteLine($"sheet: 8 frames, frame 1 uv ({f1.UvMin.X:F3},{f1.UvMin.Y:F3})-({f1.UvMax.X:F3},{f1.UvMax.Y:F3})");

// ---- (2) Padding: 70x34 sheet, 32x32 frames, 1px gaps -> 2 frames, step 33 ----
var padded = new SpriteSheet(70, 34, 32, 32, 2, 1);
var p1 = padded.Frame(1);
Check(Near(p1.UvMin.X, 33f / 70f) && Near(p1.UvMin.Y, 0f),
    "padding: frame 1 starts at px 33 (32 + 1 gap)");
Check(Near(p1.UvMax.X, 65f / 70f) && Near(p1.UvMax.Y, 32f / 34f),
    "padding: frame 1 ends at px 65 / 32 of 34 rows");

// ---- (3) Sheet validation ----
var threw = false;
try { _ = new SpriteSheet(256, 64, 32, 32, 64); }
catch (ArgumentException) { threw = true; }
Check(threw, "over-capacity frame count rejected (ArgumentException)");

threw = false;
try { _ = new SpriteSheet(0, 64, 32, 32, 1); }
catch (ArgumentOutOfRangeException) { threw = true; }
Check(threw, "zero sheet width rejected (ArgumentOutOfRangeException)");

// ---- (4) Animator: exact frame boundaries + loop wrap + OnLoop ----
var clip4 = new AnimationClip("walk", [F(0.1f), F(0.1f), F(0.1f), F(0.1f)]);
Check(Near(clip4.TotalDuration, 0.4f), "clip: 4 x 0.1s = 0.4s total");

var anim = new Animator();
var loopFires = 0;
anim.OnLoop += () => loopFires++;
anim.Play(clip4);
Check(anim.CurrentFrameIndex == 0 && anim.IsPlaying, "play: starts on frame 0");
anim.Update(0.05f);
Check(anim.CurrentFrameIndex == 0, "t=0.05 still frame 0");
anim.Update(0.05f);
Check(anim.CurrentFrameIndex == 1, "t=0.10 exact boundary -> frame 1 (half-open steps)");
anim.Update(0.1f);
Check(anim.CurrentFrameIndex == 2, "t=0.20 -> frame 2");
anim.Update(0.1f);
Check(anim.CurrentFrameIndex == 3, "t=0.30 -> frame 3");
anim.Update(0.1f);
Check(anim.CurrentFrameIndex == 0 && anim.LoopCount == 1 && loopFires == 1,
    "t=0.40 wraps -> frame 0, LoopCount 1, OnLoop fired once");

// ---- (5) Non-looping clip: ends on last frame, clamps, Finished ----
var once = new AnimationClip("death", [F(0.1f), F(0.1f), F(0.1f), F(0.1f)], loop: false);
var onceAnim = new Animator();
onceAnim.Play(once);
onceAnim.Update(0.35f);
Check(onceAnim.CurrentFrameIndex == 3 && !onceAnim.Finished, "non-loop: 0.35s -> frame 3, still playing");
onceAnim.Update(0.1f);
Check(onceAnim.Finished && !onceAnim.IsPlaying && onceAnim.CurrentFrameIndex == 3,
    "non-loop: ends on last frame with Finished=true");
Check(Near(onceAnim.NormalizedTime, 1f), "non-loop: NormalizedTime clamps to 1");
onceAnim.Update(0.5f);
Check(onceAnim.CurrentFrameIndex == 3 && onceAnim.Finished, "non-loop: past the end stays on last frame");

// ---- (6) Ping-pong: turnaround not double-held; non-loop returns to frame 0 ----
var pp = new AnimationClip("bounce", [F(1f), F(1f), F(1f)], loop: true, pingPong: true);
Check(pp.StepCount == 4 && Near(pp.TotalDuration, 4f),
    "ping-pong loop: 4 steps / 4s (0,1,2,1 — ends not double-held)");

var ppAnim = new Animator();
ppAnim.Play(pp);
var order = new List<int> { ppAnim.CurrentFrameIndex };
for (var i = 0; i < 4; i++)
{
    ppAnim.Update(1f);
    order.Add(ppAnim.CurrentFrameIndex);
}

Check(order[0] == 0 && order[1] == 1 && order[2] == 2 && order[3] == 1 && order[4] == 0,
    "ping-pong loop order: 0,1,2,1,0 (wrap)");

var ppOnce = new AnimationClip("bounceOnce", [F(1f), F(1f), F(1f)], loop: false, pingPong: true);
Check(ppOnce.StepCount == 5 && Near(ppOnce.TotalDuration, 5f), "ping-pong non-loop: 5 steps (there and back)");
var ppOnceAnim = new Animator();
ppOnceAnim.Play(ppOnce);
ppOnceAnim.Update(5f);
Check(ppOnceAnim.Finished && ppOnceAnim.CurrentFrameIndex == 0,
    "ping-pong non-loop: ends on frame 0 after returning");

// ---- (7) Huge delta: frame-exact via accumulated seconds, not per-frame ++ ----
var bigAnim = new Animator();
var bigFires = 0;
bigAnim.OnLoop += () => bigFires++;
bigAnim.Play(clip4);
bigAnim.Update(10.25f);
Check(bigAnim.LoopCount == 25 && bigFires == 25, "huge delta: 10.25s = exactly 25 loops, OnLoop fired 25x");
Check(bigAnim.CurrentFrameIndex == 2, "huge delta: lands exactly on frame 2 (elapsed 0.25s)");
Check(Near(bigAnim.NormalizedTime, 0.625f), "huge delta: NormalizedTime 0.25/0.4 = 0.625");
Console.WriteLine($"huge delta: 10.25s -> {bigAnim.LoopCount} loops, frame {bigAnim.CurrentFrameIndex}, t01 {bigAnim.NormalizedTime:F3}");

// ---- (8) Speed: clip speed halves wall duration; instance speed + freeze ----
var fast = new AnimationClip("fast", [F(0.1f), F(0.1f), F(0.1f), F(0.1f)], loop: false, speed: 2f);
var fastAnim = new Animator();
fastAnim.Play(fast);
fastAnim.Update(0.2f);
Check(fastAnim.Finished, "clip Speed=2 halves wall duration (0.4s clip done after 0.2s)");

var multi = new Animator { Speed = 0.5f };
multi.Play(clip4);
multi.Update(0.8f);
Check(multi.LoopCount == 1 && multi.CurrentFrameIndex == 0,
    "Animator.Speed 0.5: 0.8s wall = 0.4s playback = exactly 1 loop");
multi.Speed = 0f;
multi.Update(5f);
Check(multi.LoopCount == 1, "Animator.Speed 0 freezes (no advance)");

// ---- (9) Sheet frames drop into clips: zero duration -> DefaultFrameDuration ----
var sheetClip = new AnimationClip("sheetwalk", sheet.AllFrames());
Check(Near(sheetClip.TotalDuration, 8 * AnimationClip.DefaultFrameDuration),
    "sheet frames (duration 0) get DefaultFrameDuration 1/8s");

// ---- (10) Play semantics: continue vs restart; validation ----
anim.Play(clip4);
anim.Update(0.15f);
var at = anim.CurrentFrameIndex;
anim.Play(clip4);
Check(anim.CurrentFrameIndex == at, "Play(same clip) continues where it was");
anim.Play(clip4, restart: true);
Check(anim.CurrentFrameIndex == 0 && anim.LoopCount == 0, "Play(same clip, restart:true) rewinds");

threw = false;
try { new Animator().Play(null!); }
catch (ArgumentNullException) { threw = true; }
Check(threw, "Play(null) rejected (ArgumentNullException)");

var bare = new Animator();
Check(bare.CurrentFrameIndex == -1, "no clip: CurrentFrameIndex is -1");
threw = false;
try { _ = bare.CurrentFrame; }
catch (InvalidOperationException) { threw = true; }
Check(threw, "no clip: CurrentFrame throws InvalidOperationException");

threw = false;
try { bare.Update(-0.1f); }
catch (ArgumentOutOfRangeException) { threw = true; }
Check(threw, "negative delta rejected (ArgumentOutOfRangeException)");

threw = false;
try { _ = new AnimationClip("bad", [new AnimationFrame { Duration = -1f }]); }
catch (ArgumentException) { threw = true; }
Check(threw, "negative frame duration rejected (ArgumentException)");

// ---- (11) YSort: depth convention + stability of equal keys ----
var items = new[] { ("A", 1f), ("B", 5f), ("C", 3f), ("D", 3f), ("E", 2f) };
YSort.SortByDepth(items, item => item.Item2);
Check(items[0].Item1 == "B" && items[1].Item1 == "C" && items[2].Item1 == "D" &&
      items[3].Item1 == "E" && items[4].Item1 == "A",
    "SortByDepth: far-to-near B(5),C(3),D(3),E(2),A(1) — equal keys stable (C before D)");
Console.WriteLine($"depth order: {items[0].Item1},{items[1].Item1},{items[2].Item1},{items[3].Item1},{items[4].Item1}");

YSort.Sort(items, item => item.Item2);
Check(items[0].Item1 == "A" && items[1].Item1 == "E" && items[2].Item1 == "C" &&
      items[3].Item1 == "D" && items[4].Item1 == "B",
    "Sort (ascending): A(1),E(2),C(3),D(3),B(5) — stability kept");

YSort.SortDescending(items, item => item.Item2);
Check(items[0].Item1 == "B" && items[4].Item1 == "A", "SortDescending: largest key first");

threw = false;
try { YSort.Sort<int>(Span<int>.Empty, null!); }
catch (ArgumentNullException) { threw = true; }
Check(threw, "YSort rejects a null key (ArgumentNullException)");

// ---- Result ----
if (failures == 0)
{
    Console.WriteLine("AnimateSmoke OK");
    return 0;
}

Console.WriteLine($"AnimateSmoke FAIL — {failures} check(s) failed");
return 1;
