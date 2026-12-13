using System.Diagnostics;
using System.Globalization;

namespace AmoyFeels;

/// <summary>
/// Built-in dev-time GameLink host owned by <see cref="Game"/>.
/// Automatically exposes live stats, time controls (pause/resume/step/timescale),
/// console verbs, runtime Hierarchy + editable Inspector (Game/Window, Time,
/// Renderer, Audio &amp; Buses), and read-only framebuffer capture for AmoyFeels Hub
/// and AI coding agents — with zero boilerplate in game code.
///
/// Enabled policy: <c>AMOY_GAMELINK=1</c> forces on (set by AmoyFeels Hub Play and
/// <c>amoyfeels run</c>), <c>AMOY_GAMELINK=0</c> forces off, otherwise
/// <see cref="LinkOptions.BuildDefaultEnabled"/> (false in shipped Release builds).
/// AOT-safe: zero reflection.
/// </summary>
internal sealed class GameLinkHost : IDisposable
{
    private const int IdGame = 1;
    private const int IdTime = 2;
    private const int IdRenderer = 3;
    private const int IdAudio = 4;
    private const int IdBusBase = 100;

    private readonly Game _game;
    private readonly string _title;
    private readonly LinkServer _server;
    private readonly Queue<Action> _queue = new();

    private readonly object _frameGate = new();
    private bool _frameRequested;
    private ManualResetEventSlim? _frameReady;
    private byte[]? _frameBytes;
    private FrameCapture? _linkCapture;

    private string? _pendingScreenshotPath;
    private FrameCapture? _shotCapture;
    private string? _shotActivePath;

    private double _smoothedFps;
    private double _lastFrameMs;
    private long _updates;
    private int _lastEntityCount = 4;

    public GameLinkHost(Game game, string title)
    {
        _game = game;
        _title = title;

        var linkEnv = Environment.GetEnvironmentVariable("AMOY_GAMELINK");
        var enabled = linkEnv switch
        {
            "0" => false,
            "1" => true,
            _ => LinkOptions.BuildDefaultEnabled,
        };

        var verbs = new VerbRegistry();
        var inspect = new InspectRegistry();

        if (enabled)
        {
            RegisterBuiltInVerbs(verbs);
            RegisterBuiltInInspectors(inspect);
            _game.InvokeConfigureGameLink(verbs, inspect);
        }

        _server = new LinkServer(
            new LinkOptions
            {
                Enabled = enabled,
                Name = title,
                Version = "0.1.0",
                Marshal = a =>
                {
                    lock (_queue)
                        _queue.Enqueue(a);
                },
            },
            statsPoll: PollStats,
            verbs: verbs,
            worldPoll: PollWorld,
            inspect: inspect,
            framePoll: CaptureLinkFrame);
    }

    public bool Running => _server.Running;

    public int Port => _server.Port;

    public void Start()
    {
        _server.Start();
        if (_server.Running)
        {
            var msg = $"[amoyfeels] {_title} ready (GameLink localhost:{_server.Port})";
            Console.WriteLine(msg);
            _server.Log("info", msg);
        }
    }

    public void Log(string level, string msg)
    {
        if (_server.Running)
            _server.Log(level, msg);
    }

    /// <summary>Drains marshalled console/inspector actions on the main thread.</summary>
    public void Pump()
    {
        if (!_server.Running)
            return;

        while (true)
        {
            Action? next = null;
            lock (_queue)
            {
                if (_queue.Count > 0)
                    next = _queue.Dequeue();
            }
            if (next is null)
                break;
            next();
        }
    }

    /// <summary>Records wall-clock frame timing after each frame.</summary>
    public void RecordFrame(float realDeltaSeconds, double frameWallMs, bool gameplayAdvanced)
    {
        _lastFrameMs = frameWallMs;
        if (realDeltaSeconds > 1e-5f)
        {
            var inst = 1.0 / realDeltaSeconds;
            _smoothedFps = _smoothedFps <= 0.0 ? inst : (_smoothedFps * 0.9 + inst * 0.1);
        }
        if (gameplayAdvanced)
            _updates++;
    }

