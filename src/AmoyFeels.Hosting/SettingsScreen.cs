using AmoyFeels.UI;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// The engine's standard player settings screen — the frontend for the BASIC platform
/// config (<see cref="GameConfig"/>: window mode, resolution, vsync). A game does not
/// build one; the owned loop creates and drives it. The whole integration is one line:
/// <code>if (Input.Pressed(Key.P)) Settings.Toggle();</code>
/// LESS IS BETTER: basic platform facts — plus, by game opt-in, the mixer's
/// player-facing audio rows (the FIRST feature settings: volumes are live and persist
/// through <c>SettingsAppliers.BindMixer</c>; see <see cref="ShowAudioBuses"/>). Other
/// feature settings are feature-owned and arrive with their feature.
/// </summary>
/// <remarks>
/// Behaviour, chosen to be the simplest honest thing: <b>Apply</b> applies the pending
/// choices live (window, vsync) and writes the settings file; <b>Done</b> (or the cancel
/// edge — Esc / gamepad B) hides the screen and DISCARDS unapplied changes — the next
/// <see cref="Show"/> re-reads the saved config. While visible, the game's Update keeps
/// running; check <see cref="Visible"/> to pause gameplay (the game's Draw output sits
/// UNDER this overlay). The audio rows are LIVE and sit outside the Apply/Done contract:
/// hearing is instant, and persistence belongs to the mixer (<c>SettingsAppliers.BindMixer</c>).
/// </remarks>
public sealed class SettingsScreen
{
    /// <summary>The resolution presets the list offers.</summary>
    public static readonly (int W, int H)[] ResolutionPresets =
    [
        (1280, 720),
        (1600, 900),
        (1920, 1080),
        (2560, 1440),
    ];

    /// <summary>Focusable slots in tab order: 2 mode rows, 4 resolution rows, vsync,
    /// + 2 per audio row (gain slider, mute), Apply, Done.</summary>
    public int FocusableSlots => 9 + _audioRows.Count * 2;

    /// <summary>The most audio rows the screen ever shows — master plus this many buses.
    /// Register what the player tweaks; this is a settings page, not a mixer.</summary>
    public const int MaxAudioRows = 8;

    private readonly UiContext _ui;
    private readonly FocusGraph _focus = new();
    private readonly ActionMap _map = new();
    private readonly string _appName;
    private readonly string? _directory;
    private readonly GameConfig _config;
    private readonly Action<GameConfig>? _applyChanges;

    private readonly UiPanel _panel = new(float2.Zero, float2.Zero);
    private readonly UiLabel _title = new("SETTINGS", float2.Zero);
    private readonly UiLabel _modeHeading = new("WINDOW MODE", float2.Zero);
    private readonly UiLabel _resolutionHeading = new("RESOLUTION", float2.Zero);
    private readonly UiList _modeList = new(["Windowed", "Borderless fullscreen"], float2.Zero, float2.Zero);
    private readonly UiList _resolutionList;
    private readonly UiButton _vsyncButton = new("Vsync: On", float2.Zero, float2.Zero);
    private readonly UiButton _applyButton = new("Apply", float2.Zero, float2.Zero);
    private readonly UiButton _doneButton = new("Done", float2.Zero, float2.Zero);
    private readonly UiLabel _summary = new("", float2.Zero);
    private readonly UiLabel _audioHeading = new("AUDIO", float2.Zero);
    private readonly Audio? _mixer;
    private readonly List<AudioRow> _audioRows = [];

    /// <summary>One player-facing audio row: name label, live gain slider, live mute.</summary>
    sealed class AudioRow
    {
        public required Bus Bus;
        public required UiLabel Label;
        public required UiSlider Slider;
        public required UiButton MuteButton;
        public required Value<float> Gain;
        public required Value<bool> Muted;
    }

    private WindowMode _pendingMode;
    private int _pendingWidth;
    private int _pendingHeight;
    private readonly Value<bool> _pendingVsync = new(false);

