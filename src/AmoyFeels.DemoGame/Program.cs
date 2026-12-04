// AmoyFeels DemoGame — two proof scenes for the engine's thesis: ONE engine, EVERY 2D art style.
//
//   1 (or `scene vn`)       🎭 Visual-novel card  — hi-res "painted" art, Linear filtering,
//                           alpha compositing, big typewriter text, gamepad-navigable choices,
//                           a branching 4-node story with two endings (AmoyFeels.Story + AmoyFeels.Text).
//   2 (or `scene sandbox`)  🗺️ Pixel top-down sandbox — Nearest filtering, PixelPerfect camera,
//                           tiled ground, Box2D movement + coin SENSORS (AmoyFeels.Physics2D),
//                           camera follow, small pixel-font HUD text.
//
// Controls: 1/2 switch scenes · Esc pause menu (Resume/Save/Load/Quit) · ` console · F1 HUD.
// Console: scene <menu|vn|sandbox>, save <slot>, load <slot>, gravity <y>, spawn <n>,
//          stats, vsync <on|off>, quit.
// Saves: ./saves/slot-N.asav (AmoyFeels.Save); the self-test wipes the folder when done.
// Movement (sandbox): WASD/arrows + gamepad left stick/dpad.
//
// Apple silicon: run through the Vulkan launcher (GLFW can't dlopen Homebrew's loader):
//   ./with-vulkan.sh dotnet run --project engine/src/AmoyFeels.DemoGame
// NativeAOT check:
//   dotnet publish -c Release -r osx-arm64 -p:PublishAot=true
// Self-test (stdout-observable, exit 0):
//   ANVIL_SELFTEST=1 ./with-vulkan.sh dotnet run --project engine/src/AmoyFeels.DemoGame