    /// <summary>Called inside BeginFrame..EndFrame after DrawOverlay() to arm a GPU capture if requested.</summary>
    public void ArmCapture(Renderer renderer)
    {
        if (!_server.Running)
            return;

        if (_pendingScreenshotPath is not null && _shotCapture is null)
        {
            _shotActivePath = _pendingScreenshotPath;
            _pendingScreenshotPath = null;
            try
            {
                if (renderer.CanCaptureFrame)
                    _shotCapture = renderer.CaptureFrame();
                else
                    _shotActivePath = null;
            }
            catch
            {
                _shotActivePath = null;
            }
            return;
        }

        bool wantsLink;
        lock (_frameGate)
            wantsLink = _frameRequested;

        if (wantsLink && _linkCapture is null)
        {
            try
            {
                if (renderer.CanCaptureFrame)
                    _linkCapture = renderer.CaptureFrame();
                else
                    CompleteLinkFrame(null);
            }
            catch
            {
                CompleteLinkFrame(null);
            }
        }
    }

    /// <summary>Called immediately after Renderer.EndFrame() to encode armed captures.</summary>
    public void FinishCapture()
    {
        if (_shotCapture is not null)
        {
            var target = _shotActivePath;
            try
            {
                if (target is not null)
                {
                    _shotCapture.SavePng(target);
                    var line = $"screenshot: saved {target}";
                    Console.WriteLine(line);
                    _server.Log("info", line);
                }
            }
            catch (Exception ex)
            {
                _server.Log("error", $"screenshot failed: {ex.Message}");
            }
            finally
            {
                _shotCapture = null;
                _shotActivePath = null;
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
            finally
            {
                _linkCapture = null;
            }
        }
    }

    private void RegisterBuiltInVerbs(VerbRegistry verbs)
    {
        TimeVerbs.Register(verbs, new TimeControl
        {
            State = () => new TimeState
            {
                Paused = _game.GameplayClock.Paused,
                Scale = _game.GameplayClock.TimeScale,
                Updates = _updates,
                Total = _game.GameplayClock.Total,
                TotalUnscaled = _game.GameplayClock.TotalUnscaled,
            },
            SetPaused = v =>
            {
                _game.GameplayClock.Paused = v;
                _server.Log("info", v ? "gameplay paused" : "gameplay resumed");
            },
            SetScale = s =>
            {
                _game.GameplayClock.TimeScale = s;
                _server.Log("info", string.Create(CultureInfo.InvariantCulture, $"timescale = {s:0.###}"));
            },
            Step = n =>
            {
                _game.StepFromLink(n);
                _updates += n;
            },
        });

        verbs.Register("stats", "stats", "Print FPS, frame time, renderer counters and memory", _ =>
        {
            var s = PollStats();
            return string.Create(CultureInfo.InvariantCulture,
                $"{s.GameName}: {s.Fps:F1} FPS ({s.FrameMs:F2} ms) | draws={s.DrawCalls} sprites={s.Sprites} | mem={s.ManagedBytes / 1_000_000.0:F1} MB");
        });

        verbs.Register("volume", "volume <bus> <0..1>", "Set a mixing bus volume (master, music, sfx, ...)", arg =>
        {
            var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !FieldText.TryFloat(parts[1], out var val))
                return "usage: volume <bus> <0..1>";
            var bus = FindBusIgnoreCase(parts[0]);
            if (bus is null)
                return $"volume: unknown bus '{parts[0]}'";
            bus.Gain = Math.Clamp(val, 0f, 1f);
            _server.Log("info", string.Create(CultureInfo.InvariantCulture, $"audio: {bus.Name}.gain = {bus.Gain:F2}"));
            return string.Create(CultureInfo.InvariantCulture, $"volume: {bus.Name} = {bus.Gain:F2}");
        });

        verbs.Register("vsync", "vsync <on|off>", "Toggle renderer vsync", arg =>
        {
            var mode = arg.Trim();
            if (!mode.Equals("on", StringComparison.OrdinalIgnoreCase) &&
                !mode.Equals("off", StringComparison.OrdinalIgnoreCase))
                return "usage: vsync <on|off>";
            var on = mode.Equals("on", StringComparison.OrdinalIgnoreCase);
            var ok = _game.SetVsyncFromLink(on);
            var pm = _game.RendererOrNull?.PresentModeName ?? "?";
            _server.Log("info", $"vsync {(on ? "on" : "off")} -> {pm}");
            return ok ? $"vsync {(on ? "on" : "off")} -> {pm}" : $"vsync change unsupported (staying on {pm})";
        });

        verbs.Register("settings", "settings", "Toggle the built-in player settings overlay", _ =>
        {
            _game.Settings.Toggle();
            return $"settings: {(_game.Settings.Visible ? "open" : "closed")}";
        });

        verbs.Register("screenshot", "screenshot [path]", "Save a PNG of the next rendered frame", arg =>
        {
            var path = string.IsNullOrWhiteSpace(arg)
                ? string.Create(CultureInfo.InvariantCulture, $"shot-{DateTime.UtcNow:yyyyMMdd-HHmmss}.png")
                : arg.Trim();
            _pendingScreenshotPath = path;
            return $"screenshot: armed -> {path}";
        });

        verbs.Register("quit", "quit", "Close the game window", _ =>
        {
            _game.RequestCloseFromLink();
            return "quitting";
        });
    }

