using System.Globalization;
using AmoyFeels;

namespace AmoyFeels.Examples;

/// <summary>
/// The "a game is a class" proof: this project has NO Program.cs and NO hand-written
/// Main — <c>AmoyFeels.Generator</c> emits the entry point from this single
/// <see cref="Game"/> subclass. Run with <c>--settings-demo</c> to open the engine's
/// settings screen; set <c>AMOYFEELS_SHOT=&lt;path.png&gt;</c> to capture it and exit.
/// </summary>
public sealed class LoopExample : Game
{
    private FrameCapture? _capture;
    private string? _shotPath;

    public LoopExample()
        : base("AmoyFeels Loop Example", 800, 600, resizable: true)   // room for the settings panel
    {
    }

    protected override void Initialize()
    {
        Console.WriteLine(FormattableString.Invariant(
            $"initialized: {Config.Width}x{Config.Height} vsync={Config.Vsync}"));

        _shotPath = Environment.GetEnvironmentVariable("AMOYFEELS_SHOT");

        // the mixer's player-facing rows — the game picks what the player tweaks
        // (this is the whole audio-settings integration):
        var music = Audio.CreateBus("music");
        var sfx = Audio.CreateBus("sfx");
        Audio.CreateBus("steps", sfx);   // in the tree, but not player-facing — stays hidden
        music.Gain = 0.6f;
        sfx.Gain = 0.8f;
        Settings.ShowAudioBuses(music, sfx);

        if (Args.Contains("--settings-demo"))
            Settings.Toggle();   // the one-liner integration, live
    }

    protected override void FixedUpdate(float step)
        => Console.WriteLine(FormattableString.Invariant($"fixed {step:0.000}s"));

    protected override void Update(TimeInfo time)
    {
        Console.WriteLine(FormattableString.Invariant($"update #{time.Frame} dt={time.Delta:0.000}s"));

        // the documented one-liner:
        if (Input.Pressed(Key.P))
            Settings.Toggle();

        // screenshot seam: DrawOverlay captured the previous frame (overlay included);
        // a FrameCapture is valid after EndFrame — the next Update is exactly that
        if (_capture is { } capture)
        {
            capture.SavePng(_shotPath!);
            Console.WriteLine("shot saved: " + _shotPath);
            Window.RequestClose();
            return;
        }

        if (time.Frame >= (_shotPath is null ? 5 : 12))
            Window.RequestClose();
    }

    protected override void Draw()
        => Console.WriteLine("draw");

    protected override void DrawOverlay()
    {
        // capture at the end of a frame with the settings overlay visible — the
        // last word is exactly where capture triggers live
        if (_shotPath is not null && _capture is null && Settings.Visible)
            _capture = Renderer.CaptureFrame();
    }
}
