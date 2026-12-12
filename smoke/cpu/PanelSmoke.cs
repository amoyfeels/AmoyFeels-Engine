// PanelSmoke — headless verification of the AmoyFeels.Editor.Panel tool (tools).
// (content bump v4: world/field write-back proxy — busts the runfile stale-build cache)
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
//   /api/projects              project registry: add a fixture folder (scan rule),
//                              list, switch active, persistence re-read from disk,
//                              invalid folder → 400 "not an AmoyFeels project".
//   /api/world proxy           shape passthrough from a stub game, ?since= forwarding,
//                              game-side 401 passthrough, and the fetch/SSE auth
//                              asymmetry (?ptoken= is SSE-only, never on fetches).
//
// Run from the repo root:  dotnet run smoke/cpu/PanelSmoke.cs

#:project ../../src/AmoyFeels.GameLink/AmoyFeels.GameLink.csproj

using System.Diagnostics;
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
        () => new StatsSnapshot { Fps = 61.5, FrameMs = 16.2, GameName = "LiveGame", Frame = 7 },
        framePoll: () => new byte[] { 1, 2, 3, 4 });
    link.Start();

    // A stale discovery file: pid 999999 is not a live process.
    File.WriteAllText(Path.Combine(linksDir, "StaleGame-999999.json"),
        "{\"name\":\"StaleGame\",\"pid\":999999,\"port\":1,\"token\":\"x\",\"startedAt\":1,\"version\":\"0\"}");

    // Boot the panel tool as a subprocess (build happens inside `dotnet run`).
    var psi = new ProcessStartInfo("dotnet",
        $"run --project tools/AmoyFeels.Editor.Panel -- --port {panelPort} --token {panelToken} --links-dir \"{linksDir}\" --config \"{Path.Combine(linksDir, "panel.json")}\"")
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

    byte[] GetBytes(string path, string? bearer, out int status, out string? contentType)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, baseUri + path);
        if (bearer is not null)
            req.Headers.Add("Authorization", $"Bearer {bearer}");
        var resp = http.Send(req);
        status = (int)resp.StatusCode;
        contentType = resp.Content.Headers.ContentType?.MediaType;
        return resp.Content.ReadAsByteArrayAsync().Result;
    }

    string Post(string path, string bearer, string json, out int status)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, baseUri + path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (bearer is not null)
            req.Headers.Add("Authorization", $"Bearer {bearer}");
        var resp = http.Send(req);
        status = (int)resp.StatusCode;
        return resp.Content.ReadAsStringAsync().Result;
    }

    // Hand-built JSON: reflection-based JsonSerializer is disabled in runfiles.
    static string PathJson(string p) =>
        "{\"path\":\"" + p.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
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
        var listedFrame = false;
        using (var doc = JsonDocument.Parse(help))
        {
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var p = e.GetProperty("path").GetString()!;
                if (p.StartsWith("/api/stream/stats")) listedStream = true;
                if (p.StartsWith("/api/console")) listedConsole = true;
                if (p.StartsWith("/api/frame")) listedFrame = true;
            }
            Check(st == 200 && doc.RootElement.GetArrayLength() >= 8,
                "help: lists all endpoints (self-documenting)");
        }
        Check(listedStream && listedConsole && listedFrame, "help: includes stream + console + frame endpoints");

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

        // ---- 3b: read-only frame proxy (P4a) ------------------------------
        var frameBytes = GetBytes($"/api/frame?port={link.Port}&token=game-tok", panelToken, out st, out var frameType);
        Check(st == 200 && frameType == "image/png" && frameBytes.SequenceEqual(new byte[] { 1, 2, 3, 4 }),
            "frame: /api/frame returns the game's PNG bytes with image/png");
        GetBytes($"/api/frame?port={link.Port}&token=game-tok", null, out st, out _);
        Check(st == 401, "frame: /api/frame requires Bearer auth");
        GetBytes($"/api/frame?port={link.Port}&token=WRONG", panelToken, out st, out _);
        Check(st == 401, "frame: game-side token rejection passes through");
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

        // ---- 7: projects registry (add / list / active / persistence / 400) --
        var fixtureRoot = Path.Combine(Path.GetTempPath(), "panel-proj-" + Guid.NewGuid().ToString("N"));
        var projDir = Path.Combine(fixtureRoot, "MyGame");
        Directory.CreateDirectory(projDir);
        File.WriteAllText(Path.Combine(projDir, "MyGame.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>" +
            "<PackageReference Include=\"AmoyFeels.Core\" Version=\"1.2.0\" />" +
            "</ItemGroup></Project>");
        var projPath = Path.GetFullPath(projDir);
        var assetsDir = Path.Combine(projDir, "assets");
        Directory.CreateDirectory(assetsDir);
        Directory.CreateDirectory(Path.Combine(assetsDir, "maps"));
        File.WriteAllText(Path.Combine(assetsDir, "hero.png"), "fake-png");
        File.WriteAllText(Path.Combine(assetsDir, "theme.wav"), "fake-wav");
        File.WriteAllText(Path.Combine(assetsDir, "level.csv"), "1,2,3\n4,5,6\n");
        File.WriteAllText(Path.Combine(assetsDir, "maps", "world.tmx"),
            "<map width=\"4\" height=\"3\" tilewidth=\"16\" tileheight=\"16\">" +
            "<layer name=\"ground\"><data encoding=\"csv\">1,2,3,4\n5,6,7,8\n9,10,11,12</data></layer></map>");
        using (var fs = File.Create(Path.Combine(assetsDir, "maps", "world.atil")))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write(0x4C49_5441u);
            bw.Write((byte)1);
            bw.Write(2);
            bw.Write(2);
            bw.Write(16);
            bw.Write(1);
            var layerName = Encoding.UTF8.GetBytes("ground");
            bw.Write(layerName.Length);
            bw.Write(layerName);
            foreach (var tile in new[] { 0, 1, 2, 3 })
                bw.Write(tile);
        }
        File.WriteAllText(Path.Combine(assetsDir, "maps", "world.tmj"),
            "{\"width\":2,\"height\":2,\"tilewidth\":16,\"tileheight\":16," +
            "\"layers\":[{\"name\":\"ground\",\"data\":[1,2,3,4]}]}");

        var addResp = Post("/api/projects", panelToken, PathJson(projPath), out st);
        var addOk = false;
        string? ver = null;
        using (var doc = JsonDocument.Parse(addResp))
        {
            var r = doc.RootElement;
            addOk = st == 200 && r.GetProperty("ok").GetBoolean();
            if (r.TryGetProperty("project", out var pr))
                ver = pr.GetProperty("engineVersion").GetString();
        }
        Check(addOk && ver == "1.2.0",
            "projects: add registers the folder (engineVersion read from PackageReference)");

        var inList = false;
        var listResp = Get("/api/projects", panelToken, out st);
        using (var doc = JsonDocument.Parse(listResp))
            foreach (var p in doc.RootElement.GetProperty("projects").EnumerateArray())
                if (p.GetProperty("path").GetString() == projPath)
                    inList = true;
        Check(st == 200 && inList, "projects: list contains the added project");

        Post("/api/projects/active", panelToken, PathJson(projPath), out st);
        var activeOk = st == 200;
        listResp = Get("/api/projects", panelToken, out st);
        using (var doc = JsonDocument.Parse(listResp))
            activeOk = activeOk && doc.RootElement.GetProperty("active").GetString() == projPath;
        Check(activeOk, "projects: switch active project (contract: persisted pointer)");

        // Persistence reload: re-read the config file fresh from disk.
        var cfgPath = Path.Combine(linksDir, "panel.json");
        var cfgOk = File.Exists(cfgPath);
        if (cfgOk)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(cfgPath));
            cfgOk = doc.RootElement.GetProperty("active").GetString() == projPath &&
                    doc.RootElement.GetProperty("roots").EnumerateArray()
                        .Any(x => x.GetString() == projPath);
        }
        Check(cfgOk, "projects: persistence — panel.json re-read from disk holds root + active");

        // ---- 7b: project assets (tree, file bytes, tilemap summaries, traversal) ----
        var assetsJson = Get("/api/assets/list?path=assets", panelToken, out st);
        var hasHero = false;
        var hasMaps = false;
        using (var doc = JsonDocument.Parse(assetsJson))
        {
            foreach (var entry in doc.RootElement.GetProperty("entries").EnumerateArray())
            {
                var name = entry.GetProperty("name").GetString();
                if (name == "hero.png") hasHero = true;
                if (name == "maps" && entry.GetProperty("isDir").GetBoolean()) hasMaps = true;
            }
        }
        Check(st == 200 && hasHero && hasMaps, "assets: lazy tree lists files and folders");

        var csv = Get("/api/assets/file?path=assets/level.csv", panelToken, out st);
        Check(st == 200 && csv == "1,2,3\n4,5,6\n", "assets: file endpoint returns project bytes");

        var csvMap = Get("/api/assets/tilemap?path=assets/level.csv", panelToken, out st);
        using (var doc = JsonDocument.Parse(csvMap))
        {
            var r = doc.RootElement;
            Check(st == 200 && r.GetProperty("format").GetString() == "Tiled CSV"
                  && r.GetProperty("width").GetInt32() == 3
                  && r.GetProperty("height").GetInt32() == 2
                  && r.GetProperty("sample")[1][2].GetInt32() == 5,
                "assets: CSV tilemap summary + sample");
        }

        var tmxMap = Get("/api/assets/tilemap?path=assets/maps/world.tmx", panelToken, out st);
        using (var doc = JsonDocument.Parse(tmxMap))
        {
            var r = doc.RootElement;
            Check(st == 200 && r.GetProperty("format").GetString() == "Tiled TMX"
                  && r.GetProperty("width").GetInt32() == 4
                  && r.GetProperty("height").GetInt32() == 3
                  && r.GetProperty("layers")[0].GetString() == "ground",
                "assets: TMX tilemap summary");
        }
        var atilMap = Get("/api/assets/tilemap?path=assets/maps/world.atil", panelToken, out st);
        using (var doc = JsonDocument.Parse(atilMap))
        {
            var r = doc.RootElement;
            Check(st == 200 && r.GetProperty("format").GetString() == "ATIL"
                  && r.GetProperty("width").GetInt32() == 2
                  && r.GetProperty("height").GetInt32() == 2
                  && r.GetProperty("sample")[1][1].GetInt32() == 3,
                "assets: ATIL tilemap summary + sample");
        }

        var tmjMap = Get("/api/assets/tilemap?path=assets/maps/world.tmj", panelToken, out st);
        using (var doc = JsonDocument.Parse(tmjMap))
        {
            var r = doc.RootElement;
            Check(st == 200 && r.GetProperty("format").GetString() == "Tiled JSON"
                  && r.GetProperty("layers")[0].GetString() == "ground"
                  && r.GetProperty("sample")[0][1].GetInt32() == 1,
                "assets: Tiled JSON tilemap summary + sample");
        }

        Get("/api/assets/list?path=" + Uri.EscapeDataString("../"), panelToken, out st);
        Check(st == 400, "assets: parent traversal rejected");
        Get("/api/assets/list?path=" + Uri.EscapeDataString("/etc"), panelToken, out st);
        Check(st == 400, "assets: absolute path rejected");
        Get("/api/assets/file?path=" + Uri.EscapeDataString("../MyGame.csproj"), panelToken, out st);
        Check(st == 400, "assets: file traversal rejected");

        using (var fileReq = new HttpRequestMessage(HttpMethod.Get,
                   baseUri + "/api/assets/file?path=assets/hero.png"))
        {
            fileReq.Headers.Add("Authorization", $"Bearer {panelToken}");
            using var fileResp = http.Send(fileReq);
            Check((int)fileResp.StatusCode == 200
                  && fileResp.Content.Headers.ContentType?.MediaType == "image/png",
                "assets: file endpoint serves image content type");
        }

        var badResp = Post("/api/projects", panelToken,
            PathJson(Path.Combine(fixtureRoot, "no-such")), out st);
        Check(st == 400 && badResp.Contains("no such folder"),
            "projects: missing folder rejected 400 (contract error message)");
        try { Directory.Delete(fixtureRoot, recursive: true); } catch { }

        // ---- 8: world proxy (stub game — shape passthrough, since, auth) ----
        // A canned /world responder: keeps this smoke independent of the game side.
        var stubProbe = new TcpListener(System.Net.IPAddress.Loopback, 0);
        stubProbe.Start();
        var stubPort = ((System.Net.IPEndPoint)stubProbe.LocalEndpoint).Port;
        stubProbe.Stop();
        var stub = new System.Net.HttpListener();
        stub.Prefixes.Add($"http://127.0.0.1:{stubPort}/");
        stub.Start();
        var stubTask = Task.Run(() =>
        {
            try
            {
                while (stub.IsListening)
                {
                    var rctx = stub.GetContext();
                    var tokenOk = rctx.Request.Headers["X-GameLink-Token"] == "game-tok";
                    var sinceQ = rctx.Request.QueryString["since"];
                    var isField = rctx.Request.HttpMethod == "POST"
                        && rctx.Request.Url!.AbsolutePath.EndsWith("/world/field");
                    var fieldBody = string.Empty;
                    if (isField)
                    {
                        using var br = new StreamReader(rctx.Request.InputStream);
                        fieldBody = br.ReadToEnd();
                    }
                    // Hand-built JSON: JsonSerializer is disabled in runfiles.
                    var payload = !tokenOk
                        ? "{\"ok\":false,\"error\":\"unauthorized\"}"
                        : isField
                            ? (!fieldBody.Contains("\"entity\"")
                                ? "{\"ok\":false,\"error\":\"body must be {entity,type,field,value}\"}"
                                : fieldBody.Contains("\"deny\"")
                                    ? "{\"ok\":false,\"error\":\"field is not writable\"}"
                                    : "{\"ok\":true,\"output\":\"Transform.rotation = 45\"}")
                            : sinceQ == "7"
                                ? "{\"seq\":4,\"entities\":[{\"id\":1,\"name\":\"StubSince\",\"parent\":0,\"components\":[]}]}"
                                : "{\"seq\":3,\"entities\":[{\"id\":1,\"name\":\"Stub\",\"parent\":0,\"components\":[]},{\"id\":2,\"name\":\"Child\",\"parent\":1,\"components\":[]}]}";
                    var buf = Encoding.UTF8.GetBytes(payload);
                    rctx.Response.StatusCode = tokenOk
                        ? (isField && !fieldBody.Contains("\"entity\"") ? 400 : 200)
                        : 401;
                    rctx.Response.OutputStream.Write(buf, 0, buf.Length);
                    rctx.Response.Close();
                }
            }
            catch (Exception) { /* listener stopped */ }
        });

        var worldResp = Get($"/api/world?port={stubPort}&token=game-tok", panelToken, out st);
        var worldOk = false;
        var parentOk = false;
        using (var doc = JsonDocument.Parse(worldResp))
        {
            var ents = doc.RootElement.GetProperty("entities");
            worldOk = st == 200 && ents[0].GetProperty("name").GetString() == "Stub";
            parentOk = ents[1].GetProperty("parent").GetInt32() == 1;
        }
        Check(worldOk && parentOk, "world: /api/world passes the game's shape through unchanged");

        var sinceResp = Get($"/api/world?port={stubPort}&token=game-tok&since=7", panelToken, out st);
        using (var doc = JsonDocument.Parse(sinceResp))
        {
            Check(st == 200 && doc.RootElement.GetProperty("entities")[0].GetProperty("name").GetString() == "StubSince",
                "world: ?since= is forwarded to the game");
        }

        Get($"/api/world?port={stubPort}&token=game-tok", null, out st);
        Check(st == 401, "world: fetch endpoint rejects missing Bearer (401)");
        Get($"/api/world?port={stubPort}&token=game-tok&ptoken={panelToken}", null, out st);
        Check(st == 401, "world: ?ptoken= NOT accepted on fetch endpoints (SSE-only asymmetry)");
        var wrongGame = Get($"/api/world?port={stubPort}&token=WRONG", panelToken, out st);
        Check(st == 401 && wrongGame.Contains("unauthorized"), "world: game-side 401 passes through with status");

        // ---- 9: world/field write-back proxy (P2 inspector edits) -------------
        var okField = Post($"/api/world/field?port={stubPort}&token=game-tok", panelToken,
            "{\"entity\":1,\"type\":\"Transform\",\"field\":\"rotation\",\"value\":\"45\"}", out st);
        Check(st == 200 && okField.Contains("\"ok\":true") && okField.Contains("rotation"),
            "field: /api/world/field ok passthrough ({ok,output} shape)");

        var denyField = Post($"/api/world/field?port={stubPort}&token=game-tok", panelToken,
            "{\"entity\":1,\"type\":\"PhysicsBody\",\"field\":\"velocity\",\"value\":\"deny\"}", out st);
        Check(st == 200 && denyField.Contains("\"ok\":false") && denyField.Contains("not writable"),
            "field: game-side rejection passes through ({ok:false,error} shape)");

        var badField = Post($"/api/world/field?port={stubPort}&token=game-tok", panelToken,
            "{\"value\":\"45\"}", out st);
        Check(st == 400 && badField.Contains("\"ok\":false"),
            "field: malformed body rejected 400 (contract shape)");

        Post($"/api/world/field?port={stubPort}&token=game-tok", string.Empty,
            "{\"entity\":1,\"type\":\"Transform\",\"field\":\"rotation\",\"value\":\"45\"}", out st);
        Check(st == 401, "field: missing Bearer rejected (401)");

        Post($"/api/world/field?port={stubPort}&token=game-tok&ptoken={panelToken}", string.Empty,
            "{\"entity\":1,\"type\":\"Transform\",\"field\":\"rotation\",\"value\":\"45\"}", out st);
        Check(st == 401, "field: ?ptoken= NOT accepted on fetch endpoints (SSE-only asymmetry)");
        // ---- /api/fs/list (browse mode) ----
        var fsDir = Path.Combine(Path.GetTempPath(), "amoyfs-" + Guid.NewGuid().ToString("N"));
        var fsProj = Path.Combine(fsDir, "Game");
        Directory.CreateDirectory(fsProj);
        Directory.CreateDirectory(Path.Combine(fsDir, "other"));
        File.WriteAllText(Path.Combine(fsProj, "Game.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"AmoyFeels.Core\" Version=\"1.2.0\" /></ItemGroup></Project>");
        var fsJson = Get("/api/fs/list?path=" + Uri.EscapeDataString(fsDir), panelToken, out st);
        Check(st == 200 && fsJson.Contains("\"isProject\":true") && fsJson.Contains("\"other\""),
            "fs/list: lists dirs + AmoyFeels-project detection");
        Get("/api/fs/list?path=", null, out st);
        Check(st == 401, "fs/list: requires Bearer");
        Get("/api/fs/list?path=" + Uri.EscapeDataString(Path.Combine(fsDir, "missing")), panelToken, out st);
        Check(st == 404, "fs/list: missing folder -> 404");
        var otherDir = Path.Combine(fsDir, "other");
        Post("/api/projects", panelToken, PathJson(otherDir), out st);
        Check(st == 400, "projects: non-project folder rejected without force");
        Post("/api/projects", panelToken, "{\"path\":\"" + otherDir.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",\"force\":true}", out st);
        Check(st == 200, "projects: force adds a plain folder root (prompted UX)");
        var help2 = Get("/api/help", panelToken, out st);
        Check(st == 200 && help2.Contains("native-browse"),
            "help: documents the native-browse endpoint");
        try { Directory.Delete(fsDir, true); } catch { }
        try { stub.Stop(); stubTask.Wait(1000); } catch { }
    }
    finally
    {
        try { panel.Kill(true); } catch { }
        try { Directory.Delete(linksDir, recursive: true); } catch { }
    }

    Console.WriteLine(failed == 0 ? "PanelSmoke OK" : $"PanelSmoke FAILED ({failed} checks)");
}
