// AmoyFeels DemoGame — two proof scenes for the engine's thesis: ONE engine, EVERY 2D art style.
//
//   1 (or `scene vn`)       🎭 Visual-novel card  — hi-res "painted" art, Linear filtering,
//                           alpha compositing, big typewriter text, gamepad-navigable choices,
//                           a branching 4-node story with two endings (AmoyFeels.Story + AmoyFeels.Text).
//   2 (or `scene sandbox`)  🗺️ Pixel top-down sandbox — Nearest filtering, PixelPerfect camera,
//                           tiled ground, Box2D movement + coin SENSORS (AmoyFeels.Physics2D),
//                           camera follow, small pixel-font HUD text.
//
// Controls: 1/2/3 switch scenes · Esc pause menu (Resume/Save/Load/Quit) · ` console · F1 HUD · F2 stats · F3 stress bench.
// Console: scene <menu|vn|sandbox|stress>, stress <n|auto>, save <slot>, load <slot>, gravity <y>, spawn <n>,
//          stats, vsync <on|off>, time <scale>, panic <reason>, quit.
// Saves: ./saves/slot-N.asav (AmoyFeels.Save); the self-test wipes the folder when done.
// Movement (sandbox): WASD/arrows + gamepad left stick/dpad.
//
// Apple silicon: run through the Vulkan launcher (GLFW can't dlopen Homebrew's loader):
//   ./with-vulkan.sh dotnet run --project src/AmoyFeels.DemoGame
// NativeAOT check:
//   dotnet publish -c Release -r osx-arm64 -p:PublishAot=true
// Self-test (stdout-observable, exit 0):
//   ANVIL_SELFTEST=1 ./with-vulkan.sh dotnet run --project src/AmoyFeels.DemoGame

using System.Diagnostics;
using System.Globalization;
using AmoyFeels;
using AmoyFeels.DemoGame;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Abstractions;
using IOPath = System.IO.Path;

using var game = new Game();
game.Run();

/// <summary>The two scenes share this shape; the game routes update/draw/status to the active one.</summary>
interface IDemoScene
{
    void Enter();
    void Update(float dt);
    void Draw(Renderer renderer, bool acceptInput);
    string Status { get; }
}

sealed class Game : IDisposable
{
    AppWindow? _window;
    Renderer? _renderer;
    DebugOverlay? _overlay;
    ConsoleWindow? _console;
    InputHub? _hub;
    ActionMap? _map;
    AmoyFeels.Audio? _mixer;
    AmoyFeels.AudioPlayer? _audio;
    AmoyFeels.MusicPlayer? _music;
    string? _musicDir;
    string? _currentMusic;
    SceneVn? _vn;
    SceneSandbox? _sandbox;
    AssetWatcher? _watcher;
    ReloadRegistry? _reload;
    SceneMenu? _menu;
    PauseMenu? _pause;
    IDemoScene? _scene;
    Selftest? _selftest;
    SaveRegistry? _registry;
    SaveSlots? _slots;
    bool _swallowCancel;
    int _pauseOpenCooldown;
    bool _hudVisible = true;
    float _smoothedFps = 60f;
    SceneStress? _stress;
    PostFx? _postFx;          // F4: post-processing chain over the sandbox scene
    bool _postFxEnabled;
    readonly NerdPanel _nerd = new();
    bool _statsVisible;   // F2: the "stats for nerds" panel
    float _updateMs;      // Stopwatch split of the last frame (update vs draw)
    float _drawMs;

    // Time (AmoyFeels.Time): one real master + two independent game clocks. "gameplay"
    // is scaled and paused; "ui" is the second time that keeps menus animating while
    // gameplay freezes. Scenes consume the clocks' deltas directly (no TimeInfo bridge:
    // the scene API takes plain dt, so the struct is gone from the loop entirely).
    TimeSystem? _time;
    GameClock? _gameplay;
    GameClock? _ui;
    float _userTimeScale = 1f;
    float _hitStopUntil;
    int _lastScore;

    // Crash reporting (AmoyFeels.CrashLog): breadcrumbs + log tail land in plain-text
    // reports under ./crash-reports; the panic path is caught and banners, not fatal.
    CrashReporter? _crash;
    readonly Queue<string> _logTail = new();
    string? _panicMessage;
    string? _lastCrashReport;

    // GameLink (AmoyFeels.GameLink): localhost stats/console seam for the Panel tool and
    // agents. Commands arrive on the link's HTTP thread and are queued; the frame loop
    // pumps them (LinkOptions.Marshal) so every verb runs on the main thread exactly
    // like the in-game console's.
    LinkServer? _link;
    readonly Queue<Action> _linkQueue = new();

    // P1 editor panels: link-driven play/pause + update accounting. `pause`/`resume` set
    // _linkPaused, which the loop ORs into the gameplay clock's Paused drive (the pause
    // menu and the panel share the channel); `step` and live updates advance _gameUpdates.
    bool _linkPaused;
    long _gameUpdates;

    // Scene transitions (AmoyFeels.Feel): cover -> midpoint switch -> reveal, advanced on
    // the ui clock so they finish while gameplay is paused. Kind is set by `transition <kind>`.
    TransitionController? _transition;
    TransitionKind _transitionKind = TransitionKind.Fade;
    int _transitionMidpoints; // midpoints fired by the CURRENT transition (selftest asserts)

    // Panic banner assets (drawn in its own 2D pass on a fixed 1280x720 camera).
    SdfFont? _menuFont;
    Texture2D? _white;
    readonly OrthoCamera2D _bannerCamera = new()
    {
        Position = new float2(640, 360),
        Zoom = 1,
        PixelPerfect = false,
        ViewSize = new float2(1280, 720),
    };

