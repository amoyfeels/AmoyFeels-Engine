// FeelSmoke — headless verification of AmoyFeels.Feel (no window, no GPU, no devices).
// (content bump: renderer stats instrumentation — busts the runfile stale-build cache)
// (content bump: M7 materials & effects — busts the runfile stale-build cache again)
//
// Covers the four game-feel pieces through their public test seams:
//   CameraFollow2D — pure ComputeFollow/ComputeGoal math: approach without overshoot,
//     deadzone hold + re-centre, look-ahead, frame-rate independence, pixel snapping.
//   ScreenShake    — trauma clamp, nonzero offset while shaking, exponential decay,
//     determinism, active/inactive reporting.
//   Parallax       — placement and tile-range math (screen-fixed vs world-fixed layers,
//     RepeatX coverage/minimality).
//   ParticleSystem2D — pool capacity/reuse, Euler motion + gravity, size/colour lerp,
//     lifetime expiry, emission-order walk.
//
// Run from the repo root:  dotnet run engine/smoke/FeelSmoke.cs

#:project ../src/AmoyFeels.Feel/AmoyFeels.Feel.csproj

using AmoyFeels.Feel;
using AmoyFeels.Render;
using Brutal.Numerics;

RunChecks();

static void RunChecks()
{
    var failed = 0;

    void Check(bool ok, string name)
    {
        Console.WriteLine($"check: {name} — {(ok ? "ok" : "FAIL")}");
        if (!ok)
        {
            failed++;
            Environment.ExitCode = 1;
        }
    }

    static bool Near(float a, float b, float eps = 1e-3f) => MathF.Abs(a - b) <= eps;

    // ---- CameraFollow2D ----------------------------------------------------

    // Approach without overshoot: monotonic from 0 toward 10.
    var pos = new float2(0, 0);
    var monotonic = true;
    var overshot = false;
    for (var i = 0; i < 300; i++)
    {
        var next = CameraFollow2D.ComputeFollow(pos, new float2(10, 0), 0.016f, 8f, default);
        if (next.X < pos.X - 1e-5f || next.X > 10f + 1e-5f)
        {
            if (next.X > 10f + 1e-5f)
                overshot = true;
            monotonic = false;
        }
        pos = next;
    }

    Check(!overshot, "follow: never overshoots the target");
    Check(monotonic, "follow: approach is monotonic");
    Check(Near(pos.X, 10f, 0.01f), $"follow: converges to target (x={pos.X:F4})");

    // Deadzone: target inside the deadzone leaves the camera exactly in place.
    var held = CameraFollow2D.ComputeFollow(
        new float2(0, 0), new float2(3, -2), 0.1f, 8f, new float2(5, 5));
    Check(held.X == 0 && held.Y == 0, "deadzone: camera still while target inside");

    // Deadzone: target outside re-centres toward it.
    var recentre = CameraFollow2D.ComputeFollow(
        new float2(0, 0), new float2(20, 0), 0.1f, 8f, new float2(5, 5));
    Check(recentre.X > 0 && recentre.X < 20, $"deadzone: re-centres after exit (x={recentre.X:F4})");

    // Look-ahead: goal offset by velocity × lead seconds.
    var lead = CameraFollow2D.ComputeFollow(
        new float2(0, 0), new float2(0, 0), 0.1f, 8f, default, new float2(0.5f, 0), new float2(10, 0));
    var plain = CameraFollow2D.ComputeFollow(new float2(0, 0), new float2(0, 0), 0.1f, 8f, default);
    Check(lead.X > plain.X + 0.1f, $"look-ahead: goal shifted toward motion (x={lead.X:F4})");

    // Frame-rate independence: one 1s step vs ten 0.1s steps agree (residual scales
    // by e^(-lambda*dt) per step, so equal total time = equal result).
    var one = CameraFollow2D.ComputeFollow(new float2(0, 0), new float2(10, 0), 1f, 8f, default);
    var many = new float2(0, 0);
    for (var i = 0; i < 10; i++)
        many = CameraFollow2D.ComputeFollow(many, new float2(10, 0), 0.1f, 8f, default);
    Check(Near(one.X, many.X) && Near(one.Y, many.Y),
        $"follow: frame-rate independent (1 step {one.X:F5} vs 10 steps {many.X:F5})");

    // Pixel-perfect snapping rounds the camera to whole world pixels.
    var camera = new OrthoCamera2D
    {
        Position = new float2(0, 0),
        Zoom = 1,
        ViewSize = new float2(16, 9),
        PixelPerfect = true,
    };
    var follow = new CameraFollow2D(camera) { Target = new float2(10.4f, 3.6f), FollowSmoothness = 20f };
    follow.Update(0.5f);
    Check(Near(camera.Position.X, MathF.Round(camera.Position.X)) &&
          Near(camera.Position.Y, MathF.Round(camera.Position.Y)),
        $"pixel-perfect: camera snapped to whole pixels ({camera.Position.X}, {camera.Position.Y})");

    follow.SnapToTarget();
    Check(camera.Position.X == 10.4f && camera.Position.Y == 3.6f, "follow: SnapToTarget places camera on target");
    Check(follow.IsSettled, "follow: settled after SnapToTarget");

    // IsSettled flips true after enough catching up.
    var follow2 = new CameraFollow2D(new OrthoCamera2D { ViewSize = new float2(16, 9) })
    {
        Target = new float2(100, 50),
        FollowSmoothness = 8f,
    };
    for (var i = 0; i < 200; i++)
        follow2.Update(0.016f);
    Check(follow2.IsSettled, "follow: settled after catching up");

    // ---- ScreenShake -------------------------------------------------------

    var shake = new ScreenShake();
    shake.AddTrauma(0.6f);
    shake.AddTrauma(0.6f);
    Check(Near(shake.Trauma, 1f), "shake: trauma clamps at 1");

    shake.Update(0.016f);
    shake.Update(0.016f);
    shake.Update(0.016f);
    var off = shake.Offset;
    Check(MathF.Abs(off.X) + MathF.Abs(off.Y) > 0, $"shake: offset nonzero while shaking ({off.X:F3}, {off.Y:F3})");

    var decayed = new ScreenShake();
    decayed.AddTrauma(1f);
    var stillShaking = true;
    for (var i = 0; i < 40; i++)
        stillShaking = decayed.Update(0.05f);
    Check(decayed.Trauma < 0.05f, $"shake: decays below 0.05 within 2s (trauma={decayed.Trauma:F4})");

    var a1 = new ScreenShake();
    var a2 = new ScreenShake();
    a1.AddTrauma(0.7f);
    a2.AddTrauma(0.7f);
    var deterministic = true;
    for (var i = 0; i < 5; i++)
    {
        a1.Update(0.013f);
        a2.Update(0.013f);
        deterministic &= a1.Offset.X == a2.Offset.X && a1.Offset.Y == a2.Offset.Y;
    }

    Check(deterministic, "shake: identical (trauma, time) sequences give identical offsets");

    var fade = new ScreenShake();
    fade.AddTrauma(1f);
    var wasActive = fade.Update(0.016f);
    for (var i = 0; i < 120; i++)
        stillShaking = fade.Update(0.05f);
    Check(wasActive, "shake: Update reports active while shaking");
    Check(!stillShaking && fade.Trauma == 0f, "shake: Update reports inactive after full decay");

    // ---- Parallax ----------------------------------------------------------

    // ScrollFactor 0: layer keeps a constant offset from the camera (screen-fixed).
    var camA = new OrthoCamera2D { Position = new float2(0, 0), ViewSize = new float2(16, 9) };
    var camB = new OrthoCamera2D { Position = new float2(50, -30), ViewSize = new float2(16, 9) };
    var offA = Parallax.ComputeTileCenter(camA, new float2(0, 0), new float2(2, 1), 0, 4);
    var offB = Parallax.ComputeTileCenter(camB, new float2(0, 0), new float2(2, 1), 0, 4);
    Check(Near(offA.X - camA.Position.X, offB.X - camB.Position.X) &&
          Near(offA.Y - camA.Position.Y, offB.Y - camB.Position.Y),
        "parallax: factor 0 keeps constant screen offset");

    // ScrollFactor 1: layer is world-fixed (centre independent of the camera).
    var fixA = Parallax.ComputeTileCenter(camA, new float2(1, 1), new float2(2, 1), 0, 4);
    var fixB = Parallax.ComputeTileCenter(camB, new float2(1, 1), new float2(2, 1), 0, 4);
    Check(fixA.X == fixB.X && fixA.Y == fixB.Y, "parallax: factor 1 is world-fixed");

    // Mixed factor follows the documented formula exactly.
    var mid = Parallax.ComputeTileCenter(camB, new float2(0.5f, 0.5f), new float2(2, 1), 3, 4);
    Check(Near(mid.X, 50 * 0.5f + 2 + 3 * 4) && Near(mid.Y, -30 * 0.5f + 1),
        $"parallax: mixed-factor formula (centre={mid.X}, {mid.Y})");

    // RepeatX range: tiles cover the view window, and minimally (k=-2..2 for the
    // documented example: view x in [-8, 8], tileWidth 4).
    Parallax.ComputeTileRange(camA, default, default, 4f, out var first, out var last);
    Check(first == -2 && last == 2, $"parallax: tile range covers view (got {first}..{last})");
    var leftTile = Parallax.ComputeTileCenter(camA, default, default, first, 4f);
    var rightTile = Parallax.ComputeTileCenter(camA, default, default, last, 4f);
    var outsideLeft = Parallax.ComputeTileCenter(camA, default, default, first - 1, 4f);
    var outsideRight = Parallax.ComputeTileCenter(camA, default, default, last + 1, 4f);
    Check(leftTile.X + 2f >= camA.Position.X - 8f && rightTile.X - 2f <= camA.Position.X + 8f,
        "parallax: first/last tiles touch the view window");
    Check(outsideLeft.X + 2f < camA.Position.X - 8f && outsideRight.X - 2f > camA.Position.X + 8f,
        "parallax: tiles outside the range do not touch the view");

    // ---- ParticleSystem2D --------------------------------------------------

    var ps = new ParticleSystem2D(16);
    var burst = new ParticleConfig
    {
        Position = new float2(0, 0),
        VelocityMin = new float2(1, 0),
        VelocityMax = new float2(1, 0),
        LifeSecondsMin = 1f,
        LifeSecondsMax = 1f,
        SizeStart = new float2(2, 2),
        SizeEnd = new float2(4, 4),
        ColorStart = new float4(1, 0, 0, 1),
        ColorEnd = new float4(0, 0, 1, 1),
    };

    Check(ps.Emit(burst, 10) == 10 && ps.AliveCount == 10, "particles: emit 10 into a 16-slot pool");
    Check(ps.Emit(burst, 10) == 6 && ps.AliveCount == 16, "particles: pool caps emission (6 of 10)");

    ps.Clear();
    Check(ps.AliveCount == 0, "particles: Clear empties the pool");
    ps.Emit(burst, 1);
    ps.Update(0.5f);

    var slot = ps.NextAliveSlot(-1);
    var gotParticle = ps.TryGetParticle(slot, out var st);
    Check(slot >= 0 && gotParticle, "particles: read seam exposes a live particle");
    Check(Near(st.Position.X, 0.5f) && Near(st.Position.Y, 0f),
        $"particles: velocity integration (pos={st.Position.X:F3}, {st.Position.Y:F3})");
    Check(Near(st.Size.X, 3f) && Near(st.Size.Y, 3f), "particles: size lerps over lifetime");
    Check(Near(st.Color.X, 0.5f) && Near(st.Color.Z, 0.5f), "particles: colour lerps over lifetime");
    Check(Near(st.Age, 0.5f) && Near(st.LifeSeconds, 1f), "particles: age tracks delta");

    // Gravity: semi-implicit Euler (velocity first), so y = -10*0.5*0.5 = -2.5.
    ps.Clear();
    var heavy = burst;
    heavy.VelocityMin = default;
    heavy.VelocityMax = default;
    heavy.GravityY = -10f;
    heavy.LifeSecondsMin = 5f;
    heavy.LifeSecondsMax = 5f;
    ps.Emit(heavy, 1);
    ps.Update(0.5f);
    var gSlot = ps.NextAliveSlot(-1);
    ps.TryGetParticle(gSlot, out var gs);
    Check(Near(gs.Position.Y, -2.5f), $"particles: gravity integrates (y={gs.Position.Y:F3})");

    // Lifetime expiry is the only death cause — all gone one frame past max life.
    ps.Clear();
    var shortLived = burst;
    shortLived.LifeSecondsMin = 0.5f;
    shortLived.LifeSecondsMax = 0.5f;
    ps.Emit(shortLived, 8);
    ps.Update(0.6f);
    Check(ps.AliveCount == 0, "particles: lifetime expiry removes all past max life");

    // Pool reuse: slots recycle without growth.
    ps.Emit(burst, 10);
    Check(ps.AliveCount == 10, "particles: slots reused after expiry (no growth)");
    var inRange = true;
    for (var s = ps.NextAliveSlot(-1); s >= 0; s = ps.NextAliveSlot(s))
        inRange &= s >= 0 && s < ps.Capacity;
    Check(inRange, "particles: recycled slots stay within capacity");
    Check(!ps.TryGetParticle(ps.Capacity, out _) && ps.TryGetParticle(0, out _),
        "particles: read seam bounds-checks");

    // Emission-order walk: oldest first, and a dead middle particle is unlinked cleanly.
    ps.Clear();
    var pA = burst;
    pA.Position = new float2(1, 0);
    pA.VelocityMin = default;
    pA.VelocityMax = default;
    pA.LifeSecondsMin = 0.5f;
    pA.LifeSecondsMax = 0.5f;
    var pB = burst;
    pB.Position = new float2(2, 0);
    pB.VelocityMin = default;
    pB.VelocityMax = default;
    pB.LifeSecondsMin = 5f;
    pB.LifeSecondsMax = 5f;
    var pC = burst;
    pC.Position = new float2(3, 0);
    pC.VelocityMin = default;
    pC.VelocityMax = default;
    pC.LifeSecondsMin = 5f;
    pC.LifeSecondsMax = 5f;
    ps.Emit(pA, 1);
    ps.Emit(pB, 1);
    ps.Emit(pC, 1);
    ps.Update(0.6f); // kills A only

    var order = "";
    for (var s = ps.NextAliveSlot(-1); s >= 0; s = ps.NextAliveSlot(s))
    {
        ps.TryGetParticle(s, out var p);
        order += p.Position.X.ToString("F0");
    }

    Check(order == "23", $"particles: emission-order walk skips dead middle (order={order})");

    Console.WriteLine(failed == 0 ? "FeelSmoke OK" : $"FeelSmoke FAILED ({failed} checks)");
}


// runfile cache bump: AmoyFeels.Feel gained TransitionController in M7-4 (regression re-run against the new build).
