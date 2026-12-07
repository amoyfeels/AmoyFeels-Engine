using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AmoyFeels;

/// <summary>
/// The game-side link: a tiny localhost HTTP server (BCL HttpListener, no ASP.NET)
/// that exposes stats, logs and console verbs to the AmoyFeels Panel and to agents.
///
/// Endpoints (all except /hello require the <c>X-GameLink-Token</c> header):
/// <list type="bullet">
/// <item><c>GET /hello</c> → {"name","version"}</item>
/// <item><c>GET /stats</c> → nested counters (see <see cref="StatsSnapshot"/>)</item>
/// <item><c>GET /logs?since=N</c> → {"entries":[{seq,t,level,msg}]} (ring buffer, monotonic seq)</item>
/// <item><c>GET /commands</c> → {"verbs":[{name,help,usage}]}</item>
/// <item><c>POST /console</c> body {"cmd":"music calm"} → {"ok","output"}</item>
/// <item><c>GET /world?since=N</c> → {"seq","total","entities":[{id,name,parent,components}]} (rows capped at 1024; since == seq → empty list = unchanged)</item>
/// <item><c>POST /world/field</c> body {"entity","type","field","value"} → {"ok","output"|"error"} (marshalled like /console)</item>
/// <item><c>GET /frame</c> → image/png bytes when the game wires a frame provider; JSON error otherwise</item>
/// </list>
///
/// Threading contract: handlers and the stats poll run on the link's HTTP thread
/// unless <see cref="LinkOptions.Marshal"/> is set — then command handlers run
/// through that marshaller (the game drains its queue per frame via its own pump)
/// and callers block at most <see cref="CommandTimeout"/> for the output. Games
/// whose verbs touch thread-sensitive state (renderer, scene) SHOULD marshal.
/// Stats polls are plain counter reads; racy reads of ints are acceptable by design.
///
/// Discovery: on Start, a JSON file is written to
/// <c>~/.amoyfeels/gamelinks/&lt;name&gt;-&lt;pid&gt;.json</c> (or
/// <see cref="LinkOptions.Directory"/>) carrying name/pid/port/token/startedAt/
/// version — the Panel scans that directory. Removed on Dispose.
/// </summary>
public sealed class LinkServer : IDisposable
{
    private const int RingCapacity = 512;
    private const int EntityCap = 1024;

    private readonly LinkOptions _options;
    private readonly Func<StatsSnapshot>? _stats;
    private readonly VerbRegistry _verbs;
    private readonly Func<WorldInfo>? _world;
    private readonly InspectRegistry? _inspect;
    private readonly Func<byte[]?>? _frame;
    private readonly object _logGate = new();
    private readonly LogEntry[] _ring = new LogEntry[RingCapacity];
    private long _logSeq;
    private HttpListener? _listener;
    private Thread? _acceptThread;
    private volatile bool _running;
    private bool _disposed;
    private string? _discoveryPath;
    private string _token;

    public LinkServer(LinkOptions options, Func<StatsSnapshot>? statsPoll = null, VerbRegistry? verbs = null,
        Func<WorldInfo>? worldPoll = null, InspectRegistry? inspect = null, Func<byte[]?>? framePoll = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _stats = statsPoll;
        _verbs = verbs ?? new VerbRegistry();
        _world = worldPoll;
        _inspect = inspect;
        _frame = framePoll;
        _token = options.Token ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    }

    /// <summary>True while the listener is accepting requests.</summary>
    public bool Running => _running;

    /// <summary>The bound loopback port (0 until <see cref="Start"/>).</summary>
    public int Port { get; private set; }

    /// <summary>The session token clients must send (generated when not supplied).</summary>
    public string Token => _token;

    /// <summary>How long a marshalled command waits for the game to pump it.</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The verb registry backing /commands and /console.</summary>
    public VerbRegistry Verbs => _verbs;

