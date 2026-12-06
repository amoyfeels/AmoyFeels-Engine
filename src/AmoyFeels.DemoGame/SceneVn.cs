// SceneVn — the visual-novel proof scene (hi-res art, Linear filtering).
//
// Proves: painted-style background from translucent quads, soft "portrait" compositing,
// alpha blending, large bilinear text with typewriter reveal, and choices navigated by
// keyboard AND gamepad through FocusGraph/ActionMap. One branching dialogue graph with
// two endings (AmoyFeels.Story).
//
// Story walking is done by DialogueRunner (Advance/Select); this scene only MIRRORS the
// current node id so it can show the speaker name (the runner exposes text, not ids).

using AmoyFeels.UI;

using AmoyFeels;
namespace AmoyFeels.DemoGame;

sealed class SceneVn : IDemoScene
{
    const float PanelLeft = 80f;
    const float PanelTop = 250f;   // Y-up world: top edge of the dialogue body area
    const float BodyWidth = 980f;

    readonly Renderer _renderer;
    readonly InputHub _hub;
    readonly ActionMap _map;
    readonly FocusGraph _focus = new();
    readonly UiContext _ui;
    readonly UiList _choiceList;
    readonly AmoyFeels.AudioPlayer? _audio;
    readonly AmoyFeels.SoundHandle _blip;
    readonly AmoyFeels.Bus? _bus;

    void PlayBlip()
    {
        if (_audio is not null && _bus is not null)
            _audio.Play(_blip, 1f, _bus);
    }

    readonly OrthoCamera2D _camera = new()
    {
        Position = new float2(640, 360),
        Zoom = 1,
        PixelPerfect = false, // painted art: smooth scaling, not pixel-snapped
        ViewSize = new float2(1280, 720),
    };

    readonly FontAtlas _bodyFont;
    readonly FontAtlas _nameFont;
    readonly Texture2D _bodyText;
    readonly Texture2D _nameText;
    readonly Texture2D _gradient;
    readonly Texture2D _glow;
    readonly Texture2D _white;

    readonly DialogueGraph _graph = new();
    readonly DialogueRunner _runner;
    string _currentNodeId = "start";
    string _ending = "";
    int _shownChoiceCount;

    public SceneVn(Renderer renderer, InputHub hub, ActionMap map, AmoyFeels.AudioPlayer? audio, string fontPath, AmoyFeels.Bus? bus = null)
    {
        _renderer = renderer;
        _hub = hub;
        _map = map;
        _audio = audio;
        _bus = bus;
        _blip = audio is null ? default : audio.LoadTone(880, 0.06f, 0.3f);

        // Large, smooth text: Linear filtering is the whole point of this scene.
        _bodyFont = new FontAtlas(fontPath, 30);
        _nameFont = new FontAtlas(fontPath, 22);
        _gradient = renderer.CreateTexture2D(256, 256,
            Art.Gradient(256, new float4(0.16f, 0.18f, 0.38f, 1), new float4(0.72f, 0.52f, 0.52f, 1), new float4(0.98f, 0.72f, 0.52f, 1)));
        _glow = renderer.CreateTexture2D(128, 128, Art.Glow(128));
        _white = renderer.CreateTexture2D(4, 4, Art.White());
        _bodyText = renderer.CreateTexture2D(_bodyFont.Width, _bodyFont.Height, _bodyFont.Rgba);
        _nameText = renderer.CreateTexture2D(_nameFont.Width, _nameFont.Height, _nameFont.Rgba);

        // 4 nodes, one branching choice, two endings.
        _graph.Add(new DialogueNode("start",
            "The tide is out, and the evening light is turning the cliffs to gold. Mira watches you approach.",
            "Narrator", nextNodeId: "ask"));
        _graph.Add(new DialogueNode("ask",
            "You came back after all. Will you stay a while, or must you go before dark?",
            "Mira",
            [new Choice("Stay a while", "stay"), new Choice("Head back before dark", "leave")]));
        _graph.Add(new DialogueNode("stay",
            "Then let us sit. The waves will keep the time for us, and the world can wait one evening.",
            "Mira", nextNodeId: null)); // ending A
        _graph.Add(new DialogueNode("leave",
            "Safe travels, then. I will keep the light on, in case the road brings you back to us.",
            "Mira", nextNodeId: null)); // ending B

        _runner = new DialogueRunner(_graph) { CharactersPerSecond = 45f };

        // Player-facing choice UI (AmoyFeels.UI): rows descend from the panel floor.
        _ui = new UiContext(renderer, _nameFont);
        _ui.Theme = new UiTheme
        {
            PanelColor = new float4(0.11f, 0.13f, 0.22f, 0.88f),
            PanelBorderColor = new float4(0.92f, 0.70f, 0.42f, 0.95f),
            TextColor = new float4(0.90f, 0.90f, 0.94f, 1f),
            FocusColor = new float4(1f, 0.86f, 0.55f, 1f),
            ButtonColor = new float4(0.16f, 0.18f, 0.28f, 1f),
            ButtonFocusColor = new float4(0.28f, 0.30f, 0.42f, 1f),
            Padding = 10f,
            Spacing = 6f,
        };
        _choiceList = new UiList([], new float2(98, 126), new float2(BodyWidth - 40, 36));
        _choiceList.OnActivated += index =>
        {
            SelectChoice(index);
            PlayBlip();
        };
    }

