// AmoyFeels.Editor.Panel — the local control-plane host for the Svelte panel + agent API.
//
//   Game (dev build) ⇄ GameLink (localhost) ⇄ THIS TOOL (REST/SSE) ⇄ Browser / agents
//
// Usage:  AmoyFeels.Editor.Panel [--port 5177] [--token <panel-token>]
//                         [--links-dir <dir>] [--engine-dir engine]
//                         [--config <panel.json path>]
//
// Auth (localhost only, token printed at startup):
//   - Every /api/* endpoint requires  Authorization: Bearer <panel-token>.
//   - SSE endpoints (/api/stream/*) ALSO accept  ?ptoken=<panel-token>  because
//     browser EventSource cannot send Authorization headers (contract amendment
//     from the UI lane). Fetch endpoints stay Bearer-only.
//   - ?token= on proxy/stream endpoints is the GAME link token (per-game), not
//     the panel token — kept distinct on purpose.
//
// Static UI bundle resolution (first hit wins):
//   1. <exe dir>/wwwroot        (SDK install layout)
//   2. ./wwwroot                (repo-root convenience)
//   3. ./panel-ui/dist   (dev fallback while the Svelte app is being built)
//   With no bundle present a placeholder page explains what to build.

using System.Net;
using System.Text.Json;
using AmoyFeels.Editor.Panel;
using Microsoft.Extensions.FileProviders;

using AmoyFeels;

namespace AmoyFeels.Editor.Panel;

/// <summary>The editor control-plane host entry (top-level statements wrapped into a
/// namespaced Main so the surface-namespace law holds with no exemptions).</summary>
internal static class Program
{
    private static void Main(string[] args)
    {
        var port = 5177;
        string? token = null;
        string? linksDir = null;
        var engineDir = ".";
        string? configPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], out var p):
                    port = p;
                    i++;
                    break;
                case "--token" when i + 1 < args.Length:
                    token = args[i + 1];
                    i++;
                    break;
                case "--links-dir" when i + 1 < args.Length:
                    linksDir = args[i + 1];
                    i++;
                    break;
                case "--engine-dir" when i + 1 < args.Length:
                    engineDir = args[i + 1];
                    i++;
                    break;
                case "--config" when i + 1 < args.Length:
                    configPath = args[i + 1];
                    i++;
                    break;
            }
        }

        token ??= Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        linksDir ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".amoyfeels", "gamelinks");
        configPath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".amoyfeels", "panel.json");

        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders(); // quiet tool: our own stdout lines are the interface
        var app = builder.Build();
        var loop = IPAddress.Loopback.ToString();
        app.Urls.Add($"http://{loop}:{port}");

        // ---- auth filter ------------------------------------------------------------
        // Streams: Bearer OR ?ptoken= (EventSource limitation). Everything else /api/*:
        // Bearer only. Non-/api paths are the static UI (no token needed — localhost).
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                var bearer = ctx.Request.Headers.Authorization.ToString();
                var ok = bearer == $"Bearer {token}";
                if (!ok && ctx.Request.Path.StartsWithSegments("/api/stream"))
                {
                    var qp = ctx.Request.Query["ptoken"].ToString();
                    ok = qp.Length > 0 && qp == token;
                }
                if (!ok)
                {
                    ctx.Response.StatusCode = 401;
                    await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "unauthorized" });
                    return;
                }
            }
            await next();
        });

        // ---- core endpoints ---------------------------------------------------------
        app.MapGet("/api/health", () => Results.Json(new { ok = true, version = PanelInfo.Version }));

        app.MapGet("/api/help", () => Results.Json(PanelInfo.Endpoints));

        app.MapGet("/api/build/signing", () => Results.Json(new
        {
            appleEnv = Has("APPLE_ID") && Has("APPLE_TEAM_ID"),
            signingId = Has("APPLE_SIGNING_IDENTITY"),
        }));

        static bool Has(string name) =>
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name));

        // ---- game discovery / proxy / SSE / build status ----------------------------
        PanelApi.Map(app, () => linksDir!, () => engineDir);

        // ---- project registry (scan / add / switch, persisted) ----------------------
        var projects = new ProjectsStore(configPath!);
        ProjectsApi.Map(app, projects);

        // ---- project assets (tree, file previews, tilemap summaries) ------------
        AssetsApi.Map(app, projects);

        // ---- Hub actions (SDK status, create/play/stop/open/upgrade/ship) -------
        var hubProcs = new HubProcessManager();
        HubApi.Map(app, projects, hubProcs);
        app.Lifetime.ApplicationStopping.Register(() => hubProcs.StopAll());

        // ---- static UI bundle -------------------------------------------------------
        var uiDir = PanelInfo.ResolveUiDirectory();
        if (uiDir is not null)
        {
            app.UseDefaultFiles(new DefaultFilesOptions
            {
                FileProvider = new PhysicalFileProvider(uiDir),
            });
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(uiDir),
            });
        }
        else
        {
            // No bundle yet (fresh checkout / pre-build): explain instead of 404.
            app.MapFallback(async ctx =>
            {
                ctx.Response.ContentType = "text/html; charset=utf-8";
                await ctx.Response.WriteAsync(PanelInfo.PlaceholderHtml);
            });
        }

        Console.WriteLine($"AmoyFeels Panel listening on http://{loop}:{port}");
        Console.WriteLine($"  token:       {token}");
        Console.WriteLine($"  game links:  {linksDir}");
        Console.WriteLine($"  ui bundle:   {uiDir ?? "(not built — placeholder served)"}");
        Console.WriteLine($"  help:        curl -H \"Authorization: Bearer {token}\" http://{loop}:{port}/api/help");

        app.Run();

    }
}
internal static class PanelInfo
{
    public const string Version = "0.1.0";

