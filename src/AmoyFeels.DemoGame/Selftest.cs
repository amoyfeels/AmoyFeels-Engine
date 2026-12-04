// Selftest — ANVIL_SELFTEST=1 choreography. Drives the demo through real console
// commands and injected input, printing every step to stdout. Exit 0 on success;
// FAIL paths print "selftest: FAIL — ..." and set ExitCode = 1 (exit-code honesty).
//
// Flow: main menu -> (gamepad) New Game -> pause + save slot 0 -> sandbox coin pickup
// -> save/load round-trip (slot 1) -> corrupt-slot resilience (slot 2) -> VN ending
// walk -> multi-clock slow-mo + deliberate panic (crash report) -> audio probe
// -> wipeleft scene transition (midpoint switch) -> stats + quit.
// Wipes ./saves and ./crash-reports when finished (it created them).

using System.Globalization;
using AmoyFeels.Input;
using Brutal.GlfwApi;
using Brutal.Numerics;

namespace AmoyFeels.DemoGame;

sealed class Selftest
{
    readonly SceneVn _vn;
    readonly SceneSandbox _sandbox;
    readonly Action<string> _submit;
    readonly InputHub _hub;
    readonly Func<string> _sceneName;
    readonly Func<bool> _isPaused;
    readonly Func<int, string> _slotPath;
    readonly Func<float> _gameplayDelta;
    readonly Func<float> _uiDelta;
    readonly Func<string?> _lastCrashReport;
    readonly string _crashDir;
    readonly Func<float> _realSeconds;
    readonly Func<int> _menuFocus;
    readonly Func<AmoyFeels.Render.RendererStats> _stats;
    float _phaseStart;
    float _stickStart;

    int _phase;          // choreography step
    int _frames;         // frames spent in the current phase
    int _wait;           // frames to idle before the next action
    int _sub;            // sub-step within a phase
    int _storyStep;      // sub-step of the VN walkthrough
    int _stickFrames;    // how long an injected stick has been held
    float2 _expectedPos; // save/load round-trip expectation
    int _expectedScore;
    string? _animStart;   // flipbook sample at stick start (animation-advance marker)
    float _shakeStart;     // pickup moment in real seconds (shake-decay marker)

    /// <summary>M7-2: optional audio probe invoked in phase 10 (set by the game; asserts buses + music).</summary>
    public Action? AudioProbe { get; set; }

    /// <summary>M7-4: transition state seams (set by the game; polled by phase 11).</summary>
    public Func<bool>? TransitionIsRunning { get; set; }

    /// <summary>Midpoints fired by the CURRENT transition (reset per Start; phase 11 asserts exactly one).</summary>
    public Func<int>? TransitionMidpoints { get; set; }

    /// <summary>Configured cover+reveal seconds of the controller (printed in the phase 11 marker).</summary>
    public Func<float>? TransitionTotalSeconds { get; set; }

    public Selftest(SceneVn vn, SceneSandbox sandbox, Action<string> submit, InputHub hub,
        Func<string> sceneName, Func<int> menuFocus, Func<bool> isPaused, Func<int, string> slotPath,
        Func<float> gameplayDelta, Func<float> uiDelta, Func<string?> lastCrashReport,
        Func<float> realSeconds, string crashDir, Func<AmoyFeels.Render.RendererStats> stats)
    {
        _vn = vn;
        _sandbox = sandbox;
        _submit = submit;
        _hub = hub;
        _sceneName = sceneName;
        _menuFocus = menuFocus;
        _isPaused = isPaused;
        _slotPath = slotPath;
        _gameplayDelta = gameplayDelta;
        _uiDelta = uiDelta;
        _lastCrashReport = lastCrashReport;
        _realSeconds = realSeconds;
        _crashDir = crashDir;
        _stats = stats;
        // Pin the mouse to a widget-free corner for the whole run: UiContext moves
        // focus on hover, so a real cursor resting over a menu button (Quit, say)
        // force-pins focus and drowns every injected edge. The injected position
        // overrides the window's — the suite is deterministic wherever the user's
        // cursor happens to be. (Live-caught: focus stuck at 3 from frame 1 with the
        // cursor parked over Quit; a hover sweep restored normal navigation.)
        _hub.InjectMousePosition(new float2(0, 0));
    }

