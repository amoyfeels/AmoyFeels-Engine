// GameLinkSmoke — headless verification of AmoyFeels.GameLink (no window, no GPU).
// (content bump: initial GameLink/Panel lane — busts the runfile stale-build cache)
// (content bump v2: WriteJson buffer-length fix — bust the cache again)
// (content bump v3: P1 world introspection + time control — bust it once more)
//
// Covers the link seam end-to-end over real HTTP against an in-process LinkServer:
//   /hello        health without a token; /stats rejects missing tokens (401) and
//                 accepts the real one; exact nested stats shape round-trips.
//   VerbRegistry  register (duplicate rejected), execute (+help built-in), list.
//   /console      POST {"cmd"} routes through the registry; ok/output contract.
//   ring buffer   monotonic seq, since-filter.
//   discovery     ~/.amoyfeels/gamelinks file written with valid JSON, removed on dispose.
//   marshal       queued command execution (game-side main-thread pump) works.
//   allocs        200 sequential /stats requests, measured honestly (per-request
//                 process-wide GC delta — HttpListener allocates contexts per
//                 request, so "zero" is the goal of OUR code, reported as-is).
//   inspect (P1)  InspectRegistry describe/SetField (kind validation, invariant),
//   world   (P1)  /world tree shape + since semantics, /world/field via the pump.
//   time    (P1)  pause/resume/step/timescale/time verbs — proven under a de-DE
//                 culture (0.5, never 0,5 — lesson #10) and on a real GameClock.
//
// Run from the repo root:  dotnet run smoke/cpu/GameLinkSmoke.cs

#:project ../../src/AmoyFeels.GameLink/AmoyFeels.GameLink.csproj
#:project ../../src/AmoyFeels.Time/AmoyFeels.Time.csproj

using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using AmoyFeels;
RunChecks();