    /// <summary>For the HUD and self-test: true once a branch resolved.</summary>
    public bool IsFinished => _runner.IsFinished;

    /// <summary>The choice text that led to the ending (empty before a branch).</summary>
    public string Ending => _ending;

    /// <summary>Short status line for the HUD.</summary>
    public string Status => _runner.IsFinished ? $"ending: {(_ending.Length > 0 ? _ending : "the end")}" : "story running";

    /// <summary>Choices awaiting a pick (0 when the typewriter is still running).</summary>
    public int PendingChoices => _runner.CurrentChoices.Length;

    /// <summary>Starts (or restarts) the story at the first node.</summary>
    public void Enter()
    {
        _currentNodeId = "start";
        _ending = "";
        _shownChoiceCount = 0;
        _runner.Start(_currentNodeId);
    }

    public void Update(float dt)
    {
        _runner.Update(dt);

        if (_runner.IsFinished)
        {
            if (_map.IsPressed("ui_accept"))
            {
                Enter();
                PlayBlip();
            }

            return;
        }

        // Choices are interactive through AmoyFeels.UI in Draw; while they are up the
        // story must not advance on accept (the choice list owns that edge).
        if (_runner.CurrentChoices.Length > 0)
            return;

        if (_map.IsPressed("ui_accept"))
            AdvanceStory();
    }

    public void Draw(Renderer r, bool acceptInput)
    {
        r.Begin2D(_camera);

        // ---- Layer 0-1: the "painted" backdrop (gradient sky, warm glow, horizon bands).
        Quad(r, new float2(640, 360), new float2(1360, 780), new float4(1, 1, 1, 1), 0, _gradient);
        Quad(r, new float2(920, 500), new float2(560, 560), new float4(1f, 0.82f, 0.55f, 0.35f), 1, _glow);
        Quad(r, new float2(640, 300), new float2(1360, 90), new float4(0.35f, 0.28f, 0.42f, 0.45f), 1);
        Quad(r, new float2(640, 255), new float2(1360, 60), new float4(0.22f, 0.18f, 0.30f, 0.55f), 1);

        // ---- Layer 2: the stylised portrait (soft quad composition, alpha composited).
        Quad(r, new float2(320, 400), new float2(430, 430), new float4(0.95f, 0.75f, 0.62f, 0.16f), 2, _glow);
        Quad(r, new float2(320, 235), new float2(200, 250), new float4(0.42f, 0.34f, 0.62f, 0.95f), 2);     // torso
        Quad(r, new float2(320, 415), new float2(150, 150), new float4(0.98f, 0.80f, 0.68f, 1f), 2, _glow); // head
        Quad(r, new float2(320, 492), new float2(178, 74), new float4(0.28f, 0.20f, 0.34f, 0.96f), 2);      // hair
        Quad(r, new float2(320, 348), new float2(120, 16), new float4(0.90f, 0.62f, 0.45f, 0.9f), 2);       // ribbon

        // ---- Layer 3: dialogue panel (bordered quads + accent line).
        Quad(r, new float2(640, 150), new float2(1160, 280), new float4(0.05f, 0.06f, 0.11f, 0.92f), 3);
        Quad(r, new float2(640, 150), new float2(1128, 248), new float4(0.11f, 0.13f, 0.22f, 0.88f), 3);
        Quad(r, new float2(640, 284), new float2(1160, 6), new float4(0.92f, 0.70f, 0.42f, 0.95f), 3);

        // ---- Layer 4: speaker name tag + typewriter body text.
        Quad(r, new float2(PanelLeft + 90, 262), new float2(240, 48), new float4(0.85f, 0.62f, 0.36f, 0.95f), 4);
        Text(r, _nameText, _nameFont, CurrentSpeaker(), new float2(PanelLeft + 22, 244), 220, new float4(0.10f, 0.08f, 0.12f, 1), 4);
        Text(r, _bodyText, _bodyFont, _runner.VisibleText, new float2(PanelLeft + 22, PanelTop), BodyWidth, new float4(0.94f, 0.93f, 0.88f, 1), 4);

        // ---- Layer 5: choices (only when fully revealed) or the ending card.
        if (_runner.IsFinished)
        {
            Text(r, _bodyText, _bodyFont, "The End", new float2(560, 500), 400, new float4(1f, 0.92f, 0.72f, 1), 5);
            Text(r, _nameText, _nameFont, _ending.Length > 0 ? $"you chose: {_ending}" : "", new float2(500, 452), 640, new float4(0.92f, 0.88f, 0.80f, 0.9f), 5);
            Text(r, _nameText, _nameFont, "press accept to restart", new float2(520, 414), 640, new float4(0.80f, 0.78f, 0.72f, 0.85f), 5);
        }
        else if (_runner.CurrentChoices.Length > 0)
        {
            DrawChoices(acceptInput);
        }

        r.End2D();
    }

