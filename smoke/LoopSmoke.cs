/*
 * LoopSmoke
 *
 * The engine-loop contract, pinned: FixedUpdate (0..n) -> Update (1) -> Draw (1)
 * per frame, fixed-step math with the spiral cap, pause semantics, GameConfig
 * round-trip + tolerance, and one-press-one-action input edges. Prints
 * "LoopSmoke OK".
 */
#:project ../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj

using AmoyFeels;
using Brutal.GlfwApi;

var failures = 0;
void Require(bool ok, string what)
{
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok) failures++;
}


// ---- 1) ORDER: FixedUpdate (0..n) -> Update -> Draw, every frame ----
{
    var game = new ProbeGame();
    game.RunFrames(3, 1f / 30f);   // 30 fps into a 60 Hz fixed step = 2 steps per frame
    var expected = new List<string>();
    for (var f = 0; f < 3; f++) expected.AddRange(["fixed", "fixed", "update", "draw"]);
    Require(game.Calls.SequenceEqual(expected),
        "order is fixed,fixed,update,draw per frame at 30fps x 60Hz (sequence exact)");
    Require(game.FixedSteps == 6, "6 fixed steps over 3 frames (2 per frame)");
}

// ---- 2) fixed-step math: 60 Hz at 30 fps = 2 steps/frame; spiral cap honored ----
{
    var game = new ProbeGame();
    game.RunFrames(1, 1f / 30f);
    Require(game.FixedSteps == 2, "1/30s delta = exactly 2 fixed steps");

    game = new ProbeGame();
    game.RunFrames(1, 2.0f);   // a huge stall: clock clamps to MaxDelta 0.25 -> 15 pending
    Require(game.FixedSteps == 8, "spiral-of-death cap: 2s stall runs exactly MaxStepsPerTick (8)");
}

// ---- 3) pause semantics: gameplay paused -> FixedUpdate/Update see 0, Draw lives ----
{
    var game = new ProbeGame();
    game.RunFrames(1, 1f / 60f);
    game.PauseGameplay();
    var before = game.FixedSteps;
    game.RunFrames(2, 1f / 60f);
    Require(game.FixedSteps == before, "paused clock: zero fixed steps");
    Require(game.UpdateDeltas.TakeLast(2).All(d => d == 0f), "paused clock: Update sees Delta == 0");
    Require(game.Calls.TakeLast(4).SequenceEqual(["update", "draw", "update", "draw"]),
        "paused clock: Draw keeps running (Update still runs, zeroed)");
}

// ---- 4) GameConfig: round-trip, first-run write, corrupt tolerance ----
{
    var dir = Path.Combine(Path.GetTempPath(), "loopsmoke-config-" + Guid.NewGuid().ToString("N"));
    var defaults = new GameConfig { WindowMode = WindowMode.Windowed, Width = 800, Height = 600, Vsync = true };
    var first = GameConfigStore.Load("LoopSmoke", defaults, dir);
    Require(File.Exists(GameConfigStore.FilePath("LoopSmoke", dir)), "first run writes the file");
    Require(first.Width == 800 && first.Height == 600, "first run keeps the ship defaults");

    var saved = new GameConfig { WindowMode = WindowMode.BorderlessFullscreen, Width = 1920, Height = 1080, Vsync = false };
    GameConfigStore.Save("LoopSmoke", saved, dir);
    var loaded = GameConfigStore.Load("LoopSmoke", defaults, dir);
    Require(loaded.WindowMode == WindowMode.BorderlessFullscreen && loaded.Width == 1920
            && loaded.Height == 1080 && !loaded.Vsync,
        "save -> load round-trip is exact");

    File.WriteAllText(GameConfigStore.FilePath("LoopSmoke", dir), "width=banana\nwindow_mode=???\ngarbage line\nvsync=1\n");
    var tolerant = GameConfigStore.Load("LoopSmoke", defaults, dir);
    Require(tolerant.Width == 800, "corrupt width falls back to the default");
    Require(tolerant.WindowMode == WindowMode.Windowed, "corrupt window_mode falls back to the default");
    Require(tolerant.Vsync, "valid vsync=1 line still reads");
    Directory.Delete(dir, true);
}

// ---- 5) input edges: Pressed fires once per key-down cycle ----
{
    var input = new GameInput();
    input.Hub.InjectKey(GlfwKey.A, true);
    input.Poll();
    Require(input.Pressed(GlfwKey.A) && input.Held(GlfwKey.A) && !input.Released(GlfwKey.A),
        "key down: Pressed + Held on the first frame");
    input.Poll();
    Require(!input.Pressed(GlfwKey.A) && input.Held(GlfwKey.A),
        "held key: Pressed does not repeat (one press = one action)");
    input.Hub.InjectKey(GlfwKey.A, false);
    input.Poll();
    Require(!input.Held(GlfwKey.A) && input.Released(GlfwKey.A),
        "key up: Released fires exactly once");
    input.Poll();
    Require(!input.Released(GlfwKey.A), "Released does not repeat");
}

if (failures > 0)
{
    Console.WriteLine($"LoopSmoke FAIL ({failures} checks)");
    Environment.Exit(1);
}

Console.WriteLine("LoopSmoke OK");

// the instrumented game (types come after top-level statements)
sealed class ProbeGame : Game
{
    public ProbeGame() : base("Probe") { }
    public readonly List<string> Calls = [];
    public readonly List<float> UpdateDeltas = [];
    public int FixedSteps;

    protected override void FixedUpdate(float step) { Calls.Add("fixed"); FixedSteps++; }
    protected override void Update(TimeInfo time) { Calls.Add("update"); UpdateDeltas.Add(time.Delta); }
    protected override void Draw() { Calls.Add("draw"); }

    public void PauseGameplay() => Gameplay.Paused = true;
}