    public void Update(float dt)
    {
        _frames++;
        if (_wait > 0)
        {
            _wait--;
            return;
        }

        switch (_phase)
        {
            case 0:
                MenuToVn();
                break;
            case 1:
                PauseSaveResume();
                break;
            case 2:
                SandboxCoin();
                break;
            case 3:
                SaveLoadRoundTrip();
                break;
            case 4:
                CorruptSlot();
                break;
            case 5:
                _submit("scene vn");
                Console.WriteLine("selftest: submitted 'scene vn'");
                Go(6);
                break;
            case 6:
                WalkStory();
                break;
            case 7:
                StressBenchmark();
                break;

            case 8:
                TimeAndPanic();
                break;

            case 9:
                WrapUp();
                break;

            case 10: // M7-2: audio buses + music probe (injected via AudioProbe), then transitions
                Console.WriteLine($"selftest: audio probe phase (delegate set: {AudioProbe is not null})");
                AudioProbe?.Invoke();
                Go(11);
                break;

            case 11: // M7-4: scene transitions (wipeleft cover/reveal + midpoint scene switch)
                TransitionWipe();
                break;

            default:
                break; // done: the main loop exits via the quit command
        }
    }

    // ---- (a) main menu: gamepad navigation picks "New Game" ----

    void MenuToVn()
    {
        switch (_sub)
        {
            case 0:
                if (_sceneName() != "menu")
                {
                    Fail($"expected the main menu first, got scene {_sceneName()}");
                    return;
                }

                Console.WriteLine("selftest: main menu visible");
                _sub = 1;
                _wait = 15;
                break;

            case 1: // SEEK focus to "New Game" (index 1) with verified taps — injected edges
                    // can double-register or miss (the UiContext/ActionMap edge race), so
                    // never assume a tap landed: check FocusedIndex before accepting.
                if (_menuFocus() == 1)
                {
                    Console.WriteLine("selftest: menu focus on New Game");
                    _sub = 3;
                    _wait = 5;
                    break;
                }

                if (BudgetExceeded(3f))
                {
                    Fail($"menu nav could not reach New Game (focus {_menuFocus()})");
                    break;
                }

                _hub.InjectGamepad(0, Pad(GamepadButton.DpadDown, true));
                _sub = 2;
                _wait = 2;
                break;

            case 2:
                _hub.InjectGamepad(0, Pad(GamepadButton.DpadDown, false));
                _sub = 1;
                _wait = 6;
                break;

            case 3:
                _hub.InjectGamepad(0, Pad(GamepadButton.A, true));
                _sub = 4;
                _wait = 3;
                break;

            case 4:
                _hub.InjectGamepad(0, Pad(GamepadButton.A, false));
                _sub = 5;
                _wait = 30;
                break;

            default:
                if (_sceneName() == "vn")
                {
                    Console.WriteLine("selftest: menu New Game -> scene vn");
                    _hub.ClearInjected();
                    Go(1);
                }
                else if (BudgetExceeded(10f))
                {
                    Fail($"menu accept did not reach the VN scene (scene {_sceneName()})");
                }

                break;
        }
    }

    // ---- (b) pause menu: Esc opens it, console saves slot 0, Esc resumes ----

    void PauseSaveResume()
    {
        switch (_sub)
        {
            case 0:
                _hub.InjectKey(GlfwKey.Escape, true);
                _sub = 1;
                _wait = 2;
                break;

            case 1:
                _hub.InjectKey(GlfwKey.Escape, false);
                _sub = 2;
                _wait = 12;
                break;

            case 2:
                if (!_isPaused())
                {
                    if (BudgetExceeded(10f))
                        Fail("Esc did not open the pause menu");
                    return;
                }

                Console.WriteLine("selftest: pause menu open (Esc / ui_cancel)");
                _submit("save 0");
                _sub = 3;
                _wait = 20;
                break;

            case 3:
                _hub.InjectKey(GlfwKey.Escape, true);
                _sub = 4;
                _wait = 2;
                break;

            case 4:
                _hub.InjectKey(GlfwKey.Escape, false);
                _sub = 5;
                _wait = 12;
                break;

            default:
                if (!_isPaused())
                {
                    Console.WriteLine("selftest: pause resumed");
                    _hub.ClearInjected();
                    Go(2);
                }
                else if (BudgetExceeded(10f))
                {
                    Fail($"Esc did not resume from the pause menu (paused={_isPaused()}, scene={_sceneName()})");
                }

                break;
        }
    }

