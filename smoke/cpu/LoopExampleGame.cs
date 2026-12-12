/*
 * LoopExampleGame — the game-author experience, end to end.
 *
 * A game is a class: derive, override the verbs, run it. This example drives
 * three headless frames so it can live in the smoke set; the real entry point
 * is the one commented line — or, in a normal project, no Main at all (the
 * generator emits it from the single Game subclass).
 */
#:project ../../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj

using AmoyFeels;

// The game's whole entry point (generated in a real project):
//   return Game.Run<LoopExampleGame>(args);
// Here we run three headless frames to prove the experience, then exit.
var game = new LoopExampleGame();
game.RunFrames(3, 1f / 60f);
Console.WriteLine("LoopExampleGame OK (3 frames)");

// the game (types come after top-level statements)
public class LoopExampleGame : Game
{
    private int _score;

    public LoopExampleGame() : base("Loop Example", 1280, 720) { }

    protected override void Initialize()
    {
        // build your world here — window, renderer, time and settings are ready
    }

    protected override void FixedUpdate(float step)
    {
        // deterministic sim ticks, 60 per second
    }

    protected override void Update(TimeInfo time)
    {
        _score += 1; // the loop is already running — this is the game
    }

    protected override void Draw()
    {
        // all rendering lives here
    }
}