using System.Diagnostics;
using AmoyFeels;
using AmoyFeels.DemoGame;
using AmoyFeels.Input;
using AmoyFeels.Render;
using AmoyFeels.Save;
using AmoyFeels.Text;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Abstractions;
using Brutal.Numerics;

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
    AmoyFeels.Audio.AudioPlayer? _audio;
    SceneVn? _vn;
    SceneSandbox? _sandbox;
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

    public void Run()
    {
        _window = new AppWindow("AmoyFeels DemoGame — 2D", new int2(1280, 720), resizable: true);
        _renderer = new Renderer(_window.Native);

        // Audio is optional: a machine without an output device still runs the game.
        try
        {
            _audio = new AmoyFeels.Audio.AudioPlayer();
            _audio.SetListener(new float3(0, 0, 0), new float3(0, 0, -1));
        }
        catch (Exception e)
        {
            Log.Warn($"audio disabled: {e.Message}");
        }

        // The overlay owns the ImGui context + Vulkan backend; the console draws through it.
        _overlay = new DebugOverlay(_renderer, _window.Native);
        _renderer.Overlay = _overlay;

        // Input: one hub (live GLFW capture + the injection seam) and one action map.
        _hub = new InputHub(_window.Native);
        _map = new ActionMap();
        BindUiDefaults(_map);

        // Scenes share hub/map/audio. Both prove opposite ends of the style spectrum.
        var fontPath = SystemFont.FindSystemFont()
            ?? throw new InvalidOperationException("No system font found for AmoyFeels.Text.");
        _vn = new SceneVn(_renderer, _hub, _map, _audio, fontPath);
        _sandbox = new SceneSandbox(_renderer, _hub, _map, _audio, fontPath);

        // Save games: ./saves/slot-N.asav. Registry keys are registration ORDER —
        // see SaveState.cs; register exactly once per process, here at startup.
        _registry = SaveState.CreateRegistry();
        _slots = new SaveSlots(Path.Combine(Environment.CurrentDirectory, "saves"));

        // Player menus: the main menu is the first screen; the pause menu overlays scenes.
        var menuFont = new FontAtlas(fontPath, 20);
        _menu = new SceneMenu(_renderer, _hub, _map, menuFont,
            onNewGame: () => SwitchScene("vn"),
            onSandbox: () => SwitchScene("sandbox"),
            onContinue: ContinueFromSave,
            onQuit: () => _window!.Native.ShouldClose = true,
            canContinue: HasValidSlot);
        _pause = new PauseMenu(_renderer, _hub, _map, menuFont,
            probeSlot: slot => _slots!.Get(slot),
            onResume: () => { _pause!.Close(); _pauseOpenCooldown = 3; },
            onSaveSlot: SaveToSlot,
            onLoadSlot: slot => { if (LoadFromSlot(slot)) _pause!.Close(); },
            onQuitToMenu: () => { _pause!.Close(); SwitchScene("menu"); },
            onQuitGame: () => _window!.Native.ShouldClose = true);

        // Both scenes build once at startup so their state can be captured even before
        // the player visits them (saves written from the menu or the VN pause).
        _vn.Enter();
        _sandbox.Enter();
        _scene = _menu;
        _scene.Enter();

        // In-game console (Brutal.ImGui.Abstractions): typed [TerminalAction] commands.
        _console = new ConsoleWindow();
        _console.DisableMessageFading();
        _console.Terminal.RegisterCommand(SceneCommand);
        _console.Terminal.RegisterCommand(SaveCommand);
        _console.Terminal.RegisterCommand(LoadCommand);
        _console.Terminal.RegisterCommand(GravityCommand);
        _console.Terminal.RegisterCommand(SpawnCommand);
        _console.Terminal.RegisterCommand(StatsCommand);
        _console.Terminal.RegisterCommand(VsyncCommand);
        _console.Terminal.RegisterCommand(QuitCommand);
        _console.Terminal.OnOutput += (message, _) =>
        {
            _console.Print($"terminal: {message}");
            Console.WriteLine($"terminal: {message}"); // parse errors also reach stdout
        };
        _console.Print("AmoyFeels console ready — try: scene sandbox, spawn 5, stats"u8);

        // Self-test hook (ANVIL_SELFTEST=1): real command lines + injected input, stdout-visible.
        if (Environment.GetEnvironmentVariable("ANVIL_SELFTEST") == "1")
        {
            _renderer.VerifySpriteProjectionOrientation(_window.Size.X, _window.Size.Y);
            Console.WriteLine("selftest: projection orientation OK (top -> NDC -1)");
            _selftest = new Selftest(_vn, _sandbox, cmd =>
            {
                Console.WriteLine($"selftest submit: {cmd}");
                _console.Submit(cmd);
            }, _hub, SceneName, () => _pause!.IsOpen, slot => _slots!.PathFor(slot));
        }

        // AppWindow.OnKey: (key, scancode, action, mods, windowIndex), raw GLFW action ints.
        _window.OnKey += (key, _, action, _, _) =>
        {
            if (action != 1)
                return;

            switch (key)
            {
                case GlfwKey.Escape:
                    // Esc closes the console while typing; gameplay Esc opens the pause
                    // menu via the ui_cancel action edge (gamepad B reaches it too).
                    if (_console is { IsOpen: true })
                    {
                        _console.Hide();
                        _swallowCancel = true; // this press must not also toggle pause
                    }

                    break;
                case GlfwKey.GraveAccent:
                    if (_console is { } console)
                    {
                        if (console.IsOpen)
                            console.Hide();
                        else
                            console.Show();
                    }

                    break;
                case GlfwKey.F1:
                    _hudVisible = !_hudVisible;
                    break;
                case GlfwKey.Number1:
                    if (!_pause!.IsOpen)
                        SwitchScene("vn");
                    break;
                case GlfwKey.Number2:
                    if (!_pause!.IsOpen)
                        SwitchScene("sandbox");
                    break;
            }
        };

        var time = new TimeInfo();
        var clock = Stopwatch.StartNew();

        while (!_window.ShouldClose)
        {
            _window.PollEvents();
            _hub.Poll();
            _map.Update(_hub);

            time.Delta = MathF.Min((float)clock.Elapsed.TotalSeconds, 0.05f);
            clock.Restart();
            time.Total += time.Delta;
            time.Frame++;
            if (time.Delta > 0.0001f)
                _smoothedFps = _smoothedFps * 0.95f + (1f / time.Delta) * 0.05f;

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

            if (!_pause.IsOpen)
                _scene!.Update(time.Delta);
            _selftest?.Update(time.Delta);

            _renderer.BeginFrame(float4x4.Identity, float4x4.Identity); // 2D-only frame
            _scene.Draw(_renderer, acceptInput: !_pause.IsOpen);
            if (_pause.IsOpen)
                _pause.Draw(_renderer); // overlay pass: fixed 1280x720 camera

            // Debug UI (inside the ImGui frame that Renderer.BeginFrame opened).
            if (_hudVisible && _overlay is { } overlay)
            {
                overlay.Begin("AmoyFeels — HUD");
                overlay.Text($"FPS {_smoothedFps:F0}   frame {time.Delta * 1000f:F2} ms");
                overlay.Text($"scene {SceneName()}   {_scene.Status}");
                if (_sandbox is { } sandbox)
                    overlay.Text($"sandbox: {sandbox.Status}");
                overlay.Text($"present {_renderer.PresentModeName}   window {_window.Size.X}x{_window.Size.Y}");
                overlay.Text("1 VN   2 sandbox   F1 HUD   ` console   Esc pause");
                overlay.End();
            }

            if (_console is { IsOpen: true } && _overlay is not null)
            {
                var viewport = ImGui.GetMainViewport();
                _console.Draw(viewport.Pos, viewport.Size, time.Delta);
            }

            _renderer.EndFrame();

            if (time.Frame % 300 == 0)
                Log.Info($"frame {time.Frame}, dt {time.Delta * 1000f:F1} ms, scene {SceneName()} ({_scene.Status})");
        }
    }

    /// <summary>Switches the active scene ("vn" or "sandbox") and re-enters it.</summary>
    void SwitchScene(string name)
    {
        IDemoScene? next = name.ToLowerInvariant() switch
        {
            "menu" => _menu,
            "vn" => _vn,
            "sandbox" => _sandbox,
            _ => null,
        };
        if (next is null)
        {
            _console?.Print($"scene: unknown '{name}' (use vn or sandbox)");
            return;
        }

        _pause?.Close();
        _scene = next;
        _scene.Enter();
        _console?.Print($"scene: {SceneName()}");
        Log.Info($"scene switched: {SceneName()}");
    }

    string SceneName() => ReferenceEquals(_scene, _menu)
        ? "menu"
        : ReferenceEquals(_scene, _vn) ? "vn" : "sandbox";

    // ---- Console commands: plain methods with [TerminalAction]; the terminal parses
    // ---- typed arguments (floats arrive as strings: its typed parsing is culture-sensitive).

    [TerminalAction("scene", "Switch scene: scene <vn|sandbox>")]
    void SceneCommand(string name = "vn") => SwitchScene(name);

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
        _console?.Print($"sandbox gravity set to (0, {gy:F2}, 0)");
        Log.Info($"gravity: y={gy:F2}");
    }

    [TerminalAction("spawn", "Drop n coins near the sandbox player: spawn <count>")]
    void SpawnCommand(int count = 1)
    {
        var n = Math.Clamp(count, 1, 200);
        _sandbox!.SpawnCoins(n);
        _console?.Print($"spawned {n} coin(s)");
    }

    [TerminalAction("stats", "Print fps, scene, story/coin state")]
    void StatsCommand()
    {
        _console?.Print($"fps {_smoothedFps:F0} | scene {SceneName()} | {_scene!.Status} | sandbox {(_sandbox is { } s ? s.Status : "-")}");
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

    [TerminalAction("quit", "Close the game")]
    void QuitCommand()
    {
        _console?.Print("quitting");
        _window!.Native.ShouldClose = true;
    }

    [TerminalAction("save", "Save the game to a slot: save <slot>")]
    void SaveCommand(int slot = 0) => SaveToSlot(Math.Clamp(slot, 0, SaveState.SlotCount - 1));

    [TerminalAction("load", "Load a save slot: load <slot>")]
    void LoadCommand(int slot = 0) => LoadFromSlot(Math.Clamp(slot, 0, SaveState.SlotCount - 1));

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
        }
        catch (Exception e)
        {
            _pause?.SetMessage($"save failed: {e.Message}");
            _console?.Print($"save: {e.Message}");
            Log.Warn($"save to slot {slot} failed: {e.Message}");
        }
    }

    /// <summary>Loads a slot and jumps to the saved scene. False when the load is rejected.</summary>
    bool LoadFromSlot(int slot)
    {
        try
        {
            var (sandbox, meta) = SaveState.Load(_slots!, _registry!, slot);
            var scene = meta.ActiveScene is "vn" or "sandbox" ? meta.ActiveScene : "sandbox";
            SwitchScene(scene);
            _sandbox!.RestoreState(sandbox);
            _vn!.RestoreStory(meta.VnNodeId, meta.VnEnding);
            var line = $"loaded slot {slot} (scene {scene}, score {sandbox.Score})";
            _pause?.SetMessage(line);
            _console?.Print(line);
            Log.Info(line);
            return true;
        }
        catch (Exception e) when (e is SaveCorruptedException or SaveVersionException
                                       or InvalidDataException or IOException)
        {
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
            _console?.Print("continue: no valid save");
            return;
        }

        LoadFromSlot(newest);
    }

    /// <summary>UI + gameplay bindings: keys, mouse and gamepad all reach the same actions.</summary>
    static void BindUiDefaults(ActionMap map)
    {
        FocusGraph.BindUiDefaults(map); // the ui_* convention (dpad/arrows/stick) as a base

        // UI: accept/cancel and choice navigation, keyboard + mouse + gamepad.
        map.Bind("ui_accept", Binding.ForKey(GlfwKey.Space));
        map.Bind("ui_accept", Binding.ForKey(GlfwKey.Enter));
        map.Bind("ui_accept", Binding.ForMouseButton(0));
        map.Bind("ui_accept", Binding.ForGamepadButton(GamepadButton.A));
        map.Bind("ui_cancel", Binding.ForGamepadButton(GamepadButton.B));
        map.Bind("ui_up", Binding.ForKey(GlfwKey.W));
        map.Bind("ui_up", Binding.ForKey(GlfwKey.Up));
        map.Bind("ui_up", Binding.ForGamepadButton(GamepadButton.DpadUp));
        map.Bind("ui_down", Binding.ForKey(GlfwKey.S));
        map.Bind("ui_down", Binding.ForKey(GlfwKey.Down));
        map.Bind("ui_down", Binding.ForGamepadButton(GamepadButton.DpadDown));

        // Gameplay: sandbox movement, keyboard + dpad (the left stick is read live).
        map.Bind("left", Binding.ForKey(GlfwKey.A));
        map.Bind("left", Binding.ForKey(GlfwKey.Left));
        map.Bind("left", Binding.ForGamepadButton(GamepadButton.DpadLeft));
        map.Bind("right", Binding.ForKey(GlfwKey.D));
        map.Bind("right", Binding.ForKey(GlfwKey.Right));
        map.Bind("right", Binding.ForGamepadButton(GamepadButton.DpadRight));
        map.Bind("up", Binding.ForKey(GlfwKey.W));
        map.Bind("up", Binding.ForKey(GlfwKey.Up));
        map.Bind("up", Binding.ForGamepadButton(GamepadButton.DpadUp));
        map.Bind("down", Binding.ForKey(GlfwKey.S));
        map.Bind("down", Binding.ForKey(GlfwKey.Down));
        map.Bind("down", Binding.ForGamepadButton(GamepadButton.DpadDown));
    }

    public void Dispose()
    {
        _console?.Dispose();   // draws through the overlay's context — dispose first
        _renderer?.Dispose();  // owns the overlay (context, backend, render pass)
        _window?.Dispose();
        _hub?.Dispose();
        _audio?.Dispose();
    }
}