    private void RegisterBuiltInInspectors(InspectRegistry inspect)
    {
        inspect.Register(
            "Window",
            id =>
            {
                if (id != IdGame || _game.WindowOrNull is not { } win)
                    return Array.Empty<FieldDesc>();
                var sz = win.Size;
                var fb = win.FramebufferSize;
                return
                [
                    new FieldDesc { Name = "title", Kind = FieldKind.String, Value = _title, Writable = false },
                    new FieldDesc { Name = "size", Kind = FieldKind.Vec2, Value = FieldText.Vec2(sz.X, sz.Y), Writable = false },
                    new FieldDesc { Name = "framebuffer", Kind = FieldKind.Vec2, Value = FieldText.Vec2(fb.X, fb.Y), Writable = false },
                    new FieldDesc { Name = "vsync", Kind = FieldKind.Bool, Value = FieldText.Bool(_game.ConfigCurrent.Vsync), Writable = true },
                    new FieldDesc { Name = "fullscreen", Kind = FieldKind.Bool, Value = FieldText.Bool(win.IsFullscreen), Writable = true },
                ];
            },
            (id, field, value) =>
            {
                if (id != IdGame) return;
                if (field == "vsync" && bool.TryParse(value, out var vs))
                    _game.SetVsyncFromLink(vs);
                else if (field == "fullscreen" && bool.TryParse(value, out var fs))
                    _game.SetFullscreenFromLink(fs);
            });

        inspect.Register(
            "GameClock",
            id =>
            {
                if (id != IdTime)
                    return Array.Empty<FieldDesc>();
                var c = _game.GameplayClock;
                return
                [
                    new FieldDesc { Name = "paused", Kind = FieldKind.Bool, Value = FieldText.Bool(c.Paused), Writable = true },
                    new FieldDesc { Name = "scale", Kind = FieldKind.Float, Value = FieldText.Float(c.TimeScale), Writable = true },
                    new FieldDesc { Name = "total", Kind = FieldKind.Float, Value = FieldText.Float(c.Total), Writable = false },
                    new FieldDesc { Name = "unscaled", Kind = FieldKind.Float, Value = FieldText.Float(c.TotalUnscaled), Writable = false },
                    new FieldDesc { Name = "updates", Kind = FieldKind.Int, Value = FieldText.Int(_updates), Writable = false },
                ];
            },
            (id, field, value) =>
            {
                if (id != IdTime) return;
                if (field == "paused" && bool.TryParse(value, out var p))
                    _game.GameplayClock.Paused = p;
                else if (field == "scale" && FieldText.TryFloat(value, out var s) && s >= 0f)
                    _game.GameplayClock.TimeScale = s;
            });

        inspect.Register(
            "Renderer",
            id =>
            {
                if (id != IdRenderer || _game.RendererOrNull is not { } r)
                    return Array.Empty<FieldDesc>();
                var rs = r.Stats;
                return
                [
                    new FieldDesc { Name = "presentMode", Kind = FieldKind.String, Value = r.PresentModeName, Writable = false },
                    new FieldDesc { Name = "drawCalls", Kind = FieldKind.Int, Value = FieldText.Int(rs.DrawCalls), Writable = false },
                    new FieldDesc { Name = "batches", Kind = FieldKind.Int, Value = FieldText.Int(rs.Batches), Writable = false },
                    new FieldDesc { Name = "sprites", Kind = FieldKind.Int, Value = FieldText.Int(rs.SpritesDrawn), Writable = false },
                    new FieldDesc { Name = "texBinds", Kind = FieldKind.Int, Value = FieldText.Int(rs.TextureBinds), Writable = false },
                    new FieldDesc { Name = "vertices", Kind = FieldKind.Int, Value = FieldText.Int(rs.Vertices), Writable = false },
                    new FieldDesc { Name = "canCapture", Kind = FieldKind.Bool, Value = FieldText.Bool(r.CanCaptureFrame), Writable = false },
                ];
            });

        inspect.Register(
            "AudioMixer",
            id =>
            {
                if (id != IdAudio)
                    return Array.Empty<FieldDesc>();
                var audio = _game.AudioOrNull;
                var count = audio is null ? 0 : audio.Buses.Count();
                return
                [
                    new FieldDesc { Name = "initialized", Kind = FieldKind.Bool, Value = FieldText.Bool(audio is not null), Writable = false },
                    new FieldDesc { Name = "silent", Kind = FieldKind.Bool, Value = FieldText.Bool(audio?.Silent ?? true), Writable = false },
                    new FieldDesc { Name = "buses", Kind = FieldKind.Int, Value = FieldText.Int(count), Writable = false },
                ];
            });

        inspect.Register(
            "AudioBus",
            id =>
            {
                var bus = BusForEntityId(id);
                if (bus is null)
                    return Array.Empty<FieldDesc>();
                return
                [
                    new FieldDesc { Name = "name", Kind = FieldKind.String, Value = bus.Name, Writable = false },
                    new FieldDesc { Name = "gain", Kind = FieldKind.Float, Value = FieldText.Float(bus.Gain), Writable = true },
                    new FieldDesc { Name = "effective", Kind = FieldKind.Float, Value = FieldText.Float(bus.EffectiveGain), Writable = false },
                    new FieldDesc { Name = "mute", Kind = FieldKind.Bool, Value = FieldText.Bool(bus.Mute), Writable = true },
                    new FieldDesc { Name = "solo", Kind = FieldKind.Bool, Value = FieldText.Bool(bus.Solo), Writable = true },
                ];
            },
            (id, field, value) =>
            {
                var bus = BusForEntityId(id);
                if (bus is null) return;
                if (field == "gain" && FieldText.TryFloat(value, out var g))
                    bus.Gain = Math.Clamp(g, 0f, 1f);
                else if (field == "mute" && bool.TryParse(value, out var m))
                    bus.Mute = m;
                else if (field == "solo" && bool.TryParse(value, out var s))
                    bus.Solo = s;
            });
    }