    /// <summary>
    /// Starts serving on an ephemeral loopback port and writes the discovery file.
    /// No-op when <see cref="LinkOptions.Enabled"/> is false.
    /// </summary>
    public void Start()
    {
        if (!_options.Enabled || _running)
            return;

        Port = PickFreePort();
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        _listener.Start();
        _running = true;

        WriteDiscovery();
        _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "AmoyFeels.GameLink" };
        _acceptThread.Start();
    }

    /// <summary>Appends a line to the ring buffer served by /logs.</summary>
    public void Log(string level, string msg)
    {
        lock (_logGate)
        {
            var slot = (int)(_logSeq % RingCapacity);
            _ring[slot] = new LogEntry
            {
                Seq = _logSeq + 1,
                T = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Level = level ?? "info",
                Msg = msg ?? string.Empty,
            };
            _logSeq++;
        }
    }

    /// <summary>Entries with Seq greater than <paramref name="since"/>, oldest first.</summary>
    public LogEntry[] EntriesSince(long since)
    {
        lock (_logGate)
        {
            var result = new List<LogEntry>();
            // Ring walk in sequence order (the buffer holds the newest RingCapacity).
            var start = Math.Max(0, _logSeq - RingCapacity);
            for (var i = start; i < _logSeq; i++)
            {
                var e = _ring[(int)(i % RingCapacity)];
                if (e.Seq > since && e.Seq != 0)
                    result.Add(e);
            }
            return result.ToArray();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _running = false;
        try { _listener?.Stop(); } catch { /* already stopped */ }
        _listener?.Close();
        if (_acceptThread is { IsAlive: true })
            _acceptThread.Join(500);
        if (_discoveryPath is not null)
        {
            try { File.Delete(_discoveryPath); } catch { /* best effort */ }
            _discoveryPath = null;
        }
    }

    // ------------------------------------------------------------------ serving

    private void AcceptLoop()
    {
        while (_running && _listener is { IsListening: true })
        {
            HttpListenerContext ctx;
            try
            {
                ctx = _listener.GetContext();
            }
            catch (Exception)
            {
                break; // listener stopped
            }
            try
            {
                Handle(ctx);
            }
            catch (Exception e)
            {
                try
                {
                    WriteJson(ctx, 500, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", e.Message);
                    });
                }
                catch { /* client gone */ }
            }
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var path = req.Url?.AbsolutePath ?? "/";

        if (string.Equals(path, "/hello", StringComparison.OrdinalIgnoreCase))
        {
            WriteJson(ctx, 200, w =>
            {
                w.WriteString("name", _options.Name);
                w.WriteString("version", _options.Version);
            });
            return;
        }

        if (!Authorized(req))
        {
            WriteJson(ctx, 401, w =>
            {
                w.WriteBoolean("ok", false);
                w.WriteString("error", "unauthorized");
            });
            return;
        }

        switch (path.ToLowerInvariant())
        {
            case "/stats":
            {
                var s = _stats?.Invoke() ?? default;
                WriteJson(ctx, 200, w =>
                {
                    w.WriteNumber("fps", s.Fps);
                    w.WriteNumber("frameMs", s.FrameMs);
                    w.WritePropertyName("renderer");
                    w.WriteStartObject();
                    w.WriteNumber("drawCalls", s.DrawCalls);
                    w.WriteNumber("batches", s.Batches);
                    w.WriteNumber("sprites", s.Sprites);
                    w.WriteNumber("textureBinds", s.TextureBinds);
                    w.WriteNumber("vertices", s.Vertices);
                    w.WriteNumber("indices", s.Indices);
                    w.WriteEndObject();
                    w.WritePropertyName("world");
                    w.WriteStartObject();
                    w.WriteNumber("entities", s.Entities);
                    w.WriteNumber("bodies", s.Bodies);
                    w.WriteNumber("particles", s.Particles);
                    w.WriteEndObject();
                    w.WritePropertyName("memory");
                    w.WriteStartObject();
                    w.WriteNumber("managedBytes", s.ManagedBytes);
                    w.WriteEndObject();
                    w.WritePropertyName("game");
                    w.WriteStartObject();
                    w.WriteString("name", s.GameName ?? _options.Name);
                    w.WriteNumber("frame", s.Frame);
                    w.WriteEndObject();
                });
                return;
            }
            case "/logs":
            {
                long since = 0;
                var q = req.QueryString["since"];
                if (q is not null)
                    long.TryParse(q, out since);
                var entries = EntriesSince(since);
                WriteJson(ctx, 200, w =>
                {
                    w.WritePropertyName("entries");
                    w.WriteStartArray();
                    foreach (var e in entries)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("seq", e.Seq);
                        w.WriteNumber("t", e.T);
                        w.WriteString("level", e.Level);
                        w.WriteString("msg", e.Msg);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                });
                return;
            }
            case "/commands":
            {
                var verbs = _verbs.List();
                WriteJson(ctx, 200, w =>
                {
                    w.WritePropertyName("verbs");
                    w.WriteStartArray();
                    foreach (var v in verbs)
                    {
                        w.WriteStartObject();
                        w.WriteString("name", v.Name);
                        w.WriteString("help", v.Help);
                        w.WriteString("usage", v.Usage);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                });
                return;
            }
            case "/world":
            {
                long since = 0;
                var q = req.QueryString["since"];
                if (q is not null)
                    long.TryParse(q, out since);
                var world = _world?.Invoke() ?? new WorldInfo();
                var unchanged = since != 0 && since == world.Seq;
                var rows = world.Entities;
                WriteJson(ctx, 200, w =>
                {
                    w.WriteNumber("seq", world.Seq);
                    w.WriteNumber("total", rows.Count);
                    w.WritePropertyName("entities");
                    w.WriteStartArray();
                    if (!unchanged)
                    {
                        var cap = Math.Min(rows.Count, EntityCap);
                        for (var i = 0; i < cap; i++)
                        {
                            var e = rows[i];
                            w.WriteStartObject();
                            w.WriteNumber("id", e.Id);
                            w.WriteString("name", e.Name);
                            w.WriteNumber("parent", e.Parent);
                            w.WritePropertyName("components");
                            w.WriteStartArray();
                            if (_inspect is not null)
                            {
                                foreach (var c in _inspect.DescribeEntity(e.Id))
                                {
                                    w.WriteStartObject();
                                    w.WriteString("type", c.TypeName);
                                    w.WritePropertyName("fields");
                                    w.WriteStartArray();
                                    foreach (var f in c.Fields)
                                    {
                                        w.WriteStartObject();
                                        w.WriteString("name", f.Name);
                                        w.WriteString("kind", InspectRegistry.KindName(f.Kind));
                                        w.WriteString("value", f.Value);
                                        w.WriteBoolean("writable", f.Writable);
                                        w.WriteEndObject();
                                    }
                                    w.WriteEndArray();
                                    w.WriteEndObject();
                                }
                            }
                            w.WriteEndArray();
                            w.WriteEndObject();
                        }
                    }
                    w.WriteEndArray();
                });
                return;
            }
            case "/world/field":
            {
                if (!string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, 405, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "POST required");
                    });
                    return;
                }
                if (_inspect is null)
                {
                    WriteJson(ctx, 501, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "inspection not enabled");
                    });
                    return;
                }
                int entity = 0;
                string? type = null, field = null, value = null;
                try
                {
                    using var body = JsonDocument.Parse(req.InputStream);
                    var root = body.RootElement;
                    if (root.TryGetProperty("entity", out var en))
                        entity = en.GetInt32();
                    if (root.TryGetProperty("type", out var t))
                        type = t.GetString();
                    if (root.TryGetProperty("field", out var fl))
                        field = fl.GetString();
                    if (root.TryGetProperty("value", out var v))
                        value = v.GetString();
                }
                catch (Exception) when (req.InputStream.CanRead)
                {
                    // malformed body / wrong token types → the 400 below
                }
                if (type is null || field is null || value is null)
                {
                    WriteJson(ctx, 400, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "body must be {\"entity\":N,\"type\":\"...\",\"field\":\"...\",\"value\":\"...\"}");
                    });
                    return;
                }
                var inspect = _inspect;
                var ok = false;
                var setErr = "not executed";
                var ran = RunOnGameThread(
                    () => { ok = inspect.SetField(entity, type!, field!, value!, out var e); setErr = e; },
                    out var marshalErr);
                if (!ran)
                {
                    WriteJson(ctx, 200, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", marshalErr);
                    });
                    return;
                }
                WriteJson(ctx, 200, w =>
                {
                    w.WriteBoolean("ok", ok);
                    if (ok)
                        w.WriteString("output", $"{type}.{field} = {value}");
                    else
                        w.WriteString("error", setErr);
                });
                return;
            }
            case "/console":
            {
                if (!string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, 405, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "POST required");
                    });
                    return;
                }
                string? cmd = null;
                try
                {
                    using var body = JsonDocument.Parse(req.InputStream);
                    if (body.RootElement.TryGetProperty("cmd", out var c))
                        cmd = c.GetString();
                }
                catch (JsonException)
                {
                    // fall through to the 400 below
                }
                if (string.IsNullOrWhiteSpace(cmd))
                {
                    WriteJson(ctx, 400, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "body must be {\"cmd\":\"...\"}");
                    });
                    return;
                }
                var ok = ExecuteCommand(cmd!, out var output);
                WriteJson(ctx, 200, w =>
                {
                    w.WriteBoolean("ok", ok);
                    w.WriteString("output", output);
                });
                return;
            }
            case "/frame":
            {
                if (!string.Equals(req.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, 405, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "GET required");
                    });
                    return;
                }
                if (_frame is null)
                {
                    WriteJson(ctx, 501, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "frame capture not enabled");
                    });
                    return;
                }
                byte[]? frame;
                try
                {
                    frame = _frame();
                }
                catch (Exception e)
                {
                    WriteJson(ctx, 500, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", e.Message);
                    });
                    return;
                }
                if (frame is null || frame.Length == 0)
                {
                    WriteJson(ctx, 503, w =>
                    {
                        w.WriteBoolean("ok", false);
                        w.WriteString("error", "frame unavailable");
                    });
                    return;
                }
                WriteBytes(ctx, 200, frame, "image/png");
                return;
            }
            default:
                WriteJson(ctx, 404, w =>
                {
                    w.WriteBoolean("ok", false);
                    w.WriteString("error", "not found");
                });
                return;
        }
    }

    private bool ExecuteCommand(string cmd, out string output)
    {
        if (_options.Marshal is null)
            return _verbs.TryExecute(cmd, out output);

        // Marquee path: run the handler where the game says is safe, and wait for it.
        string captured = string.Empty;
        var ok = false;
        var done = new ManualResetEventSlim(false);
        _options.Marshal(() =>
        {
            ok = _verbs.TryExecute(cmd, out captured);
            done.Set();
        });
        if (!done.Wait(CommandTimeout))
        {
            output = "command timed out (game did not pump the link queue)";
            return false;
        }
        output = captured;
        return ok;
    }

    /// <summary>Runs an action on the game thread via <see cref="LinkOptions.Marshal"/> (inline when unset).</summary>
    private bool RunOnGameThread(Action action, out string error)
    {
        if (_options.Marshal is null)
        {
            try
            {
                action();
                error = string.Empty;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        var captured = string.Empty;
        var done = new ManualResetEventSlim(false);
        _options.Marshal(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                captured = e.Message;
            }
            done.Set();
        });
        if (!done.Wait(CommandTimeout))
        {
            error = "command timed out (game did not pump the link queue)";
            return false;
        }
        error = captured;
        return true;
    }

    private bool Authorized(HttpListenerRequest req)
    {
        var header = req.Headers["X-GameLink-Token"];
        return header is not null && string.Equals(header, _token, StringComparison.Ordinal);
    }

    private static void WriteBytes(HttpListenerContext ctx, int status, byte[] bytes, string contentType)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = contentType;
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.KeepAlive = true;
        ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        ctx.Response.Close();
    }

    private static void WriteJson(HttpListenerContext ctx, int status, Action<Utf8JsonWriter> write)
    {
        // Pooled buffer, grown on overflow (a big /world payload must not die on a
        // non-expandable MemoryStream — caught live, fixed here; see the smoke's
        // "world: large payload" regression check). The write lambdas are pure
        // serializers, so a retry is safe.
        var size = 4096;
        while (true)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(size);
            try
            {
                using var ms = new MemoryStream(buffer, 0, buffer.Length, writable: true, publiclyVisible: true);
                try
                {
                    using (var w = new Utf8JsonWriter(ms))
                    {
                        w.WriteStartObject();
                        write(w);
                        w.WriteEndObject();
                    }
                }
                catch (NotSupportedException) when (size < 1 << 20)
                {
                    size *= 4; // "Memory stream is not expandable" — retry bigger
                    continue;
                }
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentEncoding = Encoding.UTF8;
                ctx.Response.KeepAlive = true; // loopback probes reuse the connection
                // Position, not Length: a MemoryStream over a rented segment has
                // Length == segment size; Position is what the writer actually wrote.
                var len = (int)ms.Position;
                ctx.Response.ContentLength64 = len;
                ctx.Response.OutputStream.Write(buffer, 0, len);
                ctx.Response.Close();
                return;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    private static int PickFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    // ---------------------------------------------------------------- discovery

    private void WriteDiscovery()
    {
        var dir = _options.Directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".amoyfeels", "gamelinks");
        Directory.CreateDirectory(dir);
        var safeName = Sanitize(string.IsNullOrEmpty(_options.Name) ? "game" : _options.Name);
        _discoveryPath = Path.Combine(dir, $"{safeName}-{Environment.ProcessId}.json");
        var json =
            "{" +
            $"\"name\":{JsonEncode(_options.Name)}," +
            $"\"pid\":{Environment.ProcessId}," +
            $"\"port\":{Port}," +
            $"\"token\":{JsonEncode(_token)}," +
            $"\"startedAt\":{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}," +
            $"\"version\":{JsonEncode(_options.Version)}" +
            "}";
        File.WriteAllText(_discoveryPath, json);
    }

    private static string Sanitize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-');
        return sb.ToString();
    }

    private static string JsonEncode(string? s)
    {
        if (s is null)
            return "null";
        using var ms = new MemoryStream(64);
        using (var w = new Utf8JsonWriter(ms))
            w.WriteStringValue(s);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
