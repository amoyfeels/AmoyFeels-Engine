// HubApi — Unity-Hub / Cocos-Dashboard control plane for AmoyFeels Hub:
// SDK status & doctor checks, Create Project, Remove from list, Play / Stop,
// Open in Folder / VS Code / Rider, Upgrade SDK version, and One-Click Ship.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AmoyFeels.Editor.Panel;

internal sealed class ManagedGameProcess
{
    public required string ProjectPath { get; init; }
    public required Process Process { get; init; }
    public int Pid { get; init; }
    public DateTime StartedUtc { get; init; } = DateTime.UtcNow;
    private readonly object _logGate = new();
    private readonly Queue<string> _lines = new();
    private const int MaxLines = 120;

    public void AppendLog(string line)
    {
        lock (_logGate)
        {
            _lines.Enqueue(line);
            while (_lines.Count > MaxLines)
                _lines.Dequeue();
        }
    }

    public string[] SnapshotLogs()
    {
        lock (_logGate)
            return _lines.ToArray();
    }

    public bool IsAlive
    {
        get
        {
            try { return !Process.HasExited; }
            catch { return false; }
        }
    }

    public int? ExitCode
    {
        get
        {
            try { return Process.HasExited ? Process.ExitCode : null; }
            catch { return null; }
        }
    }
}

internal sealed class HubProcessManager
{
    private readonly ConcurrentDictionary<string, ManagedGameProcess> _procs =
        new(StringComparer.OrdinalIgnoreCase);

    public ManagedGameProcess Start(string projectDir, string csprojPath)
    {
        var key = Path.GetFullPath(projectDir);
        Stop(key);

        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = key,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["AMOY_GAMELINK"] = "1";
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("--project");
        psi.ArgumentList.Add(csprojPath);

        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("failed to start dotnet run");

        var managed = new ManagedGameProcess
        {
            ProjectPath = key,
            Process = proc,
            Pid = proc.Id,
        };

        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) managed.AppendLog(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) managed.AppendLog("[err] " + e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        _procs[key] = managed;
        return managed;
    }

    public bool Stop(string projectDir)
    {
        var key = Path.GetFullPath(projectDir);
        if (!_procs.TryRemove(key, out var managed))
            return false;
        try
        {
            if (!managed.Process.HasExited)
                managed.Process.Kill(entireProcessTree: true);
        }
        catch { /* already exited */ }
        try { managed.Process.Dispose(); } catch { }
        return true;
    }

    public object[] Snapshot()
    {
        var list = new List<object>();
        foreach (var kv in _procs)
        {
            var m = kv.Value;
            list.Add(new
            {
                path = m.ProjectPath,
                pid = m.Pid,
                alive = m.IsAlive,
                exitCode = m.ExitCode,
                startedAt = m.StartedUtc.ToString("O"),
                logs = m.SnapshotLogs(),
            });
        }
        return list.ToArray();
    }

    public void StopAll()
    {
        foreach (var key in _procs.Keys.ToArray())
            Stop(key);
    }
}