    /// <summary>
    /// Creates the screen over any UI backend. Games use <c>Game.Settings</c> instead of
    /// calling this; the constructor form exists for tests and custom hosts.
    /// <paramref name="directory"/> overrides the settings file location (test seam).
    /// </summary>
    public SettingsScreen(
        UiContext ui,
        string appName,
        GameConfig config,
        Action<GameConfig>? applyChanges = null,
        Audio? audio = null,
        string? directory = null)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);
        ArgumentNullException.ThrowIfNull(config);

        _ui = ui;
        _appName = appName;
        _directory = directory;
        _config = config;
        _applyChanges = applyChanges;
        _mixer = audio;
        if (audio is not null)
        {
            // Rows mirror the mixer: external changes (game code, GameLink) flow back
            // into the widgets. The equal-value rule keeps this loop-free by construction.
            audio.TreeChanged += () =>
            {
                foreach (var row in _audioRows)
                {
                    row.Gain.Current = row.Bus.Gain;
                    row.Muted.Current = row.Bus.Mute;
                }
            };
        }

        FocusGraph.BindUiDefaults(_map);

        string[] resolutions = new string[ResolutionPresets.Length];
        for (var i = 0; i < ResolutionPresets.Length; i++)
            resolutions[i] = ResolutionPresets[i].W + " x " + ResolutionPresets[i].H;
        _resolutionList = new UiList(resolutions, float2.Zero, float2.Zero);

        _modeList.OnActivated += i => _pendingMode = i == 0 ? WindowMode.Windowed : WindowMode.BorderlessFullscreen;
        _resolutionList.OnActivated += i =>
        {
            _pendingWidth = ResolutionPresets[i].W;
            _pendingHeight = ResolutionPresets[i].H;
        };
        _vsyncButton.BindToggle(_pendingVsync);
        _pendingVsync.Changed(v => _vsyncButton.Text = v ? "Vsync: On" : "Vsync: Off");
        _vsyncButton.Text = _pendingVsync.Current ? "Vsync: On" : "Vsync: Off";
        _applyButton.OnActivated += Apply;
        _doneButton.OnActivated += Hide;

        SyncFromConfig();
    }

    /// <summary>True while the screen is open (the game's Draw sits under it).</summary>
    public bool Visible { get; private set; }

    /// <summary>Diagnostic: the focused control slot this frame (tab order = <see cref="FocusableSlots"/>).</summary>
    public int FocusedSlot => _focus.FocusedIndex;

    /// <summary>The pending (not yet applied) choices — read-only view for tests and tooling.</summary>
    public (WindowMode Mode, int Width, int Height, bool Vsync) Pending =>
        (_pendingMode, _pendingWidth, _pendingHeight, _pendingVsync.Current);

    /// <summary>Opens the screen, re-reading the saved config (unapplied changes are gone).</summary>
    public void Show()
    {
        SyncFromConfig();
        _focus.SetItems(0);   // opening the screen focuses the first control
        Visible = true;
    }

    /// <summary>Hides the screen, discarding unapplied changes.</summary>
    public void Hide() => Visible = false;

    /// <summary>Opens when closed, closes when open.</summary>
    public void Toggle()
    {
        if (Visible)
            Hide();
        else
            Show();
    }

    /// <summary>
    /// Adds the player-facing audio rows: the master volume (always) plus one row per
    /// registered bus — name label, gain slider and a mute toggle — all LIVE (the
    /// mixer's own semantics: playing voices follow instantly; persistence belongs to
    /// <c>SettingsAppliers.BindMixer</c>). The game decides what the player tweaks:
    /// <code>Settings.ShowAudioBuses(music, sfx, ui);</code>
    /// Call once, before the first frame.
    /// </summary>
    /// <exception cref="InvalidOperationException">The mixer was not passed to the
    /// constructor, or the rows were already added.</exception>
    /// <exception cref="ArgumentException">A bus is null, is master (its row is automatic),
    /// belongs to another mixer, or the screen would exceed <see cref="MaxAudioRows"/>.</exception>
    public void ShowAudioBuses(params Bus[] buses)
    {
        ArgumentNullException.ThrowIfNull(buses);
        if (_mixer is null)
            throw new InvalidOperationException(
                "AmoyFeels.SettingsScreen: audio rows need the mixer — pass the Audio to the constructor (Game.Settings does).");
        if (_audioRows.Count > 0)
            throw new InvalidOperationException(
                "AmoyFeels.SettingsScreen: ShowAudioBuses was already called — the audio rows are fixed at startup.");
        if (1 + buses.Length > MaxAudioRows)
            throw new ArgumentException(
                $"AmoyFeels.SettingsScreen: register what the player tweaks — at most {MaxAudioRows - 1} buses plus master.", nameof(buses));

        // Validate everything BEFORE building anything (a refused call changes nothing).
        foreach (var bus in buses)
        {
            ArgumentNullException.ThrowIfNull(bus);
            if (ReferenceEquals(bus, _mixer.Master))
                throw new ArgumentException("AmoyFeels.SettingsScreen: master gets its own row automatically.", nameof(buses));
            if (!_mixer.Buses.Contains(bus))
                throw new ArgumentException($"AmoyFeels.SettingsScreen: bus '{bus.Name}' is not in this mixer.", nameof(buses));
        }

        AddAudioRow(_mixer.Master);
        foreach (var bus in buses)
            AddAudioRow(bus);
    }

    void AddAudioRow(Bus bus)
    {
        var gain = new Value<float>(bus.Gain);
        var muted = new Value<bool>(bus.Mute);
        var slider = new UiSlider(float2.Zero, float2.Zero, 0f, 1f, 0.05f, bus.Gain);
        slider.BindValue(gain);
        gain.Changed(v => bus.Gain = v);   // live: playing voices follow
        var muteButton = new UiButton(bus.Mute ? "Mute: On" : "Mute: Off", float2.Zero, float2.Zero);
        muteButton.BindToggle(muted);
        muted.Changed(v =>
        {
            bus.Mute = v;
            muteButton.Text = v ? "Mute: On" : "Mute: Off";
        });
        _audioRows.Add(new AudioRow
        {
            Bus = bus,
            Label = new UiLabel(bus.Name, float2.Zero),
            Slider = slider,
            MuteButton = muteButton,
            Gain = gain,
            Muted = muted,
        });
    }

    /// <summary>
    /// One UI frame: samples input, updates and draws the widgets — called by the owned
    /// loop after the game's <c>Draw</c> while <see cref="Visible"/>. The camera must map
    /// the viewport 1:1 in pixels (the loop passes exactly that).
    /// </summary>
    public void Frame(in OrthoCamera2D camera, InputHub hub, int2 viewportSize)
    {
        if (!Visible)
            return;

        _ui.ViewportSize = viewportSize;
        Layout(viewportSize);
        _focus.SetItems(FocusableSlots);

        _ui.BeginFrame(camera, hub, _map, _focus);

        _modeList.Update(_ui);
        _resolutionList.Update(_ui);
        _vsyncButton.Update(_ui);
        foreach (var row in _audioRows)
        {
            row.Slider.Update(_ui);
            row.MuteButton.Update(_ui);
        }
        _applyButton.Update(_ui);
        _doneButton.Update(_ui);

        // The cancel edge closes the screen (Esc / gamepad B) — one press, one close.
        if (_ui.CancelEdge && !_ui.CancelConsumed)
        {
            _ui.CancelConsumed = true;
            Hide();
        }

        _ui.UpdateFocus(_focus);
        DrawWidgets();
        _ui.EndFrame();
    }

    // Layout: a fixed-size panel centred in the viewport, in viewport pixels (Y-up).
    // Positions are recomputed every frame — windows resize.
    private void Layout(int2 viewport)
    {
        const float panelW = 460f;
        const float rowH = 36f;
        // The audio block (heading + rows) pushes Apply/Done/summary down; without
        // registered buses the screen keeps its original 400px layout exactly.
        var shift = _audioRows.Count > 0 ? 32f + _audioRows.Count * rowH : 0f;
        var panelH = 400f + shift;
        var left = (viewport.X - panelW) * 0.5f;
        var top = (viewport.Y + panelH) * 0.5f;   // top-left corner, Y-up

        _panel.Position = new float2(left, top);
        _panel.Size = new float2(panelW, panelH);
        _title.Position = new float2(left + 24f, top - 30f);
        _modeHeading.Position = new float2(left + 24f, top - 66f);
        _resolutionHeading.Position = new float2(left + 246f, top - 66f);
        _modeList.Position = new float2(left + 24f, top - 84f);
        _modeList.ItemSize = new float2(190f, 34f);
        _resolutionList.Position = new float2(left + 246f, top - 84f);
        _resolutionList.ItemSize = new float2(190f, 34f);
        _vsyncButton.Position = new float2(left + 24f, top - 240f);
        _vsyncButton.Size = new float2(190f, 38f);
        if (_audioRows.Count > 0)
        {
            _audioHeading.Position = new float2(left + 24f, top - 288f);
            for (var i = 0; i < _audioRows.Count; i++)
            {
                var row = _audioRows[i];
                var ry = top - 308f - i * rowH;
                row.Label.Position = new float2(left + 24f, ry + 6f);
                row.Slider.Position = new float2(left + 110f, ry);
                row.Slider.Size = new float2(190f, 30f);
                row.MuteButton.Position = new float2(left + 316f, ry);
                row.MuteButton.Size = new float2(116f, 30f);
            }
        }
        _applyButton.Position = new float2(left + 24f, top - 306f - shift);
        _applyButton.Size = new float2(190f, 42f);
        _doneButton.Position = new float2(left + 246f, top - 306f - shift);
        _doneButton.Size = new float2(190f, 42f);
        _summary.Position = new float2(left + 24f, top - 372f - shift);
    }

    private void DrawWidgets()
    {
        // Dark scrim so the overlay reads over any game scene, then the panel.
        _ui.DrawQuad(new float2(0f, 0f), new float2(_ui.ViewportSize.X, _ui.ViewportSize.Y),
            new float4(0f, 0f, 0f, 0.55f));
        _panel.Draw(_ui);
        _title.Draw(_ui);
        _modeHeading.Draw(_ui);
        _resolutionHeading.Draw(_ui);

        _modeList.Draw(_ui);
        _resolutionList.Draw(_ui);
        // (the vsync caption binds to _pendingVsync — no hand-refresh in the draw path)
        _vsyncButton.Draw(_ui);
        if (_audioRows.Count > 0)
        {
            _audioHeading.Draw(_ui);
            foreach (var row in _audioRows)
            {
                row.Label.Draw(_ui);
                row.Slider.Draw(_ui);
                row.MuteButton.Draw(_ui);
            }
        }
        _applyButton.Draw(_ui);
        _doneButton.Draw(_ui);

        _summary.Text = "current: " + (_pendingMode == WindowMode.BorderlessFullscreen ? "borderless" : "windowed")
            + " - " + _pendingWidth + " x " + _pendingHeight
            + " - vsync " + (_pendingVsync.Current ? "on" : "off");
        _summary.Draw(_ui);
    }

    private void SyncFromConfig()
    {
        _pendingMode = _config.WindowMode;
        _pendingWidth = _config.Width;
        _pendingHeight = _config.Height;
        _pendingVsync.Current = _config.Vsync;
    }

    /// <summary>Applies the pending choices live and persists them (the Apply button).</summary>
    private void Apply()
    {
        _config.WindowMode = _pendingMode;
        _config.Width = _pendingWidth;
        _config.Height = _pendingHeight;
        _config.Vsync = _pendingVsync.Current;
        _applyChanges?.Invoke(_config);
        GameConfigStore.Save(_appName, _config, _directory);
    }
}
