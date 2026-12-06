using System.Globalization;
using AmoyFeels;

namespace AmoyFeels.Examples;

/// <summary>
/// The "a game is a class" proof: this project has NO Program.cs and NO hand-written
/// Main — <c>AmoyFeels.Generator</c> emits the entry point from this single
/// <see cref="Game"/> subclass. The game closes itself after a few seconds so the
/// example exits cleanly when run.
/// </summary>
public sealed class LoopExample : Game
{
    public LoopExample()
        : base("AmoyFeels Loop Example", 640, 360, resizable: true)
    {
    }

    protected override void Initialize()
        => Console.WriteLine(FormattableString.Invariant(
            $"initialized: {Config.Width}x{Config.Height} vsync={Config.Vsync}"));

    protected override void FixedUpdate(float step)
        => Console.WriteLine(FormattableString.Invariant($"fixed {step:0.000}s"));

    protected override void Update(TimeInfo time)
    {
        Console.WriteLine(FormattableString.Invariant($"update #{time.Frame} dt={time.Delta:0.000}s"));
        // self-close so the example exits on its own (runfile-trap friendly)
        if (time.Frame >= 5)
            Window.Native.ShouldClose = true;
    }

    protected override void Draw()
        => Console.WriteLine("draw");
}
