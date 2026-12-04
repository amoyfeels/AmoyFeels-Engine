// GameLinkSmoke — headless verification of AmoyFeels.GameLink (no window, no GPU).
// (content bump: initial GameLink/Panel lane — busts the runfile stale-build cache)
// (content bump v2: WriteJson buffer-length fix — bust the cache again)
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
//
// Run from the repo root:  dotnet run engine/smoke/GameLinkSmoke.cs

#:project ../src/AmoyFeels.GameLink/AmoyFeels.GameLink.csproj

using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AmoyFeels.GameLink;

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
        () => stats, verbs);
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
    link.Dispose();
    Check(!File.Exists(discoveryPath), "discovery: file removed on Dispose");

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

    try { Directory.Delete(dir, recursive: true); } catch { }
    Console.WriteLine(failed == 0 ? "GameLinkSmoke OK" : $"GameLinkSmoke FAILED ({failed} checks)");
}
