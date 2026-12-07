// PanelApi — game discovery, proxying, SSE streams and build status for the
// AmoyFeels.Editor.Panel host (see Program.cs for the auth rules and the contract).

using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace AmoyFeels.Editor.Panel;

internal static class PanelApi
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static void Map(WebApplication app, Func<string> linksDir, Func<string> engineDir)
    {
        // ---- discovery: live game links (dead pids dropped) -----------------
        app.MapGet("/api/games", () =>
        {
            var games = new List<object>();
            var dir = linksDir();
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(file));
                        var r = doc.RootElement;
                        var pid = r.GetProperty("pid").GetInt32();
                        if (!PidAlive(pid))
                            continue; // stale discovery file (game died without cleanup)
                        games.Add(new
                        {
                            name = r.GetProperty("name").GetString(),
                            pid,
                            port = r.GetProperty("port").GetInt32(),
                            token = r.GetProperty("token").GetString(),
                            startedAt = r.GetProperty("startedAt").GetInt64(),
                        });
                    }
                    catch (Exception)
                    {
                        // unreadable/partial file: treat as stale, skip
                    }
                }
            }
            return Results.Json(games);
        });

        // ---- proxies -------------------------------------------------------
        // Explicit Func<HttpContext, Task<IResult>> so these bind to the route-handler
        // overload (MapGet(string, Delegate)) and the IResult is actually EXECUTED —
        // the plain lambda binds to RequestDelegate and would discard it (ASP0016).
        app.MapGet("/api/stats", (Func<HttpContext, Task<IResult>>)(ctx =>
            Proxy(ctx, HttpMethod.Get, "/stats")));
        app.MapGet("/api/commands", (Func<HttpContext, Task<IResult>>)(ctx =>
            Proxy(ctx, HttpMethod.Get, "/commands")));
        // Read-only framebuffer capture (P4a). The game returns PNG bytes; the
        // panel never asks the game to mutate anything.
        app.MapGet("/api/frame", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var (ok, port, token, _) = GameLink(ctx);
            if (!ok)
                return Results.Json(new { ok = false, error = "port and token required" }, statusCode: 400);

            var (status, bytes, contentType) = await FetchGameBytes(port, token, "/frame");
            if (status == 200 && bytes is { Length: > 0 })
                return Results.Bytes(bytes, contentType ?? "image/png");

            var code = status is 0 or 200 ? 502 : status;
            var error = status switch
            {
                0 => "game unreachable",
                401 => "game rejected the link token",
                501 => "frame capture not enabled by this game",
                503 => "frame unavailable",
                _ => $"game frame request failed ({status})",
            };
            return Results.Json(new { ok = false, error }, statusCode: code);
        }));
        // World introspection (Hierarchy/Inspector panes) — forwards ?since= to the game.
        app.MapGet("/api/world", (Func<HttpContext, Task<IResult>>)(ctx =>
        {
            var sinceRaw = ctx.Request.Query["since"].ToString();
            var path = long.TryParse(sinceRaw, out var s) ? $"/world?since={s}" : "/world";
            return Proxy(ctx, HttpMethod.Get, path);
        }));
        app.MapPost("/api/console", (Func<HttpContext, Task<IResult>>)(ctx =>
            Proxy(ctx, HttpMethod.Post, "/console")));
        // Inspector write-back (P2) — body {"entity","type","field","value"},
        // applied on the game's main thread via its marshal pump.
        app.MapPost("/api/world/field", (Func<HttpContext, Task<IResult>>)(ctx =>
            Proxy(ctx, HttpMethod.Post, "/world/field")));

        // ---- SSE streams (Bearer OR ?ptoken= — see the auth filter) --------
        app.MapGet("/api/stream/stats", async (HttpContext ctx) =>
        {
            var (ok, gamePort, gameToken, _) = GameLink(ctx);
            if (!ok)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "port and token required" });
                return;
            }
            StartSse(ctx);
            using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            try
            {
                while (await tick.WaitForNextTickAsync(ctx.RequestAborted))
                {
                    var body = await FetchGame(gamePort, gameToken, HttpMethod.Get, "/stats", null);
                    if (body is null)
                        continue;
                    await WriteSse(ctx, body);
                }
            }
            catch (OperationCanceledException) { /* client went away */ }
        });

        app.MapGet("/api/stream/logs", async (HttpContext ctx) =>
        {
            var (ok, gamePort, gameToken, since) = GameLink(ctx);
            if (!ok)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "port and token required" });
                return;
            }
            StartSse(ctx);
            var cursor = since ?? 0;
            using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            try
            {
                while (await tick.WaitForNextTickAsync(ctx.RequestAborted))
                {
                    var body = await FetchGame(gamePort, gameToken, HttpMethod.Get, $"/logs?since={cursor}", null);
                    if (body is null)
                        continue;
                    // advance the cursor past whatever we saw, then forward
                    try
                    {
                        using var doc = JsonDocument.Parse(body);
                        foreach (var e in doc.RootElement.GetProperty("entries").EnumerateArray())
                        {
                            var seq = e.GetProperty("seq").GetInt64();
                            if (seq > cursor)
                                cursor = seq;
                        }
                    }
                    catch (JsonException) { }
                    await WriteSse(ctx, body);
                }
            }
            catch (OperationCanceledException) { }
        });

        // ---- build status: artifact listings (names/sizes), honest empties --
        app.MapGet("/api/build/status", () =>
        {
            var pub = List(Path.Combine(engineDir(), "_publish"));
            var ins = List(Path.Combine(engineDir(), "_installer"));
            if (pub.Count == 0 && ins.Count == 0)
                return Results.Json(new { note = "no artifacts yet" });
            return Results.Json(new { publish = pub, installer = ins });

            static List<object> List(string dir)
            {
                var items = new List<object>();
                if (Directory.Exists(dir))
                {
                    foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        var fi = new FileInfo(f);
                        items.Add(new { name = Path.GetRelativePath(dir, f), size = fi.Length });
                    }
                }
                return items;
            }
        });
    }

    // ------------------------------------------------------------------ helpers

    private static bool PidAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false; // no such process
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>(ok, gamePort, gameToken, since) — game-side query params.</summary>
    private static (bool, int, string, long?) GameLink(HttpContext ctx)
    {
        var portRaw = ctx.Request.Query["port"].ToString();
        var token = ctx.Request.Query["token"].ToString();
        long? since = null;
        var sinceRaw = ctx.Request.Query["since"].ToString();
        if (long.TryParse(sinceRaw, out var s))
            since = s;
        if (!int.TryParse(portRaw, out var port) || port is < 1 or > 65535 || token.Length == 0)
            return (false, 0, string.Empty, since);
        return (true, port, token, since);
    }

    private static async Task<IResult> Proxy(HttpContext ctx, HttpMethod method, string gamePath)
    {
        var (ok, port, token, _) = GameLink(ctx);
        if (!ok)
            return Results.Json(new { ok = false, error = "port and token required" }, statusCode: 400);

        string? body = null;
        if (method == HttpMethod.Post)
        {
            using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
            body = await reader.ReadToEndAsync(ctx.RequestAborted);
        }
        var (status, response) = await FetchGameRaw(port, token, method, gamePath, body);
        return Results.Text(response ?? "{\"ok\":false,\"error\":\"game unreachable\"}",
            "application/json; charset=utf-8", statusCode: status == 0 ? 502 : status);
    }

    private static async Task<string?> FetchGame(int port, string token, HttpMethod method, string path, string? body)
    {
        var (status, response) = await FetchGameRaw(port, token, method, path, body);
        return status == 200 ? response : null;
    }

    private static async Task<(int Status, byte[]? Bytes, string? ContentType)> FetchGameBytes(
        int port, string token, string path)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}{path}");
            req.Headers.Add("X-GameLink-Token", token);
            using var resp = await Http.SendAsync(req);
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            return ((int)resp.StatusCode, bytes, resp.Content.Headers.ContentType?.MediaType);
        }
        catch (Exception)
        {
            return (0, null, null);
        }
    }

    private static async Task<(int, string?)> FetchGameRaw(int port, string token, HttpMethod method, string path, string? body)
    {
        try
        {
            using var req = new HttpRequestMessage(method, $"http://127.0.0.1:{port}{path}");
            req.Headers.Add("X-GameLink-Token", token);
            if (body is not null)
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await Http.SendAsync(req);
            return ((int)resp.StatusCode, await resp.Content.ReadAsStringAsync());
        }
        catch (Exception)
        {
            return (0, null);
        }
    }

    private static void StartSse(HttpContext ctx)
    {
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers.Connection = "keep-alive";
    }

    private static async Task WriteSse(HttpContext ctx, string json)
    {
        await ctx.Response.WriteAsync($"data: {json}\n\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }
}
