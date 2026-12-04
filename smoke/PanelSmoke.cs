// PanelSmoke — headless verification of the AmoyFeels.Panel tool (engine/tools).
// (content bump: initial GameLink/Panel lane — busts the runfile stale-build cache)
//
// Boots the Panel as a real subprocess (--port/--token/--links-dir seams) and a
// real in-process LinkServer as its game, then checks the panel contract:
//   /api/health + /api/help   liveness and the self-documenting endpoint list.
//   /api/games                sees the live LinkServer's discovery file and drops
//                             a stale one (pid 999999 does not exist).
//   /api/stats proxy          round-trips to the game with the game link token.
//   SSE /api/stream/stats     ≥3 data events in the window (Bearer auth), and —
//                             per the EventSource contract amendment — ?ptoken=
//                             auth works while wrong/missing tokens are rejected.
//   /api/build/signing        booleans only, never values.
//   auth                      every /api/* without a token → 401.
//
// Run from the repo root:  dotnet run engine/smoke/PanelSmoke.cs

#:project ../src/AmoyFeels.GameLink/AmoyFeels.GameLink.csproj

using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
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

    const string panelToken = "panel-token-xyz";
    var linksDir = Path.Combine(Path.GetTempPath(), "panel-smoke-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(linksDir);

    // A free port for the panel.
    var probe = new TcpListener(System.Net.IPAddress.Loopback, 0);
    probe.Start();
    var panelPort = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
    probe.Stop();

    // The "game": a real LinkServer whose discovery file the panel must find.
    using var link = new LinkServer(
        new LinkOptions { Enabled = true, Name = "LiveGame", Version = "1.0.0", Directory = linksDir, Token = "game-tok" },
        () => new StatsSnapshot { Fps = 61.5, FrameMs = 16.2, GameName = "LiveGame", Frame = 7 });
    link.Start();

    // A stale discovery file: pid 999999 is not a live process.
    File.WriteAllText(Path.Combine(linksDir, "StaleGame-999999.json"),
        "{\"name\":\"StaleGame\",\"pid\":999999,\"port\":1,\"token\":\"x\",\"startedAt\":1,\"version\":\"0\"}");

    // Boot the panel tool as a subprocess (build happens inside `dotnet run`).
    var psi = new ProcessStartInfo("dotnet",
        $"run --project engine/tools/AmoyFeels.Panel -- --port {panelPort} --token {panelToken} --links-dir \"{linksDir}\"")
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    var panel = Process.Start(psi)!;

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    var baseUri = $"http://127.0.0.1:{panelPort}";

    string Get(string path, string? bearer, out int status)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, baseUri + path);
        if (bearer is not null)
            req.Headers.Add("Authorization", $"Bearer {bearer}");
        var resp = http.Send(req);
        status = (int)resp.StatusCode;
        return resp.Content.ReadAsStringAsync().Result;
    }

    // Wait for startup (the first run compiles the tool).
    var ready = false;
    var until = DateTime.UtcNow.AddSeconds(90);
    while (DateTime.UtcNow < until && !ready)
    {
        try
        {
            Get("/api/health", panelToken, out var s);
            ready = s == 200;
        }
        catch (Exception)
        {
            Thread.Sleep(250);
        }
        if (!ready)
            Thread.Sleep(250);
    }
    Check(ready, "boot: panel tool started and /api/health answers");
    if (!ready)
    {
        Console.WriteLine("panel stdout: " + panel.StandardOutput.ReadToEnd());
        Console.WriteLine("panel stderr: " + panel.StandardError.ReadToEnd());
        panel.Kill();
        Console.WriteLine("PanelSmoke FAILED (boot)");
        return;
    }

    try
    {
        // ---- 1: health + help --------------------------------------------
        var health = Get("/api/health", panelToken, out var st);
        using (var doc = JsonDocument.Parse(health))
        {
            Check(st == 200 && doc.RootElement.GetProperty("ok").GetBoolean(),
                "health: {\"ok\":true} with Bearer token");
        }

        var help = Get("/api/help", panelToken, out st);
        var listedStream = false;
        var listedConsole = false;
        using (var doc = JsonDocument.Parse(help))
        {
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var p = e.GetProperty("path").GetString()!;
                if (p.StartsWith("/api/stream/stats")) listedStream = true;
                if (p.StartsWith("/api/console")) listedConsole = true;
            }
            Check(st == 200 && doc.RootElement.GetArrayLength() >= 8,
                "help: lists all endpoints (self-documenting)");
        }
        Check(listedStream && listedConsole, "help: includes stream + console endpoints");

        // ---- 2: discovery (live kept, stale dropped) ----------------------
        var games = Get("/api/games", panelToken, out st);
        var hasLive = false;
        var hasStale = false;
        using (var doc = JsonDocument.Parse(games))
        {
            foreach (var g in doc.RootElement.EnumerateArray())
            {
                if (g.GetProperty("name").GetString() == "LiveGame") hasLive = true;
                if (g.GetProperty("name").GetString() == "StaleGame") hasStale = true;
            }
        }
        Check(st == 200 && hasLive && !hasStale,
            "games: live link listed, stale pid 999999 dropped");

        // ---- 3: stats proxy ----------------------------------------------
        var stats = Get($"/api/stats?port={link.Port}&token=game-tok", panelToken, out st);
        using (var doc = JsonDocument.Parse(stats))
        {
            Check(st == 200 && doc.RootElement.GetProperty("fps").GetDouble() == 61.5
                  && doc.RootElement.GetProperty("game").GetProperty("name").GetString() == "LiveGame",
                "proxy: /api/stats round-trips the game's stats");
        }

        // ---- 4: SSE streams (Bearer, ?ptoken= amendment, rejections) ------
        int CountSse(string url, string? bearer, string? ptoken, TimeSpan window)
        {
            try
            {
                var full = baseUri + url + (ptoken is null ? "" : $"&ptoken={ptoken}");
                using var req = new HttpRequestMessage(HttpMethod.Get, full);
                if (bearer is not null)
                    req.Headers.Add("Authorization", $"Bearer {bearer}");
                using var resp = http.Send(req, HttpCompletionOption.ResponseHeadersRead);
                if ((int)resp.StatusCode != 200)
                    return -1;
                var count = 0;
                using var cts = new CancellationTokenSource(window);
                using var reader = new StreamReader(resp.Content.ReadAsStream());
                while (!cts.IsCancellationRequested)
                {
                    var line = reader.ReadLine();
                    if (line is null)
                        break;
                    if (line.StartsWith("data: ", StringComparison.Ordinal))
                        count++;
                }
                return count;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        var sseUrl = $"/api/stream/stats?port={link.Port}&token=game-tok";
        var n1 = CountSse(sseUrl, panelToken, null, TimeSpan.FromSeconds(1.5));
        Check(n1 >= 3, $"stream: /api/stream/stats emits data events (Bearer) — got {n1} in 1.5s");
        var n2 = CountSse(sseUrl, null, panelToken, TimeSpan.FromSeconds(1.5));
        Check(n2 >= 3, $"stream: ?ptoken= auth works (EventSource amendment) — got {n2} in 1.5s");
        var n3 = CountSse(sseUrl, null, "wrong-token", TimeSpan.FromMilliseconds(500));
        Check(n3 == -1, "stream: wrong ?ptoken= rejected (401)");
        var n4 = CountSse(sseUrl, null, null, TimeSpan.FromMilliseconds(500));
        Check(n4 == -1, "stream: missing panel token rejected (401)");

        // ---- 5: signing status: booleans only -----------------------------
        var signing = Get("/api/build/signing", panelToken, out st);
        using (var doc = JsonDocument.Parse(signing))
        {
            var okBools = st == 200;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    okBools = false;
            }
            Check(okBools && doc.RootElement.EnumerateObject().Count() == 2,
                "signing: reports exactly two boolean flags (never values)");
        }

        // ---- 6: unauthenticated /api/* → 401 ------------------------------
        Get("/api/health", null, out st);
        Check(st == 401, "auth: unauthenticated /api/health rejected (401)");
        Get("/api/games", "wrong-token", out st);
        Check(st == 401, "auth: wrong Bearer token rejected (401)");
    }
    finally
    {
        try { panel.Kill(true); } catch { }
        try { Directory.Delete(linksDir, recursive: true); } catch { }
    }

    Console.WriteLine(failed == 0 ? "PanelSmoke OK" : $"PanelSmoke FAILED ({failed} checks)");
}
