using AmoyFeels;

namespace AmoyFeelsStarter;

/// <summary>
/// A game is a class. This is the whole game: no Program.cs (the entry point is
/// generated), no loop (the engine's FixedUpdate → Update → Draw heartbeat runs it).
/// See docs/guides/PLAIN-VS-ECS.md when the entity count grows.
/// </summary>
public sealed class AmoyFeelsStarterGame : Game
{
    private OrthoCamera2D _camera = null!;
    private ShapeBatch _shapes = null!;
    private (FontAtlas Font, Texture2D Tex) _text;

    // the debug screenshot seam: AMOYFEELS_SHOT=/path/out.png dotnet run
    private string? _shotPath;
    private FrameCapture? _shot;
    private int _frames;

    public AmoyFeelsStarterGame()
        : base("AmoyFeels Starter", 1280, 720, resizable: true)
    {
    }

    protected override void Initialize()
    {
        _camera = new OrthoCamera2D
        {
            Position = new float2(640, 360),
            Zoom = 1f,
            PixelPerfect = false,
            ViewSize = new float2(1280, 720),
        };
        _shapes = new ShapeBatch(Renderer);

        // Text needs a font atlas texture, warmed up BEFORE the first frame
        // (textures may not be created inside an open frame — engine rule).
        var path = SystemFont.FindSystemFont() ?? throw new InvalidOperationException("No system font found.");
        var font = new FontAtlas(path, 16);
        _text = (font, Renderer.CreateTexture2D(font.Width, font.Height, font.Rgba));

        _shotPath = Environment.GetEnvironmentVariable("AMOYFEELS_SHOT");
    }

    protected override void Update(TimeInfo time)
    {
        // game logic lives here — plain classes now, World/Query when the count grows
        _frames++;
        if (Input.Pressed(Key.F1)) Settings.Toggle();

        if (_shot is not null)
        {
            _shot.SavePng(_shotPath!);
            Window.RequestClose();
            _shot = null;
        }
    }

    protected override void Draw()
    {
        Renderer.Begin2D(_camera);
        _shapes.Circle(new float2(640, 330), 48, new Color(0.97f, 0.78f, 0.28f), 32, layer: 1);
        DrawText("Hello from AmoyFeels!", new float2(500, 430), new Color(0.8f, 0.9f, 1f));
        Renderer.End2D();

        // capture a frame once the scene is warm (saved on the next Update)
        if (_shotPath is not null && _shot is null && _frames == 30) _shot = Renderer.CaptureFrame();
    }

    /// <summary>Text glue (Y-down layout flipped onto the Y-up world). The engine
    /// surface is expected to grow DrawText/DrawRect helpers; until then this is
    /// the minimal honest version.</summary>
    private void DrawText(string text, float2 topLeft, Color color)
    {
        var layout = TextLayout.Layout(_text.Font, text, new float2(0, 0), 0, color);
        foreach (var q in layout.Quads)
        {
            Renderer.DrawSprite(_text.Tex, new Sprite2D
            {
                Position = new float2(topLeft.X + q.Position.X, topLeft.Y - q.Position.Y),
                Size = q.Size,
                Color = q.Color,
                UvMin = q.UvMin,
                UvMax = q.UvMax,
                Layer = 2,
            });
        }
    }
}