    /// <summary>Self-documenting endpoint list — the agent API's own README.</summary>
    public static readonly object[] Endpoints =
    {
        new { method = "GET", path = "/api/health", auth = "bearer", note = "panel liveness + version" },
        new { method = "GET", path = "/api/help", auth = "bearer", note = "this list" },
        new { method = "GET", path = "/api/games", auth = "bearer", note = "live game links (dead pids dropped)" },
        new { method = "GET", path = "/api/stats?port=&token=", auth = "bearer", note = "proxy game /stats (token = game link token)" },
        new { method = "GET", path = "/api/commands?port=&token=", auth = "bearer", note = "proxy game /commands" },
        new { method = "GET", path = "/api/frame?port=&token=", auth = "bearer", note = "read-only game framebuffer as image/png" },
        new { method = "GET", path = "/api/world?port=&token=&since=", auth = "bearer", note = "proxy game /world — entity tree + inspectable components (Hierarchy/Inspector)" },
        new { method = "POST", path = "/api/console?port=&token=", auth = "bearer", note = "body {\"cmd\":\"music calm\"} → game /console" },
        new { method = "POST", path = "/api/world/field?port=&token=", auth = "bearer", note = "body {\"entity\":1,\"type\":\"Transform\",\"field\":\"rotation\",\"value\":\"45\"} → game /world/field (inspector write-back)" },
        new { method = "GET", path = "/api/stream/stats?port=&token=", auth = "bearer|?ptoken=", note = "SSE: stats json every 250ms" },
        new { method = "GET", path = "/api/stream/logs?port=&token=&since=", auth = "bearer|?ptoken=", note = "SSE: new log entries" },
        new { method = "GET", path = "/api/build/signing", auth = "bearer", note = "env PRESENCE only (booleans, never values)" },
        new { method = "GET", path = "/api/build/status", auth = "bearer", note = "_publish + _installer listings" },
        new { method = "GET", path = "/api/projects", auth = "bearer", note = "known projects (scanned from roots) + active" },
        new { method = "GET", path = "/api/fs/list?path=", auth = "bearer", note = "folder listing for the browse dialog (dirs + AmoyFeels-project detection)" },
        new { method = "POST", path = "/api/fs/native-browse", auth = "bearer", note = "open the OS-native folder dialog; returns {path} or {cancelled:true}" },
        new { method = "POST", path = "/api/projects", auth = "bearer", note = "body {\"path\":\"/abs/folder\"} — add a project folder (it becomes a root)" },
        new { method = "POST", path = "/api/projects/active", auth = "bearer", note = "body {\"path\":\"...\"} — switch the active project (persisted)" },
        new { method = "GET", path = "/api/assets/list?path=", auth = "bearer", note = "active project file tree (lazy directory listing)" },
        new { method = "GET", path = "/api/assets/file?path=", auth = "bearer", note = "raw project file bytes for image/audio/text previews" },
        new { method = "GET", path = "/api/assets/tilemap?path=", auth = "bearer", note = "ATIL/CSV/TMX/Tiled JSON tilemap summary + sample" },
        new { method = "GET", path = "/api/sdk/status", auth = "bearer", note = "live SDK versions, NuGet feed, Vulkan, and AOT toolchain status" },
        new { method = "POST", path = "/api/projects/create", auth = "bearer", note = "scaffold and register a new standalone AmoyFeels project" },
        new { method = "POST", path = "/api/projects/remove", auth = "bearer", note = "remove a project folder from the Hub list" },
        new { method = "GET", path = "/api/projects/running", auth = "bearer", note = "Hub-launched game processes and rolling logs" },
        new { method = "POST", path = "/api/projects/play", auth = "bearer", note = "launch dotnet run for a project" },
        new { method = "POST", path = "/api/projects/stop", auth = "bearer", note = "stop a Hub-launched project process" },
        new { method = "POST", path = "/api/projects/open", auth = "bearer", note = "open a project in folder | vscode | rider" },
        new { method = "POST", path = "/api/projects/upgrade-sdk", auth = "bearer", note = "update pinned AmoyFeels SDK version in .csproj" },
        new { method = "POST", path = "/api/build/ship", auth = "bearer", note = "publish a hardened NativeAOT build for the active project" },
    };