    // ---- existing step: coin pickup via the injected gamepad left stick ----

    void SandboxCoin()
    {
        switch (_sub)
        {
            case 0:
                _submit("scene sandbox");
                Console.WriteLine("selftest: submitted 'scene sandbox'");
                Console.WriteLine($"selftest: tilemap world built ({_sandbox.PaintedTiles} tiles, {_sandbox.TileBodyCount} collision bodies)");
                if (_sandbox.TileBodyCount <= 0)
                {
                    Fail("tilemap collision built no static bodies");
                    return;
                }

                _sub = 1;
                _wait = 5;
                break;

            case 1: // hold stick up (Y-up world) until the coin pickup fires the juice
                if (_animStart is null)
                    _animStart = _sandbox.PlayerAnimState;

                if (_sandbox.Score >= 1)
                {
                    var animEnd = _sandbox.PlayerAnimState;
                    if (_animStart != animEnd)
                        Console.WriteLine($"selftest: animation advancing ({_animStart} -> {animEnd})");
                    else
                        Fail($"player animation never advanced while moving (stayed {animEnd})");
                    Console.WriteLine($"selftest: coin picked up via injected gamepad stick (score {_sandbox.Score}, remaining {_sandbox.CoinsRemaining})");
                    _hub.ClearInjected();
                    _shakeStart = _realSeconds();
                    _sub = 2;
                    return;
                }

                if (BudgetExceeded(20f))
                {
                    _hub.ClearInjected();
                    Fail($"no coin collected within 20 s (player {_sandbox.PlayerPosition}, vel {_sandbox.PlayerVelocity}, stick {_hub.GetGamepad(0).LeftStick})");
                    return;
                }

                if (_frames % 60 == 0)
                    Console.WriteLine($"selftest: phase coin pos {_sandbox.PlayerPosition} vel {_sandbox.PlayerVelocity} stick {_hub.GetGamepad(0).LeftStick}");

                // Hold stick up (Y-up world) until pickup — released only by the score check
                // or the TIME budget, so unthrottled frame rates cannot outrun the coin.
                _hub.InjectGamepad(0, new GamepadState
                {
                    Connected = true,
                    LeftStick = new float2(0, 1),
                });
                _stickFrames++;
                break;

            case 2: // the OutBack coin-pop tween must reach its target (ui clock)
                if (_sandbox.PopCompletedCount >= 1)
                {
                    Console.WriteLine($"selftest: coin pop tween completed (count {_sandbox.PopCompletedCount})");
                    _hub.ClearInjected();
                    _sub = 3;
                }
                else if (BudgetExceeded(20f))
                {
                    _hub.ClearInjected();
                    Fail("coin pop tween never completed");
                }

                break;

            case 3: // trauma decays below 0.05 within 2.5 s of the pickup (SECONDS budget)
                if (_realSeconds() - _shakeStart > 2.5f)
                {
                    var trauma = _sandbox.ShakeTrauma;
                    if (trauma < 0.05f)
                    {
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"selftest: shake decayed (trauma {trauma:F3} < 0.05 after 2.5 s)"));
                        Go(3);
                        _wait = 30; // settle: let friction stop the player before saving
                    }
                    else
                    {
                        Fail(string.Create(CultureInfo.InvariantCulture, $"shake did not decay: trauma {trauma:F3} after 2.5 s"));
                    }
                }