internal static class HubApi
{
    public static void Map(WebApplication app, ProjectsStore store, HubProcessManager procs)
    {
        // ---- live SDK & environment health ----------------------------------
        app.MapGet("/api/sdk/status", () => Results.Json(BuildSdkStatus()));

        // ---- create new standalone SDK project ------------------------------
        app.MapPost("/api/projects/create", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var body = await ReadJson(ctx);
            var name = GetStr(body, "name")?.Trim();
            var parentDir = GetStr(body, "parentDir")?.Trim();
            var sdkVersion = GetStr(body, "sdkVersion")?.Trim();

            if (string.IsNullOrWhiteSpace(name))
                return Results.Json(new { ok = false, error = "project name is required" }, statusCode: 400);

            if (string.IsNullOrWhiteSpace(parentDir))
                parentDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "amoyfeels-projects");

            var status = ReadSdkSummary();
            if (string.IsNullOrWhiteSpace(sdkVersion))
                sdkVersion = status.Versions.FirstOrDefault() ?? "0.1.0-sdk";

            var safeId = ToSafeIdentifier(name);
            var gameClass = safeId.EndsWith("Game", StringComparison.Ordinal) ? safeId : safeId + "Game";
            var targetDir = Path.GetFullPath(Path.Combine(parentDir, name));

            if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
                return Results.Json(new { ok = false, error = $"folder '{targetDir}' already exists and is not empty" }, statusCode: 400);

            try
            {
                Directory.CreateDirectory(targetDir);
                File.WriteAllText(Path.Combine(targetDir, $"{safeId}.csproj"), BuildCsproj(safeId, name, sdkVersion));
                File.WriteAllText(Path.Combine(targetDir, $"{gameClass}.cs"), BuildGameCs(safeId, gameClass, name));
                File.WriteAllText(Path.Combine(targetDir, ".gitignore"), BuildGitignore());
                File.WriteAllText(Path.Combine(targetDir, "README.md"), BuildReadme(name, safeId, sdkVersion));

                var project = store.AddProject(targetDir);
                store.SetActive(targetDir);
                return Results.Json(new { ok = true, project });
            }
            catch (Exception e)
            {
                return Results.Json(new { ok = false, error = e.Message }, statusCode: 500);
            }
        }));

        // ---- remove project root from Hub list (never deletes disk files) ---
        app.MapPost("/api/projects/remove", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var body = await ReadJson(ctx);
            var path = GetStr(body, "path");
            if (string.IsNullOrWhiteSpace(path))
                return Results.Json(new { ok = false, error = "path required" }, statusCode: 400);
            store.RemoveProject(path);
            return Results.Json(new { ok = true });
        }));

        // ---- play / stop / running status -----------------------------------
        app.MapGet("/api/projects/running", () => Results.Json(new { ok = true, running = procs.Snapshot() }));

        app.MapPost("/api/projects/play", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var body = await ReadJson(ctx);
            var path = GetStr(body, "path") ?? store.ActivePath;
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return Results.Json(new { ok = false, error = "valid project path required" }, statusCode: 400);

            var csproj = Directory.EnumerateFiles(path, "*.csproj").FirstOrDefault();
            if (csproj is null)
                return Results.Json(new { ok = false, error = "no .csproj found in folder" }, statusCode: 400);

            try
            {
                var managed = procs.Start(path, csproj);
                store.SetActive(path);
                return Results.Json(new { ok = true, pid = managed.Pid, path = managed.ProjectPath });
            }
            catch (Exception e)
            {
                return Results.Json(new { ok = false, error = e.Message }, statusCode: 500);
            }
        }));

        app.MapPost("/api/projects/stop", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var body = await ReadJson(ctx);
            var path = GetStr(body, "path") ?? store.ActivePath;
            if (string.IsNullOrWhiteSpace(path))
                return Results.Json(new { ok = false, error = "path required" }, statusCode: 400);
            var stopped = procs.Stop(path);
            return Results.Json(new { ok = true, stopped });
        }));

        // ---- open project in OS file manager / VS Code / Rider --------------
        app.MapPost("/api/projects/open", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var body = await ReadJson(ctx);
            var path = GetStr(body, "path") ?? store.ActivePath;
            var target = (GetStr(body, "target") ?? "folder").ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return Results.Json(new { ok = false, error = "no such folder" }, statusCode: 400);

            var full = Path.GetFullPath(path);
            try
            {
                var (ok, err) = LaunchExternal(full, target);
                if (!ok)
                    return Results.Json(new { ok = false, error = err }, statusCode: 400);
                return Results.Json(new { ok = true });
            }
            catch (Exception e)
            {
                return Results.Json(new { ok = false, error = e.Message }, statusCode: 500);
            }
        }));

        // ---- upgrade pinned SDK version in project's .csproj ----------------
        app.MapPost("/api/projects/upgrade-sdk", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var body = await ReadJson(ctx);
            var path = GetStr(body, "path") ?? store.ActivePath;
            var version = GetStr(body, "version")?.Trim();
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(version))
                return Results.Json(new { ok = false, error = "path and version required" }, statusCode: 400);

            var csproj = Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*.csproj").FirstOrDefault()
                : null;
            if (csproj is null)
                return Results.Json(new { ok = false, error = "no .csproj found in folder" }, statusCode: 404);

            try
            {
                var text = File.ReadAllText(csproj);
                string updated;
                if (Regex.IsMatch(text, @"<AmoyFeelsVersion>[^<]+</AmoyFeelsVersion>"))
                {
                    updated = Regex.Replace(
                        text,
                        @"<AmoyFeelsVersion>[^<]+</AmoyFeelsVersion>",
                        $"<AmoyFeelsVersion>{XmlEscape(version)}</AmoyFeelsVersion>");
                }
                else
                {
                    updated = Regex.Replace(
                        text,
                        @"(<PackageReference\s+Include=""AmoyFeels\.[^""]+""\s+Version="")([^""]+)("")",
                        $"${{1}}{XmlEscape(version)}${{3}}");
                }
                if (updated == text)
                    return Results.Json(new { ok = false, error = "no AmoyFeels PackageReference version found to update (source project?)" }, statusCode: 400);

                File.WriteAllText(csproj, updated);
                return Results.Json(new { ok = true, engineVersion = version });
            }
            catch (Exception e)
            {
                return Results.Json(new { ok = false, error = e.Message }, statusCode: 500);
            }
        }));

        // ---- one-click hardened NativeAOT ship for active project -----------
        app.MapPost("/api/build/ship", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var body = await ReadJson(ctx);
            var path = GetStr(body, "path") ?? store.ActivePath;
            var rid = GetStr(body, "rid")?.Trim();
            var hardened = GetBool(body, "hardened", defaultValue: true);

            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return Results.Json(new { ok = false, error = "select an active project first" }, statusCode: 400);

            var csproj = Directory.EnumerateFiles(path, "*.csproj").FirstOrDefault();
            if (csproj is null)
                return Results.Json(new { ok = false, error = "no .csproj found in active project" }, statusCode: 400);

            rid = string.IsNullOrWhiteSpace(rid) ? HostRid() : rid;
            string[] supported = ["osx-arm64", "win-x64", "win-arm64", "linux-x64", "linux-arm64"];
            if (!supported.Contains(rid, StringComparer.Ordinal))
                return Results.Json(new { ok = false, error = $"unsupported RID '{rid}'" }, statusCode: 400);

            var outDir = Path.Combine(Path.GetFullPath(path), "_publish", rid);
            Directory.CreateDirectory(outDir);

            var args = new List<string>
            {
                "publish", csproj,
                "-c", "Release",
                "-r", rid,
                "--self-contained", "true",
                "-o", outDir,
                "--nologo",
            };
            if (hardened)
            {
                args.Add("-p:PublishAot=true");
                args.Add("-p:StripSymbols=true");
                args.Add("-p:DebugType=none");
                args.Add("-p:DebugSymbols=false");
                args.Add("-p:StackTraceSupport=false");
                args.Add("-p:EventSourceSupport=false");
                args.Add("-p:DebuggerSupport=false");
            }

            var (rc, stdout, stderr) = await RunCaptureAsync("dotnet", args, path, ctx.RequestAborted);
            var combined = (stdout + "\n" + stderr).Trim();
            var artifacts = new List<object>();
            if (Directory.Exists(outDir))
            {
                foreach (var f in Directory.EnumerateFiles(outDir, "*", SearchOption.TopDirectoryOnly))
                {
                    var fi = new FileInfo(f);
                    artifacts.Add(new { name = fi.Name, size = fi.Length, when = fi.LastWriteTimeUtc.ToString("O") });
                }
            }

            return Results.Json(new
            {
                ok = rc == 0,
                exitCode = rc,
                rid,
                hardened,
                outputDir = outDir,
                log = combined,
                artifacts,
                error = rc == 0 ? null : $"dotnet publish failed (exit {rc})",
            });
        }));
    }

    // --------------------------------------------------------- SDK introspection

    private sealed record SdkSummary(string? Root, string? FeedPath, int FeedPackageCount, List<string> Versions);

    private static string DefaultSdkRoot()
    {
        if (OperatingSystem.IsMacOS()) return "/usr/local/amoyfeels";
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmoyFeels");
        return "/opt/amoyfeels";
    }

    private static SdkSummary ReadSdkSummary()
    {
        string? root = null;
        var env = Environment.GetEnvironmentVariable("AMOYFEELS_SDK_ROOT");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
            root = Path.GetFullPath(env);
        else
        {
            var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var maybe = Path.GetFullPath(Path.Combine(baseDir, "..", "..", ".."));
            if (Directory.Exists(Path.Combine(maybe, "sdk")) || Directory.Exists(Path.Combine(maybe, "feed")))
                root = maybe;
            else if (Directory.Exists(DefaultSdkRoot()))
                root = DefaultSdkRoot();
        }

        var versions = new List<string>();
        string? feedPath = null;
        var pkgCount = 0;
        if (root is not null)
        {
            var sdkDir = Path.Combine(root, "sdk");
            if (Directory.Exists(sdkDir))
            {
                var found = new List<(string Ver, DateTime Mod)>();
                foreach (var d in Directory.GetDirectories(sdkDir))
                {
                    var vf = Path.Combine(d, "VERSION");
                    var v = File.Exists(vf) ? File.ReadAllText(vf).Trim() : Path.GetFileName(d);
                    if (!string.IsNullOrWhiteSpace(v))
                        found.Add((v, Directory.GetLastWriteTimeUtc(d)));
                }
                found.Sort((a, b) => b.Mod.CompareTo(a.Mod));
                versions = found.Select(x => x.Ver).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            feedPath = Path.Combine(root, "feed");
            if (Directory.Exists(feedPath))
                pkgCount = Directory.GetFiles(feedPath, "AmoyFeels.*.nupkg").Length;
        }
        return new SdkSummary(root, feedPath, pkgCount, versions);
    }

    private static object BuildSdkStatus()
    {
        var summary = ReadSdkSummary();
        var (rcDotnet, verOut, _) = RunCapture("dotnet", ["--version"]);
        var dotnetVersion = rcDotnet == 0 ? verOut.Trim() : null;

        string? registeredFeed = null;
        var feedMatches = false;
        if (rcDotnet == 0)
        {
            var (rcSrc, srcOut, _) = RunCapture("dotnet", ["nuget", "list", "source"]);
            if (rcSrc == 0)
            {
                var lines = srcOut.Split('\n').Select(l => l.Trim()).ToArray();
                for (var i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains("amoyfeels-local", StringComparison.OrdinalIgnoreCase))
                    {
                        registeredFeed = i + 1 < lines.Length ? lines[i + 1] : "";
                        break;
                    }
                }
                if (registeredFeed is not null && summary.FeedPath is not null)
                {
                    var cmp = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                    feedMatches = string.Equals(
                        Path.GetFullPath(registeredFeed).TrimEnd(Path.DirectorySeparatorChar),
                        Path.GetFullPath(summary.FeedPath).TrimEnd(Path.DirectorySeparatorChar),
                        cmp);
                }
            }
        }

        string vulkanStatus = "native";
        var vulkanOk = true;
        if (OperatingSystem.IsMacOS())
        {
            var latest = summary.Versions.FirstOrDefault();
            if (summary.Root is not null && latest is not null)
            {
                var vkDir = Path.Combine(summary.Root, "sdk", latest, "vulkan-runtime");
                var loader = Path.Combine(vkDir, "libvulkan.1.dylib");
                var driver = Path.Combine(vkDir, "libvulkan_kosmickrisp.dylib");
                var icd = Path.Combine(vkDir, "vulkan", "icd.d", "libkosmickrisp_icd.json");
                if (!File.Exists(loader) || !File.Exists(driver) || !File.Exists(icd))
                {
                    vulkanOk = false;
                    vulkanStatus = "missing KosmicKrisp files";
                }
                else if (new FileInfo(loader).Length < 10_000 || new FileInfo(driver).Length < 10_000)
                {
                    vulkanOk = false;
                    vulkanStatus = "Git LFS pointer stub (reinstall SDK)";
                }
                else
                {
                    vulkanStatus = "KosmicKrisp verified";
                }
            }
            else
            {
                vulkanOk = false;
                vulkanStatus = "SDK not installed";
            }
        }

        var (rcClang, clangOut, _) = OperatingSystem.IsWindows()
            ? RunCapture("where", ["link.exe"])
            : RunCapture(OperatingSystem.IsMacOS() ? "clang" : "gcc", ["--version"]);
        var aotToolchain = rcClang == 0 ? clangOut.Split('\n')[0].Trim() : null;

        return new
        {
            ok = true,
            hostRid = HostRid(),
            os = RuntimeInformation.OSDescription.Trim(),
            dotnetVersion,
            sdkRoot = summary.Root,
            versions = summary.Versions,
            feedPath = summary.FeedPath,
            feedPackageCount = summary.FeedPackageCount,
            feedRegistered = registeredFeed is not null,
            registeredFeedPath = registeredFeed,
            feedMatches,
            vulkanOk,
            vulkanStatus,
            aotToolchain,
        };
    }

    private static string HostRid()
    {
        var arch = RuntimeInformation.OSArchitecture;
        if (OperatingSystem.IsMacOS()) return "osx-arm64";
        if (OperatingSystem.IsWindows()) return arch == Architecture.Arm64 ? "win-arm64" : "win-x64";
        return arch == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
    }

    // --------------------------------------------------------- process helpers

    private static (bool Ok, string? Error) LaunchExternal(string fullPath, string target)
    {
        if (target == "folder")
        {
            if (OperatingSystem.IsMacOS()) Process.Start("open", fullPath);
            else if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", fullPath);
            else Process.Start("xdg-open", fullPath);
            return (true, null);
        }
        if (target == "vscode")
        {
            if (OperatingSystem.IsMacOS())
            {
                var (rc, _, _) = RunCapture("which", ["code"]);
                if (rc == 0) Process.Start("code", fullPath);
                else Process.Start("open", ["-a", "Visual Studio Code", fullPath]);
            }
            else
            {
                Process.Start("code", fullPath);
            }
            return (true, null);
        }
        if (target == "rider")
        {
            if (OperatingSystem.IsMacOS())
                Process.Start("open", ["-a", "Rider", fullPath]);
            else
                Process.Start("rider", fullPath);
            return (true, null);
        }
        return (false, $"unknown open target '{target}' (use folder | vscode | rider)");
    }

    private static (int ExitCode, string StdOut, string StdErr) RunCapture(string fileName, IReadOnlyList<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return (-1, "", "failed to start");
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, stdout, stderr);
        }
        catch (Exception e) { return (-1, "", e.Message); }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunCaptureAsync(
        string fileName, IReadOnlyList<string> args, string workingDir, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                WorkingDirectory = workingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return (-1, "", "failed to start");
            var outTask = p.StandardOutput.ReadToEndAsync(ct);
            var errTask = p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            return (p.ExitCode, await outTask, await errTask);
        }
        catch (Exception e) { return (-1, "", e.Message); }
    }

    // --------------------------------------------------------- JSON + template

    private static async Task<JsonElement?> ReadJson(HttpContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
        var raw = await reader.ReadToEndAsync(ctx.RequestAborted);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }

    private static string? GetStr(JsonElement? el, string prop) =>
        el is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static bool GetBool(JsonElement? el, string prop, bool defaultValue) =>
        el is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(prop, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : defaultValue;

    private static string ToSafeIdentifier(string raw)
    {
        var sb = new StringBuilder();
        var upperNext = true;
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(upperNext ? char.ToUpperInvariant(ch) : ch);
                upperNext = false;
            }
            else upperNext = true;
        }
        if (sb.Length == 0 || !char.IsLetter(sb[0])) sb.Insert(0, "MyGame");
        return sb.ToString();
    }

    private static string XmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string BuildCsproj(string safeId, string displayName, string sdkVersion) =>
        $$"""
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
            <LangVersion>latest</LangVersion>
            <IsAotCompatible>true</IsAotCompatible>
            <RootNamespace>{{safeId}}</RootNamespace>
            <Description>{{XmlEscape(displayName)}} — built with AmoyFeels Engine.</Description>
            <AmoyFeelsVersion>{{XmlEscape(sdkVersion)}}</AmoyFeelsVersion>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="AmoyFeels.Hosting" Version="$(AmoyFeelsVersion)" />
            <PackageReference Include="AmoyFeels.Generator" Version="$(AmoyFeelsVersion)" PrivateAssets="all" />
            <PackageReference Include="AmoyFeels.VulkanMac" Version="$(AmoyFeelsVersion)" Condition="$([MSBuild]::IsOSPlatform('OSX'))" />
          </ItemGroup>

        </Project>
        """;

    private static string BuildGameCs(string safeId, string gameClass, string displayName)
    {
        var escapedTitle = displayName.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $$"""
        using AmoyFeels;

        namespace {{safeId}};

        public sealed class {{gameClass}} : Game
        {
            private OrthoCamera2D _camera = null!;
            private ShapeBatch _shapes = null!;
            private (FontAtlas Font, Texture2D Tex) _text;

            public {{gameClass}}()
                : base("{{escapedTitle}}", 1280, 720, resizable: true)
            {
            }

            protected override void Initialize()
            {
                _camera = new OrthoCamera2D
                {
                    Position = new float2(640, 360),
                    Zoom = 1f,
                    PixelPerfect = false,
                    ViewSize = new float2(1280, 720),
                };
                _shapes = new ShapeBatch(Renderer);
                var fontPath = SystemFont.FindSystemFont()
                    ?? throw new InvalidOperationException("No system font found.");
                var font = new FontAtlas(fontPath, 16);
                _text = (font, Renderer.CreateTexture2D(font.Width, font.Height, font.Rgba));
            }

            protected override void Update(TimeInfo time)
            {
                if (Input.Pressed(Key.Escape)) Window.RequestClose();
                if (Input.Pressed(Key.F1)) Settings.Toggle();
            }

            protected override void Draw()
            {
                Renderer.Begin2D(_camera);
                _shapes.Circle(new float2(640, 330), 48, new Color(0.97f, 0.78f, 0.28f), 32, layer: 1);
                var layout = TextLayout.Layout(_text.Font, "Hello from {{escapedTitle}}!", new float2(0, 0), 0, new Color(0.8f, 0.9f, 1f));
                foreach (var q in layout.Quads)
                {
                    Renderer.DrawSprite(_text.Tex, new Sprite2D
                    {
                        Position = new float2(500 + q.Position.X, 430 - q.Position.Y),
                        Size = q.Size,
                        Color = q.Color,
                        UvMin = q.UvMin,
                        UvMax = q.UvMax,
                        Layer = 2,
                    });
                }
                Renderer.End2D();
            }

            public override void Dispose()
            {
                _text.Font?.Dispose();
                base.Dispose();
            }
        }
        """;
    }

    private static string BuildGitignore() => "bin/\nobj/\n_publish/\n.idea/\n.vs/\n*.user\ncrash-reports/\n.DS_Store\n";

    private static string BuildReadme(string displayName, string safeId, string sdkVersion) =>
        $"# {displayName}\n\nBuilt with **AmoyFeels Engine** (SDK `{sdkVersion}`).\n\n```bash\namoyfeels run\n```\n";
}