    public void Run()
    {
        // Crash diagnostics are AUTO-ATTACHED by the AppWindow ctor (opt out:
        // AMOYFEELS_CRASHLOG=0) — reports in ./crash-reports with unclean-shutdown
        // detection and the heartbeat marker lifecycle. Only game-specific
        // configuration lives here: the log tail (the version rides the ctor args).
        _window = new AppWindow("AmoyFeels DemoGame — 2D", new int2(1280, 720), resizable: true,
            appName: "AmoyFeels DemoGame", appVersion: "0.1.0");
        _crash = CrashReporter.Current;
        _crash?.SetLogTail(() => string.Join('\n', _logTail));
        Trace("startup");

        _renderer = new Renderer(_window);

        // Audio is optional: a machine without an output device still runs the game
        // (the mixer's tree behaves identically — playback is simply silent).
        _mixer = new AmoyFeels.Audio();
        var musicBus = _mixer.CreateBus("music");
        _mixer.CreateBus("sfx");
        _mixer.CreateBus("ui");
        _audio = _mixer.Voices;
        _audio?.SetListener(new float3(0, 0, 0), new float3(0, 0, -1));
        _music = _mixer.Music;
        if (_music is not null)
        {
            try
            {
                // M7-2: music rides the mixer's "music" bus. Two procedural 2 s loops
                // are generated once at startup (./music/*.wav).
                _music.Target = musicBus;
                _musicDir = IOPath.Combine(Environment.CurrentDirectory, "music");
                Directory.CreateDirectory(_musicDir);
                File.WriteAllBytes(IOPath.Combine(_musicDir, "calm.wav"), Art.MusicWav("calm"));
                File.WriteAllBytes(IOPath.Combine(_musicDir, "upbeat.wav"), Art.MusicWav("upbeat"));
                PlayMusicTrack("calm", 1f); // the demo opens on the menu
                Log.Info("music: calm loop (menu)");
            }
            catch (Exception me)
            {
                Log.Warn($"music disabled: {me.Message}");
            }
        }
        else
        {
            Log.Warn("music disabled: no SDL_mixer device");
        }

        // The overlay owns the ImGui context + Vulkan backend; the console draws through it.
        _overlay = new DebugOverlay(_renderer, _window);
        _renderer.Overlay = _overlay;

        // Input: one hub (live GLFW capture + the injection seam) and one action map.
        _hub = new InputHub(_window);
        _map = new ActionMap();
        BindUiDefaults(_map);

        // Time (AmoyFeels.Time): real is the master clock; gameplay carries scale/pause/
        // hit-stop; ui keeps ticking so the pause menu animates while the world is frozen.
        _time = new TimeSystem();
        _gameplay = _time.Create("gameplay");
        _ui = _time.Create("ui");

        // Scenes share hub/map/audio. Both prove opposite ends of the style spectrum.
        var fontPath = SystemFont.FindSystemFont()
            ?? throw new InvalidOperationException("No system font found for AmoyFeels.");
        _vn = new SceneVn(_renderer, _hub, _map, _audio, fontPath, _mixer?.FindBus("ui"));
        _sandbox = new SceneSandbox(_renderer, _hub, _map, _audio, _mixer?.FindBus("sfx"), fontPath, _gameplay!, _ui!);
        _stress = new SceneStress(_renderer, _hub, _map, _time!.Real);

        // Save games: ./saves/slot-N.asav. Registry keys are registration ORDER —
        // see SaveState.cs; register exactly once per process, here at startup.
        _registry = SaveState.CreateRegistry();
        _slots = new SaveSlots(IOPath.Combine(Environment.CurrentDirectory, "saves"));

        // Player menus: the main menu is the first screen; the pause menu overlays scenes.
        _menuFont = new SdfFont(_renderer, fontPath, 20, SystemFont.FindEmojiFont());
        _white = _renderer.CreateTexture2D(4, 4, Art.White());
        _transition = new TransitionController { OverlayTexture = _white };
        _menu = new SceneMenu(_renderer, _hub, _map, _menuFont,
            onNewGame: () => TransitionTo("vn"),
            onSandbox: () => TransitionTo("sandbox"),
            onContinue: ContinueFromSave,
            onQuit: () => _window!.RequestClose(),
            canContinue: HasValidSlot);
        _pause = new PauseMenu(_renderer, _hub, _map, _menuFont,
            probeSlot: slot => _slots!.Get(slot),
            onResume: () => { _pause!.Close(); _pauseOpenCooldown = 3; },
            onSaveSlot: SaveToSlot,
            onLoadSlot: slot => { if (LoadFromSlot(slot)) _pause!.Close(); },
            onQuitToMenu: () => { _pause!.Close(); TransitionTo("menu"); },
            onQuitGame: () => _window!.RequestClose());

        // Both scenes build once at startup so their state can be captured even before
        // the player visits them (saves written from the menu or the VN pause).
        _vn.Enter();
        _sandbox.Enter();
        _scene = _menu;
        _scene.Enter();

        // In-game console (Brutal.ImGui.Abstractions): typed [TerminalAction] commands.
        _console = new ConsoleWindow();
        _console.DisableMessageFading();
        _console.Terminal.RegisterCommand(VolumeCommand);
        _console.Terminal.RegisterCommand(MusicCommand);
        _console.Terminal.RegisterCommand(SceneCommand);
        _console.Terminal.RegisterCommand(TransitionCommand);
        _console.Terminal.RegisterCommand(SaveCommand);
        _console.Terminal.RegisterCommand(LoadCommand);
        _console.Terminal.RegisterCommand(GravityCommand);
        _console.Terminal.RegisterCommand(SpawnCommand);
        _console.Terminal.RegisterCommand(StressCommand);
        _console.Terminal.RegisterCommand(StatsCommand);
        _console.Terminal.RegisterCommand(VsyncCommand);
        _console.Terminal.RegisterCommand(TimeCommand);
        _console.Terminal.RegisterCommand(PanicCommand);
        _console.Terminal.RegisterCommand(QuitCommand);
        _console.Terminal.RegisterCommand(FxCommand);
        _console.Terminal.RegisterCommand(ScreenshotCommand);
        _console.Terminal.OnOutput += (message, _) =>
        {
            _console.Print($"terminal: {message}");
            Console.WriteLine($"terminal: {message}"); // parse errors also reach stdout
        };
        _console.Print("AmoyFeels console ready — try: scene sandbox, spawn 5, stats"u8);

        // GameLink (AmoyFeels.GameLink): the Panel/agent seam — the SAME verb bodies the
        // console runs (the *Core methods), marshalled onto the main thread each frame.
        // Enabled policy: DEBUG builds on, Release off (LinkOptions.BuildDefaultEnabled);
        // AMOY_GAMELINK=0 disables, AMOY_GAMELINK=1 forces on.
        var linkEnv = Environment.GetEnvironmentVariable("AMOY_GAMELINK");
        var linkEnabled = linkEnv switch
        {
            "0" => false,
            "1" => true,
            _ => LinkOptions.BuildDefaultEnabled,
        };
        var linkVerbs = new VerbRegistry();
        linkVerbs.Register("stats", "stats", "Print fps, scene, story/coin state", _ => StatsCore());
        linkVerbs.Register("volume", "volume <master|music|sfx|ui> <0..1>", "Set a bus volume", a =>
        {
            var p = SplitArgs(a);
            return VolumeCore(p.Length > 0 ? p[0] : "master", p.Length > 1 ? p[1] : "1");
        });
        linkVerbs.Register("music", "music <off|calm|upbeat [fade]|queue <a b>|next|mode <single|queue|once>|fade <seconds>>", "Play music", a =>
        {
            return MusicCore(SplitArgs(a));
        });
        linkVerbs.Register("fx", "fx palette <0-3> | fx flash", "Effects", a =>
        {
            var p = SplitArgs(a);
            return FxCore(p.Length > 0 ? p[0] : "", p.Length > 1 ? p[1] : "");
        });
        linkVerbs.Register("transition", "transition <fade|wipeleft|wiperight|slideup>",
            "Preview a scene-transition kind", a =>
        {
            var p = SplitArgs(a);
            return TransitionCore(p.Length > 0 ? p[0] : "fade");
        });
        linkVerbs.Register("stress", "stress <n|auto|0>", "Stress field", a =>
        {
            var p = SplitArgs(a);
            return StressCore(p.Length > 0 ? p[0] : "2000");
        });
        linkVerbs.Register("scene", "scene <vn|sandbox|menu|stress>", "Switch scene (same seam as the in-game console)", a =>
        {
            var name = a.Length > 0 ? a : "vn";
            TransitionTo(name);
            return $"scene: switching to {name}";
        });
        linkVerbs.Register("watch", "watch <on|off>", "Hot-reload assets (player sprite, tilemap) on file change", a =>
        {
            var arg = (a ?? "").Trim();
            if (arg.Equals("on", StringComparison.OrdinalIgnoreCase)) return WatchCore(true);
            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase)) return WatchCore(false);
            return $"watch: {(_watcher is null ? "off" : "on")} (usage: watch <on|off>)";
        });
        linkVerbs.Register("screenshot", "screenshot [path]", "Save a PNG of the current frame", a => ScreenshotCore((a ?? "").Trim()));
        linkVerbs.Register("quit", "quit", "Close the game", _ => QuitCore());

        // P1 editor panels: time-control verbs over the REAL gameplay clock. pause/resume
        // drive the same per-frame channel the pause menu does (see _gameplay.Paused in the
        // loop); timescale feeds _userTimeScale, which the hit-stop logic restores to.
        TimeVerbs.Register(linkVerbs, new TimeControl
        {
            State = () => new TimeState
            {
                Paused = _linkPaused || _pause!.IsOpen,
                Scale = _userTimeScale,
                Updates = _gameUpdates,
                Total = _gameplay!.Total,
                TotalUnscaled = _gameplay!.TotalUnscaled,
            },
            SetPaused = v => _linkPaused = v,
            SetScale = v => _userTimeScale = v,
            Step = StepGameplay,
        });

        // P1 editor panels: world introspection — describers over the demo's scene
        // objects (the demo is ECS-free; ids are the sandbox's stable object indices).
        var inspect = new InspectRegistry();
        inspect.Register("Transform", id => ProbeDescribe(id, "Transform"),
            (id, field, value) => ProbeSet(id, "Transform", field, value));
        inspect.Register("Sprite2D", id => ProbeDescribe(id, "Sprite2D"),
            (id, field, value) => ProbeSet(id, "Sprite2D", field, value));
        inspect.Register("PhysicsBody", id => ProbeDescribe(id, "PhysicsBody"),
            (id, field, value) => ProbeSet(id, "PhysicsBody", field, value));

        _link = new LinkServer(new LinkOptions
        {
            Enabled = linkEnabled,
            Name = "AmoyFeels DemoGame",
            Version = "0.1.0",
            Marshal = a => { lock (_linkQueue) _linkQueue.Enqueue(a); },
        }, PollLinkStats, linkVerbs, PollWorldInfo, inspect, framePoll: CaptureLinkFrame);
        _link.Start();
        if (_link.Running)
            Console.WriteLine($"gamelink: http://127.0.0.1:{_link.Port}/ (token {_link.Token})");

        // Self-test hook (ANVIL_SELFTEST=1): real command lines + injected input, stdout-visible.
        if (Environment.GetEnvironmentVariable("ANVIL_SELFTEST") == "1")
        {
            _renderer.VerifySpriteProjectionOrientation(_window.Size.X, _window.Size.Y);
            Console.WriteLine("selftest: projection orientation OK (top -> NDC -1)");
            _selftest = new Selftest(_vn, _sandbox, cmd =>
            {
                Console.WriteLine($"selftest submit: {cmd}");
                _console.Submit(cmd);
            }, _hub, SceneName, () => _menu!.FocusedIndex, () => _pause!.IsOpen, slot => _slots!.PathFor(slot),
                () => _gameplay!.Delta, () => _ui!.Delta, () => _lastCrashReport,
                () => _time!.Real.TotalUnscaled,
                IOPath.Combine(Environment.CurrentDirectory, "crash-reports"), () => _renderer!.Stats);
            _selftest.AudioProbe = AudioSelftestProbe;
            _selftest.TransitionIsRunning = () => _transition!.IsRunning;
            _selftest.TransitionMidpoints = () => _transitionMidpoints;
            _selftest.TransitionTotalSeconds = () => _transition!.TotalSeconds;
        }

        // Screenshot mode (AMOYFEELS_SHOT=<path>): the agent entry point — settle on the
        // sandbox scene, capture one frame to the PNG and quit. The window hides right
        // after the surface exists (the smoke pattern), so the run never steals the screen.
        //   AMOYFEELS_SHOT=/tmp/x.png [AMOYFEELS_SCENE=vn|sandbox|stress] ./build/with-natives.sh dotnet run --project src/AmoyFeels.DemoGame
        var shotEnv = Environment.GetEnvironmentVariable("AMOYFEELS_SHOT");
        if (!string.IsNullOrWhiteSpace(shotEnv))
        {
            _shotPath = shotEnv;
            _window.SetVisible(false);
            var shotScene = Environment.GetEnvironmentVariable("AMOYFEELS_SCENE") ?? "sandbox";
            SwitchScene(shotScene);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"shot: mode on — {shotScene} scene, capturing to {shotEnv} after {_shotSeconds:F0}s"));
        }

        // Coin-pickup bot (AMOYFEELS_BOT=1): visible run — the sandbox scene self-drives
        // (seeks the nearest coin through the real input/physics/sensor path), pickups log
        // to the console, and the window closes ~1.5s after the last coin.
        if (_botMode)
        {
            SwitchScene("sandbox");
            Console.WriteLine("bot: mode on — sandbox scene, seeking coins");
        }

        // AppWindow.OnKey: (key, scancode, action, mods, windowIndex), raw GLFW action ints.
        _window.OnKey += (key, _, action, _, _) =>
        {
            if (action != 1)
                return;

            switch (key)
            {
                case Key.Escape:
                    // Esc closes the console while typing; gameplay Esc opens the pause
                    // menu via the ui_cancel action edge (gamepad B reaches it too).
                    if (_console is { IsOpen: true })
                    {
                        _console.Hide();
                        _swallowCancel = true; // this press must not also toggle pause
                    }

                    break;
                case Key.GraveAccent:
                    if (_console is { } console)
                    {
                        if (console.IsOpen)
                            console.Hide();
                        else
                            console.Show();
                    }

                    break;
                case Key.F1:
                    _hudVisible = !_hudVisible;
                    break;
                case Key.F2:
                    _statsVisible = !_statsVisible;
                    break;
                case Key.F3:
                    StartStressBenchmark();
                    break;
                case Key.F4:
                    _postFxEnabled = !_postFxEnabled;
                    if (_postFxEnabled && _postFx is null)
                    {
                        var fb = _window.FramebufferSize;
                        _postFx = new PostFx(_renderer!, Math.Max(1, fb.X), Math.Max(1, fb.Y));
                    }
                    break;
                case Key.Number1:
                    if (!_pause!.IsOpen)
                        TransitionTo("vn");
                    break;
                case Key.Number2:
                    if (!_pause!.IsOpen)
                        TransitionTo("sandbox");
                    break;
            }
        };

        var clock = Stopwatch.StartNew();

        while (!_window.ShouldClose)
        {
            var updateStart = Stopwatch.GetTimestamp();
            _window.PollEvents();
            _hub.Poll();
            _map.Update(_hub);
            // Hot reload (M8): asset changes are detected and reload handlers run at
            // frame start — outside BeginFrame/EndFrame, satisfying Renderer's
            // CreateTexture2D rule (see AssetWatcher's threading contract).
            _watcher?.Update();

            var realDelta = (float)clock.Elapsed.TotalSeconds;
            clock.Restart();
            _time!.Tick(realDelta);
            _music?.Update(_ui!.Delta); // M7-2: music fades advance on the ui clock
            _transition?.Update(_ui!.Delta); // M7-4: transitions too (they finish while paused)

            // GameLink verbs queued by the link's HTTP thread run here, on the main thread.
            while (true)
            {
                Action? linkAction = null;
                lock (_linkQueue) _linkQueue.TryDequeue(out linkAction);
                if (linkAction is null)
                    break;
                linkAction();
            }

            // The gameplay clock carries the user scale plus a coin hit-stop; the ui clock
            // is the second time that keeps menus alive while gameplay is frozen.
            if (_hitStopUntil > 0f)
            {
                if (_ui!.TotalUnscaled >= _hitStopUntil)
                    _hitStopUntil = 0f;
                _gameplay!.TimeScale = 0f;
            }
            else
            {
                _gameplay!.TimeScale = _userTimeScale;
            }

            _gameplay.Paused = _pause!.IsOpen || _linkPaused;
            if (_sandbox is { } sand && sand.Score > _lastScore)
            {
                _lastScore = sand.Score;
                _hitStopUntil = _ui!.TotalUnscaled + 0.08f; // coin pickup: brief freeze-frame
            }

            if (_time.Real.Delta > 0.0001f)
                _smoothedFps = _smoothedFps * 0.95f + (1f / _time.Real.Delta) * 0.05f;

            // Pause toggle: ui_cancel (Esc / gamepad B) pauses inside a scene; the
            // pause menu itself handles the way back out. The main menu stands alone.
            // A short cooldown after closing stops the cancel edge (whose raw-device and
            // ActionMap halves can land on neighbouring frames) from re-opening instantly.
            if (_pauseOpenCooldown > 0)
                _pauseOpenCooldown--;
            if (_swallowCancel)
                _swallowCancel = false;
            else if (_pauseOpenCooldown == 0 && !_pause!.IsOpen && _scene is not SceneMenu
                     && _console is not { IsOpen: true } && _map.IsPressed("ui_cancel"))
            {
                _pause.Open();
                Log.Info("paused");
            }

            if (_pause.IsOpen)
                _pause.Update(_ui!.Delta); // menus animate on the ui clock while gameplay is frozen
            else
            {
                var sceneDt = ReferenceEquals(_scene, _menu) ? _ui!.Delta : _gameplay!.Delta;
                if (!ReferenceEquals(_scene, _menu) && sceneDt > 0f)
                    _gameUpdates++; // `time`/step accounting: updates that advanced game time
                _scene!.Update(sceneDt);
            }
            _selftest?.Update(_time!.Real.Delta);

            // Live bot: when the sandbox bot collected everything, hold a moment so the
            // viewer sees the result, then close. Safety cap at 20s wall time.
            if (_botMode && ReferenceEquals(_scene, _sandbox))
            {
                _botDoneAt ??= _sandbox is { CoinsRemaining: 0 } ? Stopwatch.GetTimestamp() : null;
                if (_botDoneAt is { } done)
                {
                    if (Stopwatch.GetTimestamp() - done > Stopwatch.Frequency * 3 / 2)
                        _window.RequestClose();
                }
                else if (Stopwatch.GetTimestamp() - _runStart > Stopwatch.Frequency * 20)
                    _window.RequestClose();
            }

            var drawStart = Stopwatch.GetTimestamp();
            _renderer.BeginFrame(float4x4.Identity, float4x4.Identity); // 2D-only frame

            // F4: the post-FX chain over the sandbox scene — the scene renders into the
            // chain's target and the graded image is drawn into the frame; the overlays
            // below draw unprocessed on top of it.
            var fxChain = _postFxEnabled && ReferenceEquals(_scene, _sandbox) ? _postFx : null;
            if (fxChain is not null)
            {
                var fb = _window.FramebufferSize;
                if (fxChain.Width != fb.X || fxChain.Height != fb.Y)
                    fxChain.Resize(Math.Max(1, fb.X), Math.Max(1, fb.Y));
                _renderer.BeginTarget(fxChain.Scene);
                _scene!.Draw(_renderer, acceptInput: !_pause.IsOpen);
                _renderer.EndTarget();
                fxChain.Apply(
                    [
                        new PostFxEffect(PostFxKind.ColorGrade, PostFxParams.ColorGrade(0.02f, 1.06f, 1.12f, new float3(1f, 0.96f, 0.88f), 0.10f)),
                        new PostFxEffect(PostFxKind.Vignette, PostFxParams.Vignette(0.35f, 0.62f, 0.55f)),
                    ],
                    null);
            }
            else
            {
                _scene.Draw(_renderer, acceptInput: !_pause.IsOpen);
            }
            if (_pause.IsOpen)
                _pause.Draw(_renderer); // overlay pass: fixed 1280x720 camera
            if (_panicMessage is not null)
                DrawPanicBanner(_renderer);
            _transition?.Draw(_renderer, _bannerCamera); // M7-4: overlay above all game art

            // Debug UI (inside the ImGui frame that Renderer.BeginFrame opened).
            if (_hudVisible && _overlay is { } overlay)
            {
                overlay.Begin("AmoyFeels — HUD");
                overlay.Text(string.Create(CultureInfo.InvariantCulture, $"FPS {_smoothedFps:F0}   frame {_time!.Real.Delta * 1000f:F2} ms"));
                overlay.Text($"time gameplay x{_gameplay!.TimeScale:F2}{(_gameplay.Paused ? " PAUSED" : "")}   ui x1");
                if (_panicMessage is { } panicLine)
                    overlay.Text($"PANICKED: {panicLine} — see crash-reports");
                overlay.Text($"scene {SceneName()}   {_scene.Status}");
                if (_sandbox is { } sandbox)
                    overlay.Text($"sandbox: {sandbox.Status}");
                if (_stress is { } stress)
                    overlay.Text($"stress: {stress.Status}");
                overlay.Text($"present {_renderer.PresentModeName}   window {_window.Size.X}x{_window.Size.Y}");
                overlay.Text("1 VN  2 sandbox  3 stress  F1 HUD  F2 stats  F3 bench  F4 fx  ` console  Esc pause");
                overlay.End();
            }

            if (_statsVisible && _overlay is { } nerdOverlay)
            {
                GetSceneCounts(out var entities, out var bodies, out var particles);
                _nerd.Draw(nerdOverlay, _renderer.Stats, entities, bodies, particles, _gameplay!.TimeScale, _gameplay.Paused);
            }

            if (_console is { IsOpen: true } && _overlay is not null)
            {
                var viewport = ImGui.GetMainViewport();
                _console.Draw(viewport.Pos, viewport.Size, _ui!.Delta);
            }

            // Screenshot seam (screenshot verb / AMOYFEELS_SHOT): the capture records into
            // this frame's submission — after all game drawing, before EndFrame submits it.
            var wantsLinkFrame = false;
            lock (_frameGate)
                wantsLinkFrame = _frameRequested;

            FrameCapture? capture = null;
            string? capturePath = _pendingShotPath;
            if (_shotPath is not null && _ui!.TotalUnscaled >= _shotSeconds)
                capturePath ??= _shotPath;
            if (capturePath is not null)
            {
                capture = _renderer.CaptureFrame();
                _pendingShotPath = null;
            }
            else if (wantsLinkFrame && _linkCapture is null)
            {
                // P4a: the panel's read-only game view. One capture per request;
                // the HTTP thread waits on _frameReady while the frame completes.
                try
                {
                    if (_renderer.CanCaptureFrame)
                        _linkCapture = _renderer.CaptureFrame();
                    else
                        CompleteLinkFrame(null);
                }
                catch
                {
                    CompleteLinkFrame(null);
                }
            }

            _renderer.EndFrame();

            if (capture is not null)
            {
                try
                {
                    capture.SavePng(capturePath!);
                    var line = _botMode && _sandbox is { } sb
                        ? $"shot: saved {capturePath} — bot score {sb.Score}/{sb.Score + sb.CoinsRemaining} coins"
                        : $"shot: saved {capturePath}";
                    Console.WriteLine(line);
                    _console?.Print(line);
                    _crash?.Breadcrumb("shot:saved");
                }
                catch (Exception e)
                {
                    Console.WriteLine($"shot: FAILED {e.Message}");
                    _console?.Print($"shot: {e.Message}");
                }

                if (_shotPath is not null)
                {
                    _shotPath = null; // one capture in env mode, then leave
                    QuitCore();
                }
            }

            if (_linkCapture is not null)
            {
                try
                {
                    var pixels = _linkCapture.Pixels();
                    CompleteLinkFrame(Png.Encode(pixels, _linkCapture.Width, _linkCapture.Height));
                }
                catch
                {
                    CompleteLinkFrame(null);
                }
                _linkCapture = null;
            }

            var drawEnd = Stopwatch.GetTimestamp();
            _updateMs = (float)((drawStart - updateStart) * 1000.0 / Stopwatch.Frequency);
            _drawMs = (float)((drawEnd - drawStart) * 1000.0 / Stopwatch.Frequency);
            _nerd.PushFrame(_time.Real.Delta * 1000f, _updateMs, _drawMs);

            if (_time!.Real.Frame % 300 == 0)
            {
                var frameLine = $"frame {_time.Real.Frame}, dt {_time.Real.Delta * 1000f:F1} ms, scene {SceneName()} ({_scene.Status})";
                Log.Info(frameLine);
                Trace(frameLine);
            }
        }
    }

    /// <summary>Switches the active scene ("vn" or "sandbox") and re-enters it.</summary>
    void SwitchScene(string name)
    {
        IDemoScene? next = ResolveScene(name);
        if (next is null)
        {
            _console?.Print($"scene: unknown '{name}' (use menu, vn, sandbox or stress)");
            return;
        }

        if (_scene is SceneStress leaving)
            leaving.OnLeave();
        _pause?.Close();
        _scene = next;
        _scene.Enter();
        _console?.Print($"scene: {SceneName()}");
        Log.Info($"scene switched: {SceneName()}");
        _crash?.Breadcrumb($"scene:{SceneName()}");
        Trace($"scene: {SceneName()}");
        SetSceneMusic(); // M7-2: tracks follow the scene, fade between (rides the midpoint now)
    }

    IDemoScene? ResolveScene(string name) => name.ToLowerInvariant() switch
    {
        "menu" => _menu,
        "vn" => _vn,
        "sandbox" => _sandbox,
        "stress" => _stress,
        _ => null,
    };

    /// <summary>
    /// M7-4: transition-wrapped scene switch — the cover hides the cut; the switch and any
    /// <paramref name="onMidpointExtra"/> work (e.g. a save restore) run at full cover; the
    /// reveal shows the new scene. Uses the kind last set by the `transition` command.
    /// </summary>
    void TransitionTo(string name, Action? onMidpointExtra = null)
    {
        if (ResolveScene(name) is null)
        {
            SwitchScene(name); // unknown name: let SwitchScene print the error, nothing animates
            return;
        }

        StartTransition(() =>
        {
            SwitchScene(name);
            onMidpointExtra?.Invoke();
        });
    }

    /// <summary>Starts the current transition kind; the midpoint counter tracks THIS run (selftest).</summary>
    void StartTransition(Action? midpoint)
    {
        _transitionMidpoints = 0;
        _transition!.Start(_transitionKind, midpoint is null
            ? null
            : () =>
            {
                _transitionMidpoints++;
                midpoint();
            });
    }

    string SceneName() => ReferenceEquals(_scene, _menu)
        ? "menu"
        : ReferenceEquals(_scene, _vn) ? "vn" : ReferenceEquals(_scene, _stress) ? "stress" : "sandbox";

    // ---- Console commands: plain methods with [TerminalAction]; the terminal parses
    // ---- typed arguments (floats arrive as strings: its typed parsing is culture-sensitive).

    [TerminalAction("scene", "Switch scene: scene <vn|sandbox>")]
    void SceneCommand(string name = "vn") => TransitionTo(name);

    [TerminalAction("transition", "Preview a scene-transition kind used by scene switches: transition <fade|wipeleft|wiperight|slideup>")]
    void TransitionCommand(string kind = "fade") => _console?.Print(TransitionCore(kind));

    /// <summary>Transition verb body (console + GameLink share it). Returns the printed line.</summary>
    string TransitionCore(string kind)
    {
        var parsed = kind.ToLowerInvariant() switch
        {
            "fade" => (TransitionKind?)TransitionKind.Fade,
            "wipeleft" => TransitionKind.WipeLeft,
            "wiperight" => TransitionKind.WipeRight,
            "slideup" => TransitionKind.SlideUp,
            _ => null,
        };
        if (parsed is null)
            return $"transition: unknown '{kind}' (use fade, wipeleft, wiperight or slideup)";

        _transitionKind = parsed.Value;
        StartTransition(null); // live preview with no scene switch; scene switches now use this kind
        return $"transition: preview {kind.ToLowerInvariant()} (scene switches now use it)";
    }

    [TerminalAction("gravity", "Set sandbox gravity Y in m/s^2: gravity <y>")]
    void GravityCommand(string y = "-9.81")
    {
        if (!float.TryParse(y, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var gy))
        {
            _console?.Print($"gravity: cannot parse '{y}' (use e.g. gravity -3.7)");
            return;
        }

        _sandbox!.SetGravity(gy);
        _console?.Print(string.Create(CultureInfo.InvariantCulture, $"sandbox gravity set to (0, {gy:F2}, 0)"));
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"gravity: y={gy:F2}"));
    }

    [TerminalAction("spawn", "Drop n coins near the sandbox player: spawn <count>")]
    void SpawnCommand(int count = 1)
    {
        var n = Math.Clamp(count, 1, 200);
        _sandbox!.SpawnCoins(n);
        _console?.Print($"spawned {n} coin(s)");
    }

    [TerminalAction("stress", "Stress field: stress <n|auto|0> (auto = ramp benchmark, 0 = clear)")]
    void StressCommand(string arg = "2000") => _console?.Print(StressCore(arg));

    /// <summary>Stress verb body (console + GameLink share it). Returns the printed line.</summary>
    string StressCore(string arg)
    {
        if (arg.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            StartStressBenchmark();
            return "stress auto: ramping — watch stdout / press F2 for stats";
        }

        if (!int.TryParse(arg, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 0)
            return $"stress: cannot parse '{arg}' (use stress 2000, stress 0 or stress auto)";

        _stress!.SetCount(n);
        Log.Info($"stress count: {_stress.Count}");
        return $"stress: {_stress.Count} sprites";
    }

    /// <summary>F3 / `stress auto`: enter the stress scene and start the auto-ramp benchmark.</summary>
    void StartStressBenchmark()
    {
        if (!ReferenceEquals(_scene, _stress))
            TransitionTo("stress");
        _stress!.StartAutoBenchmark();
    }

    /// <summary>Scene counts for the stats panel (plain ints — no allocation).</summary>
    void GetSceneCounts(out int entities, out int bodies, out int particles)
    {
        if (_scene is SceneStress stress)
        {
            entities = stress.Count;
            bodies = 0;
            particles = 0;
        }
        else if (_scene is SceneSandbox sandbox)
        {
            entities = sandbox.Score + sandbox.CoinsRemaining;
            bodies = sandbox.PhysicsBodyCount;
            particles = sandbox.AliveParticleCount;
        }
        else
        {
            entities = 0;
            bodies = 0;
            particles = 0;
        }
    }

    [TerminalAction("stats", "Print fps, scene, story/coin state")]
    void StatsCommand() => _console?.Print(StatsCore());

    /// <summary>Stats verb body (console + GameLink share it). Returns the printed line.</summary>
    /// <summary>watch &lt;on|off&gt;: toggles the asset hot-reload watcher on ./assets.
    /// When on, the sandbox's player.bmp / tilemap.*.csv edits reload live. Off by
    /// default — behavior is identical to before when never enabled.</summary>
    string WatchCore(bool on)
    {
        if (!on)
        {
            if (_watcher is null) return "watch: already off";
            _watcher.Dispose();
            _watcher = null;
            _reload = null;
            return "watch: off";
        }
        if (_watcher is not null) return "watch: already on";
        var assetsDir = IOPath.Combine(Environment.CurrentDirectory, "assets");
        Directory.CreateDirectory(assetsDir);
        _reload = new ReloadRegistry();
        _reload.ReloadFailed += (p, e) =>
            Log.Warn($"watch: reload failed for {IOPath.GetFileName(p)}: {e.Message}");
        _reload.Register(IOPath.Combine(assetsDir, "player.bmp"), () => _sandbox?.ReloadPlayerTexture());
        _reload.Register(IOPath.Combine(assetsDir, "tilemap.ground.csv"), () => _sandbox?.ReloadTileMap());
        _reload.Register(IOPath.Combine(assetsDir, "tilemap.obstacles.csv"), () => _sandbox?.ReloadTileMap());
        _watcher = new AssetWatcher(assetsDir);
        _watcher.Changed += p =>
        {
            if (_reload.Reload(p))
                Log.Info($"watch: reloaded {IOPath.GetFileName(p)}");
        };
        return "watch: on (assets/)";
    }


    string StatsCore() =>
        $"fps {_smoothedFps:F0} | scene {SceneName()} | {_scene!.Status} | sandbox {(_sandbox is { } s ? s.Status : "-")}";

    /// <summary>Whitespace-splitting for GameLink verb arguments (the registry gets one string).</summary>
    static string[] SplitArgs(string s) =>
        s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>GameLink /stats poll: renderer + scene counters + GC, filled explicitly (no reflection).</summary>
    // ---- world introspection (P1 editor panels) ---------------------------------

    IEnumerable<FieldDesc> ProbeDescribe(int id, string typeName) =>
        _scene is IWorldProbe probe ? probe.Describe(id, typeName) : Array.Empty<FieldDesc>();

    void ProbeSet(int id, string typeName, string field, string value)
    {
        if (_scene is IWorldProbe probe)
            probe.SetField(id, typeName, field, value); // throws ArgumentException to reject
    }

    WorldInfo PollWorldInfo()
    {
        var info = new WorldInfo { Seq = (int)_gameUpdates };
        if (_scene is IWorldProbe probe)
            probe.ListEntities(info.Entities);
        return info;
    }

    // Frame-advance for the panel's step control: n fixed 1/60 updates of the scene,
    // counted like live updates. Runs inside the link pump (main thread, pre-draw), so
    // the next frame already shows the stepped result.
    void StepGameplay(int n)
    {
        const float FixedStep = 1f / 60f;
        for (var i = 0; i < n; i++)
        {
            _scene!.Update(FixedStep);
            _gameUpdates++;
        }
    }

    StatsSnapshot PollLinkStats()
    {
        GetSceneCounts(out var entities, out var bodies, out var particles);
        var rs = _renderer!.Stats;
        return new StatsSnapshot
        {
            Fps = _smoothedFps,
            FrameMs = _updateMs + _drawMs,
            DrawCalls = rs.DrawCalls,
            Batches = rs.Batches,
            Sprites = rs.SpritesDrawn,
            TextureBinds = rs.TextureBinds,
            Vertices = rs.Vertices,
            Indices = rs.Indices,
            Entities = entities,
            Bodies = bodies,
            Particles = particles,
            ManagedBytes = GC.GetTotalMemory(false),
            GameName = "AmoyFeels DemoGame",
            Frame = rs.Frames,
        };
    }

    [TerminalAction("vsync", "Toggle vsync: vsync <on|off>")]
    void VsyncCommand(string mode = "on")
    {
        if (!mode.Equals("on", StringComparison.OrdinalIgnoreCase) && !mode.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            _console?.Print($"vsync: use 'vsync on' or 'vsync off' (got '{mode}')");
            return;
        }

        var enable = mode.Equals("on", StringComparison.OrdinalIgnoreCase);
        if (_renderer!.SetVsync(enable))
            _console?.Print($"vsync {(enable ? "on" : "off")} → {_renderer.PresentModeName}");
        else
            _console?.Print($"vsync off not supported by this surface (staying on {_renderer.PresentModeName})");
        Log.Info($"vsync: present mode {_renderer.PresentModeName}");
    }

    [TerminalAction("time", "Set the gameplay time scale: time <scale> (0.5 = slow-mo, 1 = normal)")]
    void TimeCommand(string scale = "1")
    {
        if (!float.TryParse(scale, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var s) || s < 0f)
        {
            _console?.Print($"time: cannot parse '{scale}' (use e.g. time 0.5)");
            return;
        }

        _userTimeScale = s;
        _console?.Print(string.Create(CultureInfo.InvariantCulture, $"gameplay time scale x{s:F2}"));
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"time scale: {s:F2}"));
        Trace(string.Create(CultureInfo.InvariantCulture, $"time scale: {s:F2}"));
    }

    [TerminalAction("panic", "Deliberate panic to prove crash reporting: panic <reason>")]
    void PanicCommand(string reason = "manual")
    {
        try
        {
            CrashReporter.Panic(reason);
        }
        catch (PanicException e)
        {
            // CATCH PATH (documented choice): the report is written, the red banner goes
            // up, and the game keeps running — a safer demo than dying on purpose.
            _panicMessage = e.Message;
            _lastCrashReport = NewestCrashReport();
            var name = _lastCrashReport is null ? "(report not found)" : IOPath.GetFileName(_lastCrashReport);
            _console?.Print($"panicked: {e.Message} — report crash-reports/{name} (game kept running)");
            Log.Warn($"panic caught: {e.Message}; report {name}");
            Trace($"panic: {e.Message} -> {name}");
        }
    }

    // ---- screenshots (AMOYFEELS_SHOT / `screenshot` verb — the agent's eyes on the game) ----

    /// <summary>Seconds of scene settle before the AMOYFEELS_SHOT capture — wall time, so
    /// an uncapped frame rate still lets the scene live a little before the shot.</summary>
    const float ShotSeconds = 2.0f;

    /// <summary>Coin-pickup bot (AMOYFEELS_BOT=1): injects right-stick each frame so the
    /// sandbox player walks the REAL input path and collects coins via sensor pickups.</summary>
    readonly bool _botMode = Environment.GetEnvironmentVariable("AMOYFEELS_BOT") == "1";
    readonly float _shotSeconds = float.TryParse(Environment.GetEnvironmentVariable("AMOYFEELS_SHOT_SECONDS"),
        System.Globalization.CultureInfo.InvariantCulture, out var parsedSeconds) ? parsedSeconds : ShotSeconds;
    long? _botDoneAt;
    readonly long _runStart = Stopwatch.GetTimestamp();

    string? _shotPath;        // AMOYFEELS_SHOT: capture once at ShotSeconds, then quit
    string? _pendingShotPath; // `screenshot` verb: capture at the next frame boundary

    // P4a read-only game view: the GameLink /frame callback blocks on the HTTP
    // thread until the render loop completes one capture. One request at a time.
    private readonly object _frameGate = new();
    private bool _frameRequested;
    private ManualResetEventSlim? _frameReady;
    private byte[]? _frameBytes;
    private FrameCapture? _linkCapture;

    [TerminalAction("screenshot", "Save a PNG of the current frame: screenshot [path]")]
    void ScreenshotCommand(string path = "") => _console?.Print(ScreenshotCore(path));

    /// <summary>Screenshot verb body (console + GameLink share it). The capture itself runs
    /// in the render loop (it must record between BeginFrame/EndFrame); this only arms it.</summary>
    string ScreenshotCore(string path)
    {
        var target = string.IsNullOrWhiteSpace(path)
            ? string.Create(CultureInfo.InvariantCulture, $"shot-{DateTime.UtcNow:yyyyMMdd-HHmmss}.png")
            : path;
        _pendingShotPath = target;
        return $"screenshot: capturing to {target}";
    }

    /// <summary>
    /// GameLink frame provider (HTTP thread): asks the render loop for one PNG
    /// and waits briefly. Returns null when a capture is already in flight, the
    /// game is minimized, or the frame does not arrive in time.
    /// </summary>
    byte[]? CaptureLinkFrame()
    {
        ManualResetEventSlim ready;
        lock (_frameGate)
        {
            if (_frameRequested)
                return null;
            _frameRequested = true;
            _frameBytes = null;
            _frameReady = new ManualResetEventSlim(false);
            ready = _frameReady;
        }

        if (!ready.Wait(TimeSpan.FromSeconds(3)))
        {
            lock (_frameGate)
            {
                if (ReferenceEquals(_frameReady, ready))
                {
                    _frameRequested = false;
                    _frameBytes = null;
                    _frameReady = null;
                }
            }
            return null;
        }

        lock (_frameGate)
        {
            var bytes = _frameBytes;
            _frameBytes = null;
            _frameReady = null;
            return bytes;
        }
    }

    /// <summary>Completes the pending frame request on the render thread.</summary>
    void CompleteLinkFrame(byte[]? bytes)
    {
        lock (_frameGate)
        {
            if (!_frameRequested)
                return;
            _frameBytes = bytes;
            _frameRequested = false;
            _frameReady?.Set();
        }
    }

    [TerminalAction("quit", "Close the game")]
    void QuitCommand() => _console?.Print(QuitCore());

    /// <summary>Quit verb body (console + GameLink share it). Returns the printed line.</summary>
    string QuitCore()
    {
        _window!.RequestClose();
        return "quitting";
    }

    [TerminalAction("save", "Save the game to a slot: save <slot>")]
    void SaveCommand(int slot = 0) => SaveToSlot(Math.Clamp(slot, 0, SaveState.SlotCount - 1));

    [TerminalAction("load", "Load a save slot: load <slot>")]
    void LoadCommand(int slot = 0) => LoadFromSlot(Math.Clamp(slot, 0, SaveState.SlotCount - 1));

    [TerminalAction("fx", "Effects: fx palette <0-3> | fx flash")]
    void FxCommand(string what = "", string arg = "") => _console?.Print(FxCore(what, arg));

    /// <summary>Effects verb body (console + GameLink share it). Returns the printed line.</summary>
    string FxCore(string what, string arg)
    {
        switch (what)
        {
            case "palette":
                if (!int.TryParse(arg, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var idx) || idx is < 0 or > 3)
                    return "fx: usage: fx palette <0-3>";

                _sandbox?.SetPalette(idx);
                return idx == 0 ? "fx: palette off" : $"fx: palette {idx}";
            case "flash":
                _sandbox?.FlashPlayer();
                return "fx: flash";
            default:
                return "fx: usage: fx palette <0-3> | fx flash";
        }
    }

    // ---- save/load plumbing (AmoyFeels.Save) ----

    void SaveToSlot(int slot)
    {
        try
        {
            SaveState.Save(_slots!, _registry!, slot, _sandbox!.CaptureState(), CaptureMeta());
            var info = _slots!.Get(slot);
            var line = $"saved slot {slot}: {info.Title}";
            _pause?.SetMessage(line);
            _console?.Print(line);
            Log.Info(line);
            _crash?.Breadcrumb($"save:slot{slot}");
            Trace(line);
        }
        catch (Exception e)
        {
            _crash?.Breadcrumb($"save-fail:slot{slot}");
            _pause?.SetMessage($"save failed: {e.Message}");
            _console?.Print($"save: {e.Message}");
            Log.Warn($"save to slot {slot} failed: {e.Message}");
        }
    }

    // ---- M7-2 audio: volume buses + music (console commands, scene tracks, selftest probe) ----

    [TerminalAction("volume", "Set a bus volume: volume <master|music|sfx|ui> <0..1>")]
    void VolumeCommand(string bus = "master", string value = "1") => _console?.Print(VolumeCore(bus, value));

    /// <summary>Volume verb body (console + GameLink share it). Returns the printed line.</summary>
    string VolumeCore(string bus, string value)
    {
        var b = _mixer?.FindBus(bus);
        if (b is null)
            return "volume: unknown bus (the demo ships master, music, sfx, ui)";

        // Culture-safe parse (the terminal's own float parsing is culture-sensitive upstream).
        if (!float.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v))
            return $"volume: cannot parse '{value}' (use e.g. volume music 0.5)";

        v = Math.Clamp(v, 0f, 1f);
        b.Gain = v;   // the tree reaches every live voice and the music channel
        return string.Create(CultureInfo.InvariantCulture, $"volume: {bus.ToLowerInvariant()} = {v:F1}");
    }

    [TerminalAction("music", "Play music: music <off|calm|upbeat [fade]|queue <a b>|next|mode <single|queue|once>|fade <seconds>>", ArgParseMode.Unparsed)]
    void MusicCommand(string track = "") => _console?.Print(MusicCore(SplitArgs(track)));

    /// <summary>Music verb body (console + GameLink share it). Returns the printed line.
    /// All numeric output is CultureInfo.InvariantCulture (lesson #10).</summary>
    string MusicCore(string[] args)
    {
        var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "off";
        switch (cmd)
        {
            case "off":
                _currentMusic = null;
                _music?.Stop(0.5f);
                return "music: fading out";
            case "calm":
            case "upbeat":
            {
                var fade = ParseFloatArg(args, 1, 0.5f);
                PlayMusicTrack(cmd, fade);
                return string.Create(CultureInfo.InvariantCulture, $"music: {cmd} (fade {fade:F1}s)");
            }
            case "queue":
            {
                var names = args.Skip(1).Select(x => x.ToLowerInvariant()).Where(x => x is "calm" or "upbeat").ToArray();
                if (_music is null || _musicDir is null || names.Length == 0)
                    return "music: queue needs tracks (calm, upbeat)";
                _music.PlayQueue(names.Select(n => IOPath.Combine(_musicDir, n + ".wav")).ToArray(), loopQueue: true);
                _currentMusic = names[0];
                return $"music: queue [{string.Join(", ", names)}] (loop)";
            }
            case "next":
                return _music is not null && _music.Next() ? "music: next" : "music: queue empty";
            case "mode":
            {
                if (_music is null)
                    return "music: no player";
                var m = args.Length > 1 ? args[1].ToLowerInvariant() : "";
                switch (m)
                {
                    case "single": _music.Mode = AmoyFeels.MusicLoopMode.Single; return "music: mode single";
                    case "queue": _music.Mode = AmoyFeels.MusicLoopMode.Queue; return "music: mode queue";
                    case "once": _music.Mode = AmoyFeels.MusicLoopMode.Once; return "music: mode once";
                    default: return "music: mode (use single, queue or once)";
                }
            }
            case "fade":
            {
                var f = ParseFloatArg(args, 1, -1f);
                if (f < 0f || _music is null)
                    return "music: fade (give seconds, e.g. music fade 1.5)";
                _music.CrossfadeSeconds = f;
                return string.Create(CultureInfo.InvariantCulture, $"music: fade {f:F1}s");
            }
            default:
                return "music: unknown command (off | calm | upbeat [fade] | queue <a b> | next | mode <single|queue|once> | fade <seconds>)";
        }
    }

    /// <summary>Invariant-culture float arg parse (a comma-decimal host must not parse "0.5" as 0).</summary>
    static float ParseFloatArg(string[] args, int index, float fallback) =>
        args.Length > index && float.TryParse(args[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    void PlayMusicTrack(string kind, float fadeSeconds)
    {
        if (_music is null || _musicDir is null)
            return;
        _currentMusic = kind;
        _music.Play(IOPath.Combine(_musicDir, kind + ".wav"), loop: true, fadeInSeconds: fadeSeconds);
    }

    /// <summary>Scene-driven music: calm for menu/vn/sandbox, upbeat for the stress field.</summary>
    void SetSceneMusic()
    {
        var want = string.Equals(SceneName(), "stress", StringComparison.Ordinal) ? "upbeat" : "calm";
        if (want != _currentMusic)
            PlayMusicTrack(want, 0.8f);
    }

    /// <summary>
    /// M7-2 selftest probe (wired into Selftest phase 10 via AudioProbe): drives
    /// `volume sfx 0.5` and `music calm` through the real console, then asserts the bus
    /// values and the exact effective-gain formula (volume × bus × master) via the
    /// AudioPlayer.EffectiveGain verification seam.
    /// </summary>
    void AudioSelftestProbe()
    {
        Console.WriteLine("audio: probe start");
        _console!.Submit("volume sfx 0.5");
        _console.Submit("music calm");
        var sfxBus = _mixer?.FindBus("sfx")?.Gain ?? -1f;
        var musicBus = _mixer?.FindBus("music")?.Gain ?? -1f;
        var playing = _music?.IsPlaying ?? false;
        var effective = _mixer?.FindBus("sfx") is { } sb ? _audio?.EffectiveGain(1f, sb) ?? -1f : -1f;
        Console.WriteLine($"audio: music {(playing ? "playing (loop)" : "NOT playing")}, sfx bus {sfxBus:F1}, music bus {musicBus:F1}");
        var ok = playing
            && Math.Abs(sfxBus - 0.5f) < 1e-4
            && Math.Abs(musicBus - 1f) < 1e-4
            && Math.Abs(effective - 0.5f) < 1e-4;
        if (ok)
        {
            Console.WriteLine("selftest: audio bus math OK (effective gain 0.5 at sfx 0.5)");
        }
        else
        {
            Console.WriteLine($"selftest: FAIL — audio probe (playing={playing}, sfxBus={sfxBus}, musicBus={musicBus}, effective={effective})");
            Environment.ExitCode = 1;
        }

        _console.Submit("music off");
        Console.WriteLine("audio: music stop requested (fade)");
    }

    /// <summary>Loads a slot and jumps to the saved scene. False when the load is rejected.</summary>
    bool LoadFromSlot(int slot)
    {
        try
        {
            var (sandbox, meta) = SaveState.Load(_slots!, _registry!, slot);
            var scene = meta.ActiveScene is "vn" or "sandbox" ? meta.ActiveScene : "sandbox";
            // M7-4: the switch AND the restore ride the transition midpoint together, so the
            // player never sees pre-restore state (SnapCovered is for flows that cannot wait).
            TransitionTo(scene, () =>
            {
                _sandbox!.RestoreState(sandbox);
                _vn!.RestoreStory(meta.VnNodeId, meta.VnEnding);
            });
            var line = $"loaded slot {slot} (scene {scene}, score {sandbox.Score})";
            _pause?.SetMessage(line);
            _console?.Print(line);
            Log.Info(line);
            _crash?.Breadcrumb($"load:slot{slot}");
            Trace(line);
            return true;
        }
        catch (Exception e) when (e is SaveCorruptedException or SaveVersionException
                                       or InvalidDataException or IOException)
        {
            _crash?.Breadcrumb($"load-fail:slot{slot}");
            var line = $"load slot {slot} failed: {e.Message}";
            _pause?.SetMessage(line);
            _console?.Print(line);
            Log.Warn(line);
            return false;
        }
    }

    MetaState CaptureMeta() => new()
    {
        ActiveScene = SceneName(),
        VnNodeId = _vn!.CurrentNodeId,
        VnEnding = _vn.Ending,
    };

    bool HasValidSlot()
    {
        for (var i = 0; i < SaveState.SlotCount; i++)
        {
            var info = _slots!.Get(i);
            if (info.Exists && info.Valid)
                return true;
        }

        return false;
    }

    /// <summary>Menu "Continue": load the newest valid slot (by timestamp).</summary>
    void ContinueFromSave()
    {
        var newest = -1;
        var newestTs = long.MinValue;
        for (var i = 0; i < SaveState.SlotCount; i++)
        {
            var info = _slots!.Get(i);
            if (info.Exists && info.Valid && info.TimestampUnix > newestTs)
            {
                newestTs = info.TimestampUnix;
                newest = i;
            }
        }

        if (newest < 0)
        {
            _console?.Print("continue: no valid save"u8);
            return;
        }

        LoadFromSlot(newest);
    }

    /// <summary>Keeps the last ~20 log lines for the crash report's log-tail section.</summary>
    void Trace(string line)
    {
        _link?.Log("info", line); // the link's ring buffer (GET /logs) mirrors the trace
        _logTail.Enqueue(line);
        while (_logTail.Count > 20)
            _logTail.Dequeue();
    }

    /// <summary>Newest crash-*.txt in ./crash-reports (for printing the panic report name).</summary>
    string? NewestCrashReport()
    {
        var dir = IOPath.Combine(Environment.CurrentDirectory, "crash-reports");
        string? best = null;
        var bestTime = DateTime.MinValue;
        foreach (var file in Directory.EnumerateFiles(dir, "crash-*.txt"))
        {
            var written = File.GetLastWriteTimeUtc(file);
            if (best is null || written > bestTime)
            {
                best = file;
                bestTime = written;
            }
        }

        return best;
    }

    /// <summary>The panic banner: red band + message, drawn in its own 2D pass.</summary>
    void DrawPanicBanner(Renderer r)
    {
        r.Begin2D(_bannerCamera);
        r.DrawSprite(_white!, new Sprite2D
        {
            Position = new float2(0, 660),
            Size = new float2(1280, 60),
            Color = new float4(0.72f, 0.08f, 0.10f, 0.92f),
            Layer = 100,
        });

        // SDF text: layout space is +Y-down, the world is Y-up — SdfFont flips at draw,
        // so the anchor is the banner text's top-left (just below the slab's top edge).
        _menuFont!.DrawText($"PANICKED ({_panicMessage}) — see crash-reports",
            new float2(24, 706), 1200, new float4(1f, 1f, 1f, 1f), layer: 101);

        r.End2D();
    }

    /// <summary>UI + gameplay bindings: keys, mouse and gamepad all reach the same actions.</summary>
    static void BindUiDefaults(ActionMap map)
    {
        FocusGraph.BindUiDefaults(map); // the ui_* convention (dpad/arrows/stick) as a base

        // UI: accept/cancel and choice navigation, keyboard + mouse + gamepad.
        map.Bind("ui_accept", Binding.ForKey(Key.Space));
        map.Bind("ui_accept", Binding.ForKey(Key.Enter));
        map.Bind("ui_accept", Binding.ForMouseButton(0));
        map.Bind("ui_accept", Binding.ForGamepadButton(GamepadButton.A));
        map.Bind("ui_cancel", Binding.ForGamepadButton(GamepadButton.B));
        map.Bind("ui_up", Binding.ForKey(Key.W));
        map.Bind("ui_up", Binding.ForKey(Key.Up));
        map.Bind("ui_up", Binding.ForGamepadButton(GamepadButton.DpadUp));
        map.Bind("ui_down", Binding.ForKey(Key.S));
        map.Bind("ui_down", Binding.ForKey(Key.Down));
        map.Bind("ui_down", Binding.ForGamepadButton(GamepadButton.DpadDown));

        // Gameplay: sandbox movement, keyboard + dpad (the left stick is read live).
        map.Bind("left", Binding.ForKey(Key.A));
        map.Bind("left", Binding.ForKey(Key.Left));
        map.Bind("left", Binding.ForGamepadButton(GamepadButton.DpadLeft));
        map.Bind("right", Binding.ForKey(Key.D));
        map.Bind("right", Binding.ForKey(Key.Right));
        map.Bind("right", Binding.ForGamepadButton(GamepadButton.DpadRight));
        map.Bind("up", Binding.ForKey(Key.W));
        map.Bind("up", Binding.ForKey(Key.Up));
        map.Bind("up", Binding.ForGamepadButton(GamepadButton.DpadUp));
        map.Bind("down", Binding.ForKey(Key.S));
        map.Bind("down", Binding.ForKey(Key.Down));
        map.Bind("down", Binding.ForGamepadButton(GamepadButton.DpadDown));
    }

    public void Dispose()
    {
        _console?.Dispose();   // draws through the overlay's context — dispose first
        _renderer?.Dispose();  // owns the overlay (context, backend, render pass)
        _window?.Dispose();
        _link?.Dispose();   // removes the gamelinks discovery file
        _hub?.Dispose();
        _music?.Dispose();
        _audio?.Dispose();
        // Marker lifecycle: the auto-attached reporter's ProcessExit hook removes the
        // heartbeat marker on this clean exit (a crashed run keeps it — by design).
    }
}