                break;
        }
    }

    // ---- (c) save/load round-trip: save, move away, load, verify restore ----

    void SaveLoadRoundTrip()
    {
        switch (_sub)
        {
            case 0:
                _expectedPos = _sandbox.PlayerPosition;
                _expectedScore = _sandbox.Score;
                _submit("save 1");
                Console.WriteLine($"selftest: saved slot 1 (pos {_expectedPos}, score {_expectedScore})");
                _sub = 1;
                _stickStart = _realSeconds();
                _wait = 10;
                break;

            case 1: // drive away so the restore has something to undo
                _hub.InjectGamepad(0, new GamepadState
                {
                    Connected = true,
                    LeftStick = new float2(0, -1),
                });
                if (_realSeconds() - _stickStart > 0.5f)
                {
                    _hub.ClearInjected();
                    _sub = 2;
                    _wait = 10;
                }

                break;

            case 2:
                if (Dist(_sandbox.PlayerPosition, _expectedPos) > 12f)
                {
                    Console.WriteLine($"selftest: player moved away (pos {_sandbox.PlayerPosition})");
                    _submit("load 1");
                    _sub = 3;
                    _wait = 3;
                }
                else if (BudgetExceeded(20f))
                {
                    Fail($"player never moved away from {_expectedPos} (pos {_sandbox.PlayerPosition})");
                }

                break;

            default:
                var pos = _sandbox.PlayerPosition;
                var score = _sandbox.Score;
                if (Dist(pos, _expectedPos) <= 3f && score == _expectedScore)
                {
                    Console.WriteLine($"selftest: save/load round-trip OK (saved pos {_expectedPos} score {_expectedScore} -> loaded pos {pos} score {score})");
                    Go(4);
                    _wait = 10;
                }
                else if (BudgetExceeded(10f))
                {
                    Fail($"restore mismatch: expected pos {_expectedPos} score {_expectedScore}, got pos {pos} score {score}");
                }

                break;
        }
    }

    // ---- (d) corrupt-slot resilience: damage slot 2, expect a clean rejection ----

    void CorruptSlot()
    {
        switch (_sub)
        {
            case 0:
                _submit("save 2");
                _sub = 1;
                _wait = 15;
                break;

            case 1:
                try
                {
                    var path = _slotPath(2);
                    var bytes = File.ReadAllBytes(path);
                    bytes[^1] ^= 0xFF; // flip the trailing CRC byte
                    File.WriteAllBytes(path, bytes);
                    Console.WriteLine("selftest: slot 2 corrupted (trailing byte flipped)");
                }
                catch (Exception e)
                {
                    Fail($"could not corrupt slot 2: {e.Message}");
                    return;
                }

                _submit("load 2");
                _sub = 2;
                _wait = 20;
                break;

            default:
                // The game prints "load slot 2 failed: ..." above; surviving intact is the test.
                if (_sandbox.Score == _expectedScore)
                    Console.WriteLine("selftest: corrupt slot rejected, game alive (state unchanged)");
                else
                    Fail($"corrupt load mutated state: score {_sandbox.Score} != {_expectedScore}");
                Go(5);
                break;
        }
    }

    // ---- existing step: walk the VN story to an ending ----

    void WalkStory()
    {
        if (_vn.IsFinished)
        {
            _hub.ClearInjected();
            Console.WriteLine($"selftest: ending reached — '{_vn.Ending}'");
            Go(7); // into the multi-clock + panic phase
            return;
        }

        if (BudgetExceeded(60f))
        {
            _hub.ClearInjected();
            Fail("no ending reached within 60 s");
            return;
        }

        switch (_storyStep)
        {
            case 0:
                if (_vn.PendingChoices > 0)
                {
                    _hub.InjectGamepad(0, Pad(GamepadButton.DpadDown, true));
                    _storyStep = 1;
                    _wait = 2;
                }
                else
                {
                    _hub.InjectKey(GlfwKey.Space, true);
                    _storyStep = 3;
                    _wait = 2;
                }

                break;

            case 1:
                _hub.InjectGamepad(0, Pad(GamepadButton.DpadDown, false));
                _storyStep = 2;
                _wait = 8;
                break;

            case 2:
                _hub.InjectGamepad(0, Pad(GamepadButton.A, true));
                _storyStep = 4;
                _wait = 2;
                break;

            case 3:
                _hub.InjectKey(GlfwKey.Space, false);
                _storyStep = 0;
                _wait = 25;
                break;

            case 4:
                _hub.InjectGamepad(0, Pad(GamepadButton.A, false));
                _storyStep = 0;
                _wait = 25;
                break;
        }
    }

    // ---- (e) multi-clock + crash reporting: slow-mo, restore, deliberate panic ----

    void TimeAndPanic()
    {
        switch (_sub)
        {
            case 0:
                _submit("time 0.5");
                Console.WriteLine("selftest: submitted 'time 0.5'");
                _sub = 1;
                _wait = 30; // let several frames tick at the new scale
                break;

            case 1: // gameplay Delta must halve while the ui clock keeps real pace
                var g = _gameplayDelta();
                var u = _uiDelta();
                if (g > 0f && g < u * 0.75f)
                {
                    Console.WriteLine($"selftest: slow-mo OK (gameplay dt {g * 1000f:F2} ms vs ui dt {u * 1000f:F2} ms)");
                    _submit("time 1");
                    Console.WriteLine("selftest: submitted 'time 1'");
                    _sub = 2;
                    _wait = 30;
                }
                else if (BudgetExceeded(10f))
                {
                    Fail($"slow-mo not applied: gameplay dt {g}, ui dt {u}");
                }

                break;

            case 2:
                var g2 = _gameplayDelta();
                var u2 = _uiDelta();
                if (g2 > u2 * 0.9f)
                {
                    Console.WriteLine($"selftest: time scale restored (gameplay dt {g2 * 1000f:F2} ms, ui dt {u2 * 1000f:F2} ms)");
                    _submit("panic selftest");
                    Console.WriteLine("selftest: submitted 'panic selftest'");
                    _sub = 3;
                    _wait = 30;
                }
                else if (BudgetExceeded(10f))
                {
                    Fail($"time scale not restored: gameplay dt {g2}, ui dt {u2}");
                }

                break;

            default: // the panic is CAUGHT by the game: report written, game still alive
                var report = _lastCrashReport();
                if (report is not null && File.Exists(report))
                {
                    Console.WriteLine($"selftest: crash report written: {Path.GetFileName(report)}");
                    Console.WriteLine("selftest: game survived panic (catch path, still running)");
                    Go(10); // M7-2: detour through the audio probe (case 10) before WrapUp
                    _wait = 10;
                }
                else if (BudgetExceeded(10f))
                {
                    Fail("panic produced no crash report (or the game died)");
                }

                break;
        }
    }

    // ---- (j) scene transitions: wipeleft cover/reveal around a midpoint scene switch ----

    void TransitionWipe()
    {
        switch (_sub)
        {
            case 0:
                // `transition wipeleft` sets the kind and starts a preview; the scene switch
                // below RESTARTS the transition the same frame (Start replaces), so exactly one
                // transition runs to completion and its midpoint performs the switch.
                _submit("transition wipeleft");
                _submit("scene menu");
                Console.WriteLine("selftest: submitted 'transition wipeleft' + 'scene menu'");
                _sub = 1;
                break;

            default:
                var running = TransitionIsRunning?.Invoke() ?? true;
                var midpoints = TransitionMidpoints?.Invoke() ?? -1;
                if (!running && midpoints == 1 && _sceneName() == "menu")
                {
                    var total = TransitionTotalSeconds?.Invoke() ?? 0.7f;
                    Console.WriteLine($"transition: wipeleft completed (midpoint fired, {total.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}s total)");
                    Go(9);
                }
                else if (midpoints > 1)
                {
                    Fail($"transition midpoint fired {midpoints} times (expected exactly once)");
                }
                else if (BudgetExceeded(5f))
                {
                    Fail($"transition did not complete (running={running}, midpoints={midpoints}, scene {_sceneName()})");
                }

                break;
        }
    }

    // ---- wrap up: stats, wipe the saves folder the self-test created, quit ----

    // ---- (i) stress benchmark: 2000 sprites through the batcher (draw calls << sprites) ----

    void StressBenchmark()
    {
        switch (_sub)
        {
            case 0:
                _submit("scene stress");
                _submit("stress 2000");
                _sub = 1;
                break;

            case 1:
                // ONE SECOND of real time — frames are not a currency here (the
                // occluded-window lesson: this loop can run at thousands of fps).
                if (BudgetExceeded(1f))
                {
                    var s = _stats();
                    Console.WriteLine($"stress: 2000 sprites -> {s.DrawCalls} draw calls, {s.Batches} batches, {s.SpritesDrawn} drawn/{s.SpritesCulled} culled");
                    // Invariant, not a magic number: the N-sprite field + the decorative
                    // additive glow band (M7) — see SceneStress.GlowBandSprites.
                    if (s.SpritesSubmitted != 2000 + SceneStress.GlowBandSprites)
                    {
                        Fail($"stress expected 2000 sprites submitted, got {s.SpritesSubmitted}");
                        return;
                    }

                    if (s.DrawCalls >= 50)
                    {
                        Fail($"batching broken: {s.DrawCalls} draw calls for 2000 sprites (expected < 50)");
                        return;
                    }

                    // fx (materials & effects): drive the sandbox's material + effect state
                    // through the console pipeline; observed and asserted in case 2.
                    _submit("fx palette 2");
                    _submit("fx flash");

                    _submit("stress 10000");
                    _phaseStart = _realSeconds();
                    _sub = 2;
                }
                break;

            case 2:
                // Informational observation for the lane summary (NOT a second marker):
                // the same batching proof at 10000 sprites (5 chunks x 2 runs).
                if (BudgetExceeded(1f))
                {
                    var s = _stats();
                    Console.WriteLine($"stress info: 10000 sprites -> {s.DrawCalls} draw calls, {s.Batches} batches, {s.SpritesDrawn} drawn/{s.SpritesCulled} culled");

                    // fx marker (asserted): palette swap + flash reached the sandbox via
                    // the console pipeline (submitted in case 1, >= 1 s ago — palette state
                    // persists; the flash is counted because the flash itself fades).
                    if (_sandbox.PaletteIndex != 2)
                    {
                        Fail($"fx: palette not applied (PaletteIndex {_sandbox.PaletteIndex}, expected 2)");
                        return;
                    }

                    Console.WriteLine($"fx: palette swap active (palette {_sandbox.PaletteIndex}, two-texture material draw)");
                    if (_sandbox.FlashCount < 1)
                    {
                        Fail($"fx: flash never fired (count {_sandbox.FlashCount})");
                        return;
                    }

                    Console.WriteLine($"fx: flash applied (count {_sandbox.FlashCount} > 0)");
                    _submit("fx palette 0");
                    _submit("stress auto");
                    _phaseStart = _realSeconds();
                    _sub = 3;
                }
                break;

            case 3:
                // Exercise the auto-ramp to its STOP (no assertions here — the scene
                // prints its own per-step lines and result block above: N + fps + draws,
                // then max-held/broke-at/peak-memory). The ramp is deterministic: it
                // either breaks below 15 fps on the way or hits the ~50k ceiling at
                // ~7.5 s — either way StopAuto fires inside the 9 s budget.
                if (BudgetExceeded(9f))
                {
                    _submit("stress 0");
                    Console.WriteLine("stress info: auto ramp finished (result block above), field cleared");
                    Go(8);
                }
                break;
        }
    }

    void WrapUp()
    {
        switch (_sub)
        {
            case 0:
                _submit("stats");
                Console.WriteLine("selftest: submitted 'stats'");
                _sub = 1;
                _wait = 15;
                break;

            case 1:
                try
                {
                    var dir = Path.GetDirectoryName(_slotPath(0));
                    if (dir is not null && Directory.Exists(dir))
                    {
                        Directory.Delete(dir, true);
                        Console.WriteLine("selftest: saves folder cleaned up");
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine($"selftest: saves cleanup failed ({e.Message}) — delete ./saves by hand");
                }

                try
                {
                    var removed = 0;
                    foreach (var file in Directory.EnumerateFiles(_crashDir, "crash-*.txt"))
                    {
                        File.Delete(file);
                        removed++;
                    }

                    Console.WriteLine(removed > 0
                        ? $"selftest: crash reports cleaned up ({removed})"
                        : "selftest: no crash reports to clean up");
                }
                catch (Exception e)
                {
                    Console.WriteLine($"selftest: crash-reports cleanup failed ({e.Message}) — delete them by hand");
                }

                _submit("quit");
                Console.WriteLine("selftest: submitted 'quit'");
                Console.WriteLine("selftest: complete");
                _sub = 2;
                break;

            default:
                break;
        }
    }

    /// <summary>True when the current phase has run longer than <paramref name="seconds"/> of real
    /// time. Time-based budgets survive unthrottled render loops: an occluded window can fly
    /// through thousands of frames per second, where frame budgets expire almost instantly.</summary>
    bool BudgetExceeded(float seconds) => _realSeconds() - _phaseStart > seconds;

    static GamepadState Pad(GamepadButton button, bool down)
    {
        var state = new GamepadState { Connected = true };
        state.SetButton(button, down);
        return state;
    }

    static float Dist(float2 a, float2 b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    void Fail(string message)
    {
        Console.WriteLine($"selftest: FAIL — {message}");
        Environment.ExitCode = 1;
        _hub.ClearInjected();
        Go(9); // walk to the cleanup/quit tail so the process still exits
    }

    void Go(int phase)
    {
        _phase = phase;
        _frames = 0;
        _wait = 0;
        _sub = 0;
        _phaseStart = _realSeconds();
    }
}
