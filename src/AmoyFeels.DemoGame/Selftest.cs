// Selftest — the ANVIL_SELFTEST=1 choreography driver.
//
// Drives the two scenes through REAL input paths (InputHub injection seam + console
// commands), so automated verification sees the same code a player exercises:
//   1. switch to the sandbox via the console, steer with an injected GAMEPAD STICK
//      until a coin sensor fires (score on stdout),
//   2. switch to the VN, advance the typewriter/branching dialogue with injected
//      Space/DpadDown/A presses until an ending resolves,
//   3. print stats and quit — exit 0.
// Every step prints a "selftest:" line to stdout.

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

    int _phase;          // choreography step
    int _frames;         // frames spent in the current phase
    int _wait;           // frames to idle before the next action
    int _storyStep;      // sub-step of the VN walkthrough
    int _stickFrames;    // how long the gamepad stick has been held

    public Selftest(SceneVn vn, SceneSandbox sandbox, Action<string> submit, InputHub hub)
    {
        _vn = vn;
        _sandbox = sandbox;
        _submit = submit;
        _hub = hub;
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
            case 0: // sandbox via the console
                _submit("scene sandbox");
                Console.WriteLine("selftest: submitted 'scene sandbox'");
                Go(1);
                break;

            case 1: // coin pickup via injected gamepad left stick
                if (_sandbox.Score >= 1)
                {
                    _hub.ClearInjected();
                    Console.WriteLine($"selftest: coin picked up via injected gamepad stick (score {_sandbox.Score}, remaining {_sandbox.CoinsRemaining})");
                    Go(2);
                    break;
                }

                if (_frames > 600)
                {
                    _hub.ClearInjected();
                    Console.WriteLine($"selftest: FAIL — no coin collected within 600 frames (player {_sandbox.PlayerPosition}, vel {_sandbox.PlayerVelocity}, stick {_hub.GetGamepad(0).LeftStick})");
                    Environment.ExitCode = 1;
                    Go(4);
                    break;
                }

                if (_frames % 60 == 0)
                    Console.WriteLine($"selftest: phase1 pos {_sandbox.PlayerPosition} vel {_sandbox.PlayerVelocity} stick {_hub.GetGamepad(0).LeftStick}");

                // Hold stick up (Y-up world) until pickup — released only by the score check
                // or the frame budget, so slow cold-start frames cannot outrun the coin.
                _hub.InjectGamepad(0, new GamepadState
                {
                    Connected = true,
                    LeftStick = new float2(0, 1),
                });
                _stickFrames++;
                break;

            case 2: // VN via the console
                _submit("scene vn");
                Console.WriteLine("selftest: submitted 'scene vn'");
                Go(3);
                break;

            case 3: // walk the dialogue: accept, accept, choose, accept, accept → ending
                if (_vn.IsFinished)
                {
                    _hub.ClearInjected();
                    Console.WriteLine($"selftest: ending reached — '{_vn.Ending}'");
                    Go(4);
                    break;
                }

                if (_frames > 2700)
                {
                    _hub.ClearInjected();
                    Console.WriteLine("selftest: FAIL — no ending reached within 2700 frames");
                    Environment.ExitCode = 1;
                    Go(4);
                    break;
                }

                WalkStory();
                break;

            case 4: // wrap up through the console
                _submit("stats");
                Console.WriteLine("selftest: submitted 'stats'");
                Go(5);
                _wait = 15;
                break;

            case 5:
                _submit("quit");
                Console.WriteLine("selftest: submitted 'quit'");
                Console.WriteLine("selftest: complete");
                Go(6);
                break;

            default:
                break; // done: the main loop exits via the quit command
        }
    }

    // One input action per few frames: choices need a DpadDown move + A confirm;
    // plain nodes advance on Space (first press completes the typewriter, second advances).
    void WalkStory()
    {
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

    static GamepadState Pad(GamepadButton button, bool down)
    {
        var state = new GamepadState { Connected = true };
        state.SetButton(button, down);
        return state;
    }

    void Go(int phase)
    {
        _phase = phase;
        _frames = 0;
        _wait = 0;
    }
}