    /// <summary>wwwroot next to the exe → ./wwwroot → ./panel-ui/dist.</summary>
    public static string? ResolveUiDirectory()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            Path.Combine(Environment.CurrentDirectory, "wwwroot"),
            Path.Combine(Environment.CurrentDirectory, "panel-ui", "dist"),
        };
        foreach (var c in candidates)
        {
            if (Directory.Exists(c) && File.Exists(Path.Combine(c, "index.html")))
                return Path.GetFullPath(c);
        }
        // Dev fallback: climb parents for panel-ui/dist — robust against the
        // launch CWD (dotnet run uses the PROJECT dir, not the shell's).
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            var dir = new DirectoryInfo(start);
            for (var i = 0; dir is not null && i < 8; i++, dir = dir.Parent)
            {
                var probe = Path.Combine(dir.FullName, "panel-ui", "dist");
                if (Directory.Exists(probe) && File.Exists(Path.Combine(probe, "index.html")))
                    return Path.GetFullPath(probe);
            }
        }
        return null;
    }

    public const string PlaceholderHtml = """
<!DOCTYPE html>
<html><head><meta charset="utf-8"><title>AmoyFeels Panel</title>
<style>body{background:#0b1220;color:#d7e2f4;font:15px/1.6 -apple-system,sans-serif;
display:grid;place-items:center;height:100vh;margin:0}
.card{background:#121c2e;border:1px solid #24344f;border-radius:12px;padding:32px 40px;max-width:520px}
code{color:#38d0c4}h1{margin-top:0}</style></head>
<body><div class="card">
<h1>◈ AmoyFeels Panel</h1>
<p>The UI bundle is not built yet. The API is live — try:</p>
<p><code>curl -H "Authorization: Bearer &lt;token&gt;" /api/help</code></p>
<p>Build the Svelte app (<code>panel-ui</code>) or install the SDK
(which ships the bundle under <code>wwwroot/</code>).</p>
</div></body></html>
""";
}