    // ---- Story walk wrappers: DialogueRunner moves itself; these mirror the node id
    // ---- so the speaker name stays in sync (and centralise the blip).

    /// <summary>Draws the choice list through AmoyFeels.UI (gamepad focus + mouse hover).</summary>
    void DrawChoices(bool acceptInput)
    {
        var choices = _runner.CurrentChoices;
        if (_shownChoiceCount != choices.Length)
        {
            var items = new string[choices.Length];
            for (var i = 0; i < choices.Length; i++)
                items[i] = choices[i].Text;
            _choiceList.Items = items;
            _shownChoiceCount = choices.Length;
        }

        _focus.SetItems(choices.Length);
        _ui.ViewportSize = new int2(1280, 720); // design-grid camera (demo limitation noted)
        _ui.BeginFrame(_camera, _hub, _map, _focus);
        if (acceptInput)
            _choiceList.Update(_ui);
        _choiceList.Draw(_ui);
        if (acceptInput)
            _ui.UpdateFocus(_focus);
        _ui.EndFrame();
    }

    /// <summary>The mirrored node id (save games capture it; the runner hides ids).</summary>
    public string CurrentNodeId => _currentNodeId;

    /// <summary>Restores story position from a save (typewriter reveal restarts — v1 limit).</summary>
    public void RestoreStory(string nodeId, string ending)
    {
        if (string.IsNullOrEmpty(nodeId))
        {
            Enter();
            return;
        }

        _currentNodeId = nodeId;
        _ending = ending ?? "";
        _shownChoiceCount = 0;
        _runner.Start(nodeId);
    }

    void AdvanceStory()
    {
        if (_runner.Advance() && _graph.TryGet(_currentNodeId, out var node) && node.NextNodeId is { } next)
            _currentNodeId = next;
        PlayBlip();
    }

    void SelectChoice(int index)
    {
        if (_graph.TryGet(_currentNodeId, out var node) && node.Choices is { Length: > 0 } choices)
        {
            var picked = Math.Clamp(index, 0, choices.Length - 1);
            _ending = choices[picked].Text;
            if (_runner.Select(picked) && choices[picked].NextNodeId is { } next)
                _currentNodeId = next;
            _shownChoiceCount = 0;
        }
    }

    string CurrentSpeaker() =>
        _graph.TryGet(_currentNodeId, out var node) ? node.Speaker : "";

    /// <summary>Draws a tinted quad (flat colour via the white texture unless given one).</summary>
    void Quad(Renderer r, float2 pos, float2 size, float4 color, int layer, Texture2D? texture = null) =>
        r.DrawSprite(texture ?? _white, new Sprite2D
        {
            Position = pos,
            Size = size,
            Color = color,
            Origin = new float2(0.5f, 0.5f),
            Layer = layer,
        });

    /// <summary>Draws laid-out text; TextLayout is +Y-DOWN, the world is Y-UP (flipped here).</summary>
    void Text(Renderer r, Texture2D tex, FontAtlas font, string text, float2 topLeft, float maxWidth, float4 color, int layer)
    {
        var layout = TextLayout.Layout(font, text, new float2(0, 0), maxWidth, color);
        foreach (var q in layout.Quads)
        {
            r.DrawSprite(tex, new Sprite2D
            {
                Position = new float2(topLeft.X + q.Position.X, topLeft.Y - q.Position.Y),
                Size = q.Size,
                Color = q.Color,
                UvMin = q.UvMin,
                UvMax = q.UvMax,
                Layer = layer,
            });
        }
    }
}