    private Bus? FindBusIgnoreCase(string name)
    {
        var audio = _game.AudioOrNull;
        if (audio is null) return null;
        var exact = audio.FindBus(name);
        if (exact is not null) return exact;
        foreach (var b in audio.Buses)
        {
            if (string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))
                return b;
        }
        return null;
    }

    private Bus? BusForEntityId(int id)
    {
        if (id < IdBusBase) return null;
        var audio = _game.AudioOrNull;
        if (audio is null) return null;
        var idx = id - IdBusBase;
        var i = 0;
        foreach (var bus in audio.Buses)
        {
            if (i == idx) return bus;
            i++;
        }
        return null;
    }

    private WorldInfo PollWorld()
    {
        var info = new WorldInfo { Seq = (int)_updates };
        info.Entities.Add(new EntityInfo { Id = IdGame, Name = _title, Parent = 0 });
        info.Entities.Add(new EntityInfo { Id = IdTime, Name = "Time", Parent = IdGame });
        info.Entities.Add(new EntityInfo { Id = IdRenderer, Name = "Renderer", Parent = IdGame });
        info.Entities.Add(new EntityInfo { Id = IdAudio, Name = "Audio", Parent = IdGame });

        if (_game.AudioOrNull is { } audio)
        {
            var idx = 0;
            foreach (var bus in audio.Buses)
            {
                info.Entities.Add(new EntityInfo
                {
                    Id = IdBusBase + idx,
                    Name = $"Bus: {bus.Name}",
                    Parent = IdAudio,
                });
                idx++;
            }
        }

        _game.InvokePopulateHierarchy(info.Entities);
        _lastEntityCount = info.Entities.Count;
        return info;
    }

    private StatsSnapshot PollStats()
    {
        var rs = _game.RendererOrNull?.Stats ?? default;
        return new StatsSnapshot
        {
            Fps = _smoothedFps,
            FrameMs = _lastFrameMs,
            DrawCalls = rs.DrawCalls,
            Batches = rs.Batches,
            Sprites = rs.SpritesDrawn,
            TextureBinds = rs.TextureBinds,
            Vertices = rs.Vertices,
            Indices = rs.Indices,
            Entities = _lastEntityCount,
            Bodies = 0,
            Particles = 0,
            ManagedBytes = GC.GetTotalMemory(false),
            GameName = _title,
            Frame = rs.Frames,
        };
    }

    private byte[]? CaptureLinkFrame()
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

        if (!ready.Wait(TimeSpan.FromSeconds(2)))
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

    private void CompleteLinkFrame(byte[]? bytes)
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

    public void Dispose()
    {
        CompleteLinkFrame(null);
        _server.Dispose();
    }
}