static void RunChecks()
{
    var failed = 0;

    void Check(bool ok, string name)
    {
        Console.WriteLine($"check: {name} — {(ok ? "ok" : "FAIL")}");
        if (!ok)
        {
            failed++;
            Environment.ExitCode = 1;
        }
    }

    var dir = Path.Combine(Path.GetTempPath(), "gamelink-smoke-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);

    var verbs = new VerbRegistry();
    verbs.Register("volume", "volume <bus> <0..1>", "Set a bus volume",
        args => $"volume: {args}");
    verbs.Register("stats", "stats", "Print stats", _ => "stats: fake line");

    var stats = new StatsSnapshot
    {
        Fps = 60.5, FrameMs = 16.6,
        DrawCalls = 26, Batches = 25, Sprites = 50000, TextureBinds = 26,
        Vertices = 200000, Indices = 300000,
        Entities = 1234, Bodies = 12, Particles = 345,
        ManagedBytes = 12345678,
        GameName = "FakeGame", Frame = 4242,
    };

    // P1 fixtures: an inspectable fake world (1 root, 2+3 children, 4 grandchild —
    // a valid tree) with one describable component per entity.
    var entityFields = new Dictionary<int, Dictionary<string, string>>
    {
        [1] = new() { ["Hp"] = "10", ["Pos"] = "1.5,2.5" },
        [2] = new() { ["Hp"] = "20", ["Pos"] = "0,0" },
        [3] = new() { ["Hp"] = "30", ["Pos"] = "1,1" },
        [4] = new() { ["Hp"] = "40", ["Pos"] = "2,2" },
    };
    var parents = new Dictionary<int, int> { [1] = 0, [2] = 1, [3] = 1, [4] = 2 };
    var worldSeq = 7; // bumped when the "world changes" — clients pass it as since

    var inspect = new InspectRegistry();
    inspect.Register("TestComp",
        id => entityFields.TryGetValue(id, out var f)
            ? new[]
            {
                new FieldDesc { Name = "Hp", Kind = FieldKind.Int, Value = f["Hp"], Writable = true },
                new FieldDesc { Name = "Pos", Kind = FieldKind.Vec2, Value = f["Pos"], Writable = true },
                new FieldDesc { Name = "Label", Kind = FieldKind.String, Value = $"e{id}", Writable = false },
            }
            : Array.Empty<FieldDesc>(),
        (id, field, value) =>
        {
            if (!entityFields.TryGetValue(id, out var f))
                throw new ArgumentException($"unknown entity {id}");
            f[field] = value; // pre-validated + invariant-canonicalized by InspectRegistry
        });

    WorldInfo BuildWorld()
    {
        var w = new WorldInfo { Seq = worldSeq };
        foreach (var kv in parents)
            w.Entities.Add(new EntityInfo { Id = kv.Key, Name = $"e{kv.Key}", Parent = kv.Value });
        w.Entities.Sort((a, b) => a.Id.CompareTo(b.Id)); // deterministic order
        return w;
    }

    var queued = new Queue<Action>();
    using var link = new LinkServer(
        new LinkOptions
        {
            Enabled = true,
            Name = "FakeGame",
            Version = "9.9.9",
            Directory = dir,
            Token = "smoke-token-1234",
            Marshal = a => { lock (queued) queued.Enqueue(a); },
        },
        () => stats, verbs, () => BuildWorld(), inspect, framePoll: () => new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 });
    link.Start();

    var baseUri = $"http://127.0.0.1:{link.Port}";
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

    string Get(string path, string? token, out int status)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, baseUri + path);
        if (token is not null)
            req.Headers.Add("X-GameLink-Token", token);
        var resp = http.Send(req);
        status = (int)resp.StatusCode;
        return resp.Content.ReadAsStringAsync().Result;
    }

    // ---- 1: /hello + token rules --------------------------------------------
    var hello = Get("/hello", null, out var st);
    using var helloDoc = JsonDocument.Parse(hello);
    Check(st == 200 && helloDoc.RootElement.GetProperty("name").GetString() == "FakeGame"
          && helloDoc.RootElement.GetProperty("version").GetString() == "9.9.9",
        "hello: serves name+version with no token");

    // ---- 1b: /frame returns the wired PNG bytes (and auth still applies) ----
    using (var frameReq = new HttpRequestMessage(HttpMethod.Get, baseUri + "/frame"))
    {
        frameReq.Headers.Add("X-GameLink-Token", "smoke-token-1234");
        using var frameResp = http.Send(frameReq);
        var frameBytes = frameResp.Content.ReadAsByteArrayAsync().Result;
        Check((int)frameResp.StatusCode == 200
              && frameResp.Content.Headers.ContentType?.MediaType == "image/png"
              && frameBytes.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 }),
            "frame: /frame serves the provider's PNG bytes with image/png");
    }
    Get("/frame", null, out st);
    Check(st == 401, "frame: /frame without token rejected (401)");

    Get("/stats", null, out st);
    Check(st == 401, "auth: /stats without token rejected (401)");
    Get("/stats", "wrong-token", out st);
    Check(st == 401, "auth: /stats with wrong token rejected (401)");

    // ---- 2: /stats exact shape ---------------------------------------------
    var statsBody = Get("/stats", "smoke-token-1234", out st);
    Check(st == 200, "stats: token accepted");
    using (var doc = JsonDocument.Parse(statsBody))
    {
        var r = doc.RootElement;
        bool Has(string a, string b, double v) =>
            r.GetProperty(a).GetProperty(b).GetDouble() == v;
        Check(r.GetProperty("fps").GetDouble() == 60.5
              && r.GetProperty("frameMs").GetDouble() == 16.6
              && Has("renderer", "drawCalls", 26) && Has("renderer", "batches", 25)
              && Has("renderer", "sprites", 50000) && Has("renderer", "textureBinds", 26)
              && Has("renderer", "vertices", 200000) && Has("renderer", "indices", 300000)
              && Has("world", "entities", 1234) && Has("world", "bodies", 12)
              && Has("world", "particles", 345)
              && Has("memory", "managedBytes", 12345678)
              && r.GetProperty("game").GetProperty("name").GetString() == "FakeGame"
              && r.GetProperty("game").GetProperty("frame").GetInt64() == 4242,
            "stats: nested shape round-trips exactly");
    }

    // ---- 3: VerbRegistry ----------------------------------------------------
    var ok = verbs.TryExecute("volume sfx 0.5", out var out1);
    Check(ok && out1 == "volume: sfx 0.5", "verbs: register+execute returns handler output");
    Check(!verbs.TryExecute("nope", out var out2) && out2.Contains("unknown verb"),
        "verbs: unknown verb reports failure");
    var dupBlocked = false;
    try { verbs.Register("volume", "x", "x", _ => "x"); }
    catch (ArgumentException) { dupBlocked = true; }
    Check(dupBlocked, "verbs: duplicate registration rejected");
    var list = verbs.List();
    Check(list.Count == 3 && list[0].Name == "help" && list[1].Name == "volume",
        "verbs: list is registration order (help first)");
    Check(verbs.Execute("help").Contains("volume <bus> <0..1>"),
        "verbs: built-in help lists usage lines");

    // ---- 4: /console routing -----------------------------------------------
    string Post(string path, string json, string? token, out int status)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, baseUri + path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (token is not null)
            req.Headers.Add("X-GameLink-Token", token);
        var resp = http.Send(req);
        status = (int)resp.StatusCode;
        return resp.Content.ReadAsStringAsync().Result;
    }

    // Marshalled path: handlers are queued (game pump model). The pump thread
    // plays the game's frame loop — every POST blocks until it runs, so it must
    // be running BEFORE the first /console call.
    var pumping = true;
    var pumpThread = new Thread(() =>
    {
        while (Volatile.Read(ref pumping))
        {
            Action? a = null;
            lock (queued) queued.TryDequeue(out a);
            if (a is not null) a();
            else Thread.Sleep(5);
        }
    }) { IsBackground = true };
    pumpThread.Start();

    var consoleBody = Post("/console", "{\"cmd\":\"volume music 0.3\"}", "smoke-token-1234", out st);
    using (var doc = JsonDocument.Parse(consoleBody))
    {
        Check(st == 200 && doc.RootElement.GetProperty("ok").GetBoolean()
              && doc.RootElement.GetProperty("output").GetString() == "volume: music 0.3",
            "console: POST routes through VerbRegistry with ok/output");
    }
    var marshalled = Post("/console", "{\"cmd\":\"stats\"}", "smoke-token-1234", out st);
    Volatile.Write(ref pumping, false);
    pumpThread.Join();
    using (var doc = JsonDocument.Parse(marshalled))
    {
        Check(doc.RootElement.GetProperty("ok").GetBoolean()
              && doc.RootElement.GetProperty("output").GetString() == "stats: fake line",
            "console: marshalled execution (queued + pumped) works");
    }
    Post("/console", "not json", "smoke-token-1234", out st);
    Check(st == 400, "console: malformed body rejected (400)");

    // ---- 5: ring buffer -----------------------------------------------------
    link.Log("info", "first");
    link.Log("warn", "second");
    link.Log("info", "third");
    var logsBody = Get("/logs?since=0", "smoke-token-1234", out st);
    var seqs = new List<long>();
    var msgs = new List<string>();
    using (var doc = JsonDocument.Parse(logsBody))
    {
        foreach (var e in doc.RootElement.GetProperty("entries").EnumerateArray())
        {
            seqs.Add(e.GetProperty("seq").GetInt64());
            msgs.Add(e.GetProperty("msg").GetString()!);
        }
    }
    var monotonic = true;
    for (var i = 1; i < seqs.Count; i++)
        if (seqs[i] <= seqs[i - 1]) monotonic = false;
    Check(st == 200 && seqs.Count == 3 && monotonic && msgs[0] == "first" && msgs[2] == "third",
        "logs: ring buffer seq is monotonic and ordered");
    var sinceBody = Get($"/logs?since={seqs[1]}", "smoke-token-1234", out st);
    using (var doc = JsonDocument.Parse(sinceBody))
    {
        var entries = doc.RootElement.GetProperty("entries");
        Check(entries.GetArrayLength() == 1
              && entries[0].GetProperty("msg").GetString() == "third",
            "logs: since-filter returns only newer entries");
    }

    // ---- 6: discovery file --------------------------------------------------
    var discoveryPath = Path.Combine(dir, "FakeGame-" + Environment.ProcessId + ".json");
    Check(File.Exists(discoveryPath), "discovery: file written on Start");
    using (var doc = JsonDocument.Parse(File.ReadAllText(discoveryPath)))
    {
        var r = doc.RootElement;
        Check(r.GetProperty("name").GetString() == "FakeGame"
              && r.GetProperty("pid").GetInt32() == Environment.ProcessId
              && r.GetProperty("port").GetInt32() == link.Port
              && r.GetProperty("token").GetString() == "smoke-token-1234"
              && r.GetProperty("startedAt").GetInt64() > 0
              && r.GetProperty("version").GetString() == "9.9.9",
            "discovery: JSON carries name/pid/port/token/startedAt/version");
    }

    // ---- 7: allocation honesty (the SERVER loop over /stats) -----------------
    // The probe speaks raw keep-alive HTTP and scans headers at the BYTE level so
    // the client contributes almost no garbage — the measured number is mostly
    // the server side. Floor note: BCL HttpListener allocates its request context
    // per request by design, so the honest claim is "our code adds nothing on top",
    // reported as measured rather than asserted as a hard zero.
    using (var link2 = new LinkServer(
               new LinkOptions { Enabled = true, Name = "AllocProbe", Directory = dir, Token = "t" },
               () => stats))
    {
        link2.Start();
        var tcp = new TcpClient();
        tcp.Connect("127.0.0.1", link2.Port);
        var stream = tcp.GetStream();
        var reqBytes = Encoding.ASCII.GetBytes(
            "GET /stats HTTP/1.1\r\nHost: 127.0.0.1\r\nX-GameLink-Token: t\r\nConnection: keep-alive\r\n\r\n");
        var respBuf = new byte[8192]; // allocated once, outside the measured window

        static bool MatchesAt(byte[] b, int at, string ascii)
        {
            for (var k = 0; k < ascii.Length; k++)
            {
                if (at + k >= b.Length)
                    return false;
                var c = b[at + k];
                if (c >= (byte)'A' && c <= (byte)'Z')
                    c = (byte)(c + 32);
                if (c != (byte)ascii[k])
                    return false;
            }
            return true;
        }

        // Reads one full response (headers + Content-Length body) into respBuf.
        int ReadResponse()
        {
            var n = 0;
            while (true)
            {
                int r;
                try
                {
                    r = stream.Read(respBuf, n, respBuf.Length - n);
                }
                catch (IOException)
                {
                    return -1; // connection reset/closed — caller may reconnect
                }
                if (r <= 0) return -1;
                n += r;
                var headerEnd = -1;
                for (var i = 3; i < n; i++)
                {
                    if (respBuf[i] == (byte)'\n' && respBuf[i - 1] == (byte)'\r'
                        && respBuf[i - 2] == (byte)'\n' && respBuf[i - 3] == (byte)'\r')
                    {
                        headerEnd = i + 1;
                        break;
                    }
                }
                if (headerEnd < 0)
                    continue;
                var cl = -1;
                for (var i = 0; i < headerEnd; i++)
                {
                    if (!MatchesAt(respBuf, i, "content-length:"))
                        continue;
                    var j = i + 15;
                    var v = 0;
                    while (j < headerEnd && respBuf[j] == (byte)' ') j++;
                    while (j < headerEnd && respBuf[j] >= (byte)'0' && respBuf[j] <= (byte)'9')
                    {
                        v = v * 10 + (respBuf[j] - (byte)'0');
                        j++;
                    }
                    cl = v;
                    break;
                }
                if (cl < 0)
                    return -1;
                while (n < headerEnd + cl)
                {
                    r = stream.Read(respBuf, n, respBuf.Length - n);
                    if (r <= 0) return -1;
                    n += r;
                }
                return cl;
            }
        }

        var reconnects = 0;
        void Reconnect()
        {
            try { tcp.Close(); } catch { }
            tcp = new TcpClient(); // a closed TcpClient cannot reconnect
            tcp.Connect("127.0.0.1", link2.Port);
            stream = tcp.GetStream();
            reconnects++;
        }

        stream.Write(reqBytes); // send FIRST, then read (a silent connect gets reset)
        var warm = ReadResponse();
        if (warm < 0)
        {
            Reconnect();
            stream.Write(reqBytes);
            warm = ReadResponse();
        }
        Check(warm > 0, "alloc: raw-socket warmup request served");
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var okCount = 0;
        for (var i = 0; i < 200; i++)
        {
            stream.Write(reqBytes);
            if (ReadResponse() > 0)
                okCount++;
            else
            {
                Reconnect();
                stream.Write(reqBytes);
                if (ReadResponse() > 0)
                    okCount++;
            }
        }
        var perRequest = (GC.GetTotalAllocatedBytes(precise: true) - before) / 200.0;
        Console.WriteLine($"evidence: /stats allocates {perRequest:F0} B/request process-wide "
                          + $"(raw socket; reconnects {reconnects}/200 — reconnect allocs included when keep-alive breaks)");
        Check(okCount == 200, "alloc: 200 raw-socket /stats requests completed");
        Check(perRequest < 16384, // hard budget; the evidence line reports reconnects
            $"alloc: server-side per-request allocation within budget ({perRequest:F0} B, "
            + $"{reconnects} reconnects — best effort, honest measurement)");
    }

    // ---- 8: InspectRegistry (P1) ---------------------------------------------
    var comps = inspect.DescribeEntity(2);
    Check(comps.Count == 1 && comps[0].TypeName == "TestComp" && comps[0].Fields.Count == 3
          && comps[0].Fields[0].Kind == FieldKind.Int,
        "inspect: DescribeEntity returns registered components with kind-annotated fields");
    Check(inspect.DescribeEntity(99).Count == 0,
        "inspect: unknown entity describes empty");
    Check(inspect.SetField(2, "TestComp", "Hp", "99", out _) && entityFields[2]["Hp"] == "99",
        "inspect: SetField applies the canonical value");
    Check(inspect.SetField(2, "TestComp", "Pos", "1.25,2.5", out _) && entityFields[2]["Pos"] == "1.25,2.5",
        "inspect: vec2 field canonicalized invariant (x,y)");
    Check(!inspect.SetField(2, "TestComp", "Hp", "9,5", out var errBad)
          && errBad.Contains("not an integer"),
        "inspect: malformed value rejected by kind (comma decimals never parse)");
    Check(!inspect.SetField(2, "TestComp", "Label", "x", out var errRo)
          && errRo.Contains("read-only"),
        "inspect: read-only field rejected");
    Check(!inspect.SetField(2, "Nope", "Hp", "1", out var errTy)
          && errTy.Contains("unknown component"),
        "inspect: unknown component rejected");
    var inspectDupBlocked = false;
    try { inspect.Register("TestComp", _ => Array.Empty<FieldDesc>()); }
    catch (ArgumentException) { inspectDupBlocked = true; }
    Check(inspectDupBlocked, "inspect: duplicate registration rejected");

    // ---- 9: /world over HTTP (P1) --------------------------------------------
    var worldBody = Get("/world?since=0", "smoke-token-1234", out st);
    using (var doc = JsonDocument.Parse(worldBody))
    {
        var root = doc.RootElement;
        var rows = new List<(int Id, int Parent)>();
        foreach (var e in root.GetProperty("entities").EnumerateArray())
            rows.Add((e.GetProperty("id").GetInt32(), e.GetProperty("parent").GetInt32()));
        var byId = new Dictionary<int, int>();
        foreach (var r in rows)
            byId[r.Id] = r.Parent;
        var treeOk = true;
        foreach (var r in rows)
        {
            var hops = 0;
            var cur = r.Parent;
            while (cur != 0 && hops++ < 64)
                cur = byId.TryGetValue(cur, out var p) ? p : -1;
            if (cur != 0)
                treeOk = false; // orphan or cycle
        }
        Check(st == 200 && root.GetProperty("seq").GetInt32() == 7 && rows.Count == 4 && treeOk,
            "world: /world returns entities whose parent ids form a valid tree");
        var comp = root.GetProperty("entities")[0].GetProperty("components")[0];
        Check(comp.GetProperty("type").GetString() == "TestComp"
              && comp.GetProperty("fields")[0].GetProperty("kind").GetString() == "int"
              && comp.GetProperty("fields")[2].GetProperty("writable").GetBoolean() == false,
            "world: components carry type + kind-annotated fields + writability");
    }
    // Large-payload regression (the live demo caught the non-expandable-buffer bug):
    // 200 extra entities push the response well past the 4KB pooled buffer.
    for (var i = 100; i < 300; i++)
    {
        parents[i] = 0;
        entityFields[i] = new() { ["Hp"] = "1", ["Pos"] = "0,0" };
    }
    var bigBody = Get("/world?since=0", "smoke-token-1234", out st);
    using (var doc = JsonDocument.Parse(bigBody))
    {
        Check(st == 200 && doc.RootElement.GetProperty("total").GetInt32() == 204
              && doc.RootElement.GetProperty("entities").GetArrayLength() == 204,
            "world: large payload (204 entities) serializes past the 4KB buffer");
    }
    for (var i = 100; i < 300; i++)
    {
        parents.Remove(i);
        entityFields.Remove(i);
    }
    var worldSinceBody = Get("/world?since=7", "smoke-token-1234", out st);
    using (var doc = JsonDocument.Parse(worldSinceBody))
    {
        Check(st == 200 && doc.RootElement.GetProperty("entities").GetArrayLength() == 0
              && doc.RootElement.GetProperty("seq").GetInt32() == 7,
            "world: since == seq returns an empty list (unchanged)");
    }
    Get("/world", null, out st);
    Check(st == 401, "world: /world without token rejected (401)");

    // ---- 10: /world/field writes through the marshal pump (P1) -----------------
    var pumping2 = true;
    var pump2 = new Thread(() =>
    {
        while (Volatile.Read(ref pumping2))
        {
            Action? a = null;
            lock (queued) queued.TryDequeue(out a);
            if (a is not null) a();
            else Thread.Sleep(5);
        }
    }) { IsBackground = true };
    pump2.Start();

    var setBody = Post("/world/field",
        "{\"entity\":2,\"type\":\"TestComp\",\"field\":\"Pos\",\"value\":\"3.5,4.5\"}",
        "smoke-token-1234", out st);
    using (var doc = JsonDocument.Parse(setBody))
    {
        Check(st == 200 && doc.RootElement.GetProperty("ok").GetBoolean()
              && entityFields[2]["Pos"] == "3.5,4.5",
            "world: POST /world/field applies through the marshal pump (invariant value)");
    }
    var roBody = Post("/world/field",
        "{\"entity\":2,\"type\":\"TestComp\",\"field\":\"Label\",\"value\":\"x\"}",
        "smoke-token-1234", out st);
    using (var doc = JsonDocument.Parse(roBody))
    {
        Check(st == 200 && !doc.RootElement.GetProperty("ok").GetBoolean()
              && doc.RootElement.GetProperty("error").GetString()!.Contains("read-only"),
            "world: writable=false write rejected with error");
    }
    Post("/world/field", "not json", "smoke-token-1234", out st);
    Check(st == 400, "world: malformed /world/field body rejected (400)");
    Get("/world/field", "smoke-token-1234", out st);
    Check(st == 405, "world: GET /world/field rejected (405)");

    // ---- 11: time-control verbs, proven under a comma-decimal culture --------
    // The fake loop advances `updates` only while running (like the demo's dt>0
    // accounting); the verbs drive it through TimeControl exactly as the demo does.
    long updates = 0;
    var timePaused = false;
    var timeScale = 1f;
    var control = new TimeControl
    {
        State = () => new TimeState
        {
            Paused = timePaused,
            Scale = timeScale,
            Updates = Interlocked.Read(ref updates),
            Total = updates / 60f,
            TotalUnscaled = 12.5f,
        },
        SetPaused = v => timePaused = v,
        SetScale = v => timeScale = v,
        Step = n => Interlocked.Add(ref updates, n),
    };
    TimeVerbs.Register(verbs, control);
    var loopRunning = true;
    var loopThread = new Thread(() =>
    {
        while (Volatile.Read(ref loopRunning))
        {
            if (!Volatile.Read(ref timePaused))
                Interlocked.Increment(ref updates);
            Thread.Sleep(5);
        }
    }) { IsBackground = true };
    loopThread.Start();

    var oldCulture = CultureInfo.CurrentCulture;
    var oldDefault = CultureInfo.DefaultThreadCurrentCulture;
    CultureInfo.CurrentCulture = new CultureInfo("de-DE");
    CultureInfo.DefaultThreadCurrentCulture = new CultureInfo("de-DE");
    try
    {
        var tsBody = Post("/console", "{\"cmd\":\"timescale 0.5\"}", "smoke-token-1234", out st);
        using (var doc = JsonDocument.Parse(tsBody))
        {
            var output = doc.RootElement.GetProperty("output").GetString()!;
            Check(st == 200 && output.Contains("scale = 0.5") && !output.Contains("0,5"),
                "time: timescale parses + reports invariant under de-DE (0.5, never 0,5)");
        }
        Check(Math.Abs(timeScale - 0.5f) < 0.0001f,
            "time: timescale reached the real clock channel");

        var timeBody = Post("/console", "{\"cmd\":\"time\"}", "smoke-token-1234", out st);
        using (var doc = JsonDocument.Parse(timeBody))
        {
            var output = doc.RootElement.GetProperty("output").GetString()!;
            Check(st == 200 && output.Contains("scale = 0.5") && output.Contains("unscaled = 12.5s")
                  && !output.Contains("0,5") && !output.Contains("12,5"),
                "time: `time` output fully invariant under de-DE");
        }

        Post("/console", "{\"cmd\":\"pause\"}", "smoke-token-1234", out st);
        var frozen = Interlocked.Read(ref updates);
        Thread.Sleep(60);
        Get("/stats", "smoke-token-1234", out st);
        Check(st == 200 && Interlocked.Read(ref updates) == frozen,
            "time: pause freezes the update counter while /stats still responds");

        var stepBody = Post("/console", "{\"cmd\":\"step 3\"}", "smoke-token-1234", out st);
        using (var doc = JsonDocument.Parse(stepBody))
        {
            Check(st == 200 && Interlocked.Read(ref updates) == frozen + 3
                  && doc.RootElement.GetProperty("output").GetString()!.Contains("stepped 3"),
                "time: step 3 advances exactly 3 updates while paused");
        }

        Post("/console", "{\"cmd\":\"resume\"}", "smoke-token-1234", out st);
        Thread.Sleep(30);
        var stepRefused = Post("/console", "{\"cmd\":\"step 1\"}", "smoke-token-1234", out st);
        using (var doc = JsonDocument.Parse(stepRefused))
        {
            Check(doc.RootElement.GetProperty("output").GetString()!.Contains("not paused"),
                "time: step while running is refused");
        }
        var flowing = Interlocked.Read(ref updates);
        Thread.Sleep(60);
        Check(Interlocked.Read(ref updates) > flowing,
            "time: resume lets updates flow again");
    }
    finally
    {
        CultureInfo.CurrentCulture = oldCulture;
        CultureInfo.DefaultThreadCurrentCulture = oldDefault;
    }
    Volatile.Write(ref pumping2, false);
    pump2.Join();
    Volatile.Write(ref loopRunning, false);
    loopThread.Join();

    // ---- 12: timescale on the real GameClock (AmoyFeels.Time semantics) -------
    var clock = new AmoyFeels.GameClock("gameplay");
    var verbs2 = new VerbRegistry();
    TimeVerbs.Register(verbs2, new TimeControl
    {
        SetScale = v => clock.TimeScale = v,
        State = () => new TimeState { Scale = clock.TimeScale, Total = clock.Total, TotalUnscaled = clock.TotalUnscaled },
    });
    verbs2.Execute("timescale 2");
    clock.Tick(0.1f);
    Check(Math.Abs(clock.Delta - 0.2f) < 0.0001f,
        "time: timescale 2 doubles the real clock delta (0.1 -> 0.2)");
    verbs2.Execute("timescale 1");
    clock.Tick(0.1f);
    Check(Math.Abs(clock.Delta - 0.1f) < 0.0001f,
        "time: timescale 1 restores real time on the real clock");

    // Main-link dispose is last: the P1 sections above need a live listener.
    link.Dispose();
    Check(!File.Exists(discoveryPath), "discovery: file removed on Dispose");

    try { Directory.Delete(dir, recursive: true); } catch { }
    Console.WriteLine(failed == 0 ? "GameLinkSmoke OK" : $"GameLinkSmoke FAILED ({failed} checks)");
}
