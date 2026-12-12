// ProjectsApi — the panel's project registry: scan roots for AmoyFeels projects,
// add project folders, switch the active project. Persisted in
// ~/.amoyfeels/panel.json (override with --config) following the engine's
// settings conventions: atomic writes (temp + rename) and TOLERANT reads
// (missing/corrupt file -> defaults, never a crash), unknown keys preserved.
//
// Scan rule (documented contract): a PROJECT FOLDER is a directory containing at
// least one *.csproj whose text references "AmoyFeels.". Discovery walks each
// registered root to depth 3 (skipping bin/obj/node_modules/.git). Adding a
// folder registers the FOLDER ITSELF as a root and validates it is a project.

using System.Text.Json;
using System.Text.RegularExpressions;

namespace AmoyFeels.Editor.Panel;

internal sealed class ProjectsStore
{
    private readonly string _configPath;
    private readonly object _gate = new();
    private readonly List<string> _roots = new();
    private readonly Dictionary<string, string> _lastOpened = new();
    private string? _active;
    private Dictionary<string, JsonElement> _unknown = new();

    public ProjectsStore(string configPath)
    {
        _configPath = configPath;
        Load();
    }

    /// <summary>The active project folder, or null when none is selected.</summary>
    public string? ActivePath
    {
        get
        {
            lock (_gate)
                return _active;
        }
    }

    // ------------------------------------------------------------ project scan

    public object Snapshot()
    {
        lock (_gate)
        {
            var projects = new List<object>();
            foreach (var dir in ScanFolders())
            {
                _lastOpened.TryGetValue(dir, out var opened);
                projects.Add(new
                {
                    name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)),
                    path = dir,
                    engineVersion = EngineVersion(dir),
                    lastOpened = opened,
                });
            }
            return new { projects, roots = _roots.ToList(), active = _active };
        }
    }

    /// <summary>Add a project folder (it becomes a root). Throws ArgumentException
    /// with the contract's message when the folder hosts no AmoyFeels project.</summary>
    public object AddProject(string path, bool force = false)
    {
        path = Path.GetFullPath(path);
        if (!Directory.Exists(path))
            throw new ArgumentException("no such folder");
        if (!force && !IsProjectFolder(path))
            throw new ArgumentException("not an AmoyFeels project");
        lock (_gate)
        {
            if (!_roots.Contains(path))
                _roots.Add(path);
            Save();
        }
        _lastOpened.TryGetValue(path, out var opened);
        return new
        {
            name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)),
            path,
            engineVersion = EngineVersion(path),
            lastOpened = opened,
        };
    }

    public void SetActive(string path)
    {
        path = Path.GetFullPath(path);
        lock (_gate)
        {
            if (!ScanFolders().Contains(path))
                throw new ArgumentException("unknown project");
            _active = path;
            _lastOpened[path] = DateTime.UtcNow.ToString("O");
            Save();
        }
    }

    public void RemoveProject(string path)
    {
        path = Path.GetFullPath(path);
        lock (_gate)
        {
            _roots.RemoveAll(r => string.Equals(Path.GetFullPath(r), path, StringComparison.OrdinalIgnoreCase));
            if (_active is not null && string.Equals(Path.GetFullPath(_active), path, StringComparison.OrdinalIgnoreCase))
                _active = null;
            _lastOpened.Remove(path);
            Save();
        }
    }

    // ------------------------------------------------------------ detection

    public static bool IsProjectFolder(string dir) =>
        Directory.Exists(dir) &&
        Directory.EnumerateFiles(dir, "*.csproj")
            .Any(f =>
            {
                try { return File.ReadAllText(f).Contains("AmoyFeels.", StringComparison.Ordinal); }
                catch { return false; }
            });

    private static string EngineVersion(string dir)
    {
        foreach (var f in Directory.EnumerateFiles(dir, "*.csproj"))
        {
            string text;
            try { text = File.ReadAllText(f); } catch { continue; }
            var propMatch = Regex.Match(text, "<AmoyFeelsVersion>([^<]+)</AmoyFeelsVersion>");
            var m = Regex.Match(text,
                "<PackageReference\\s+Include=\"AmoyFeels\\.[^\"]+\"\\s+Version=\"([^\"]+)\"");
            if (m.Success)
            {
                var v = m.Groups[1].Value;
                if (v == "$(AmoyFeelsVersion)" && propMatch.Success)
                    return propMatch.Groups[1].Value.Trim();
                return v;
            }
            if (propMatch.Success)
                return propMatch.Groups[1].Value.Trim();
            if (text.Contains("<ProjectReference", StringComparison.Ordinal) &&
                text.Contains("AmoyFeels.", StringComparison.Ordinal))
                return "source";
        }
        return "—";
    }

    private IEnumerable<string> ScanFolders()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in _roots)
        {
            if (!Directory.Exists(root))
                continue;
            var queue = new Queue<(string Dir, int Depth)>();
            queue.Enqueue((Path.GetFullPath(root), 0));
            while (queue.Count > 0)
            {
                var (dir, depth) = queue.Dequeue();
                if (!seen.Add(dir))
                    continue;
                if (IsProjectFolder(dir))
                    yield return dir;
                if (depth >= 3)
                    continue;
                IEnumerable<string> subs;
                try { subs = Directory.EnumerateDirectories(dir); } catch { continue; }
                foreach (var sub in subs)
                {
                    var name = Path.GetFileName(sub);
                    if (name is "bin" or "obj" or "node_modules" or ".git")
                        continue;
                    queue.Enqueue((sub, depth + 1));
                }
            }
        }
    }

    // ------------------------------------------------------------ persistence

    private void Load()
    {
        try
        {
            if (!File.Exists(_configPath))
                return;
            using var doc = JsonDocument.Parse(File.ReadAllText(_configPath));
            var r = doc.RootElement;
            if (r.TryGetProperty("roots", out var roots) && roots.ValueKind == JsonValueKind.Array)
                foreach (var x in roots.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String)
                        _roots.Add(x.GetString()!);
            if (r.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.String)
                _active = active.GetString();
            if (r.TryGetProperty("lastOpened", out var lo) && lo.ValueKind == JsonValueKind.Object)
                foreach (var p in lo.EnumerateObject())
                    _lastOpened[p.Name] = p.Value.GetString() ?? "";
            foreach (var p in r.EnumerateObject())
                if (p.Name is not ("roots" or "active" or "lastOpened"))
                    _unknown[p.Name] = p.Value.Clone();
        }
        catch (Exception)
        {
            // corrupt/partial file: defaults, never a crash (settings-store rule)
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        var tmp = _configPath + ".tmp";
        using (var writer = new StreamWriter(tmp))
        using (var utf8 = new Utf8JsonWriter(writer.BaseStream, new JsonWriterOptions { Indented = true }))
        {
            utf8.WriteStartObject();
            utf8.WritePropertyName("roots");
            utf8.WriteStartArray();
            foreach (var x in _roots)
                utf8.WriteStringValue(x);
            utf8.WriteEndArray();
            utf8.WriteString("active", _active);
            utf8.WritePropertyName("lastOpened");
            utf8.WriteStartObject();
            foreach (var (k, v) in _lastOpened)
                utf8.WriteString(k, v);
            utf8.WriteEndObject();
            foreach (var (k, v) in _unknown)   // unknown keys survive a round-trip
            {
                utf8.WritePropertyName(k);
                v.WriteTo(utf8);
            }
            utf8.WriteEndObject();
        }
        File.Move(tmp, _configPath, overwrite: true); // atomic-ish: old file survives crashes
    }
}

internal static class ProjectsApi
{
    public static void Map(WebApplication app, ProjectsStore store)
    {
        app.MapGet("/api/projects", () => Results.Json(store.Snapshot()));

        app.MapPost("/api/projects", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var (path, force) = await ReadBody(ctx);
            if (path is null)
                return Results.Json(new { ok = false, error = "path required" }, statusCode: 400);
            try
            {
                return Results.Json(new { ok = true, project = store.AddProject(path, force) });
            }
            catch (ArgumentException e)
            {
                return Results.Json(new { ok = false, error = e.Message }, statusCode: 400);
            }
        }));

        app.MapPost("/api/projects/active", (Func<HttpContext, Task<IResult>>)(async ctx =>
        {
            var (path, _) = await ReadBody(ctx);
            if (path is null)
                return Results.Json(new { ok = false, error = "path required" }, statusCode: 400);
            try
            {
                store.SetActive(path);
                return Results.Json(new { ok = true });
            }
            catch (ArgumentException e)
            {
                return Results.Json(new { ok = false, error = e.Message }, statusCode: 400);
            }
        }));

        app.MapPost("/api/fs/native-browse", (Func<HttpContext, Task<IResult>>)(ctx =>
        {
            var (picked, cancelled, error) = NativeBrowse.Pick();
            if (error is not null)
                return Task.FromResult(Results.Json(new { ok = false, error }, statusCode: 500));
            return Task.FromResult(Results.Json(cancelled
                ? new { ok = true, path = (string?)null, cancelled = true }
                : new { ok = true, path = picked, cancelled = false }));
        }));

        app.MapGet("/api/fs/list", (Func<HttpContext, Task<IResult>>)(ctx =>
        {
            var path = ctx.Request.Query["path"].ToString();
            if (path.Length == 0)
                path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception)
            {
                return Task.FromResult(Results.Json(new { ok = false, error = "bad path" }, statusCode: 400));
            }
            if (!Directory.Exists(full))
                return Task.FromResult(Results.Json(new { ok = false, error = "no such folder" }, statusCode: 404));
            var entries = new List<object>();
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(full)
                             .OrderBy(x => Path.GetFileName(x), StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileName(sub);
                    if (name is "bin" or "obj" or "node_modules" or ".git")
                        continue;
                    entries.Add(new { name, isDir = true, isProject = ProjectsStore.IsProjectFolder(sub) });
                }
            }
            catch (Exception e)
            {
                return Task.FromResult(Results.Json(new { ok = false, error = e.Message }, statusCode: 403));
            }
            return Task.FromResult(Results.Json(new
            {
                ok = true,
                path = full,
                parent = Directory.GetParent(full)?.FullName,
                entries
            }));
        }));
    }

    private static async Task<(string? Path, bool Force)> ReadBody(HttpContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.Body);
        var body = await reader.ReadToEndAsync(ctx.RequestAborted);
        try
        {
            using var doc = JsonDocument.Parse(body);
            var path = doc.RootElement.TryGetProperty("path", out var p) ? p.GetString() : null;
            var force = doc.RootElement.TryGetProperty("force", out var f) && f.ValueKind == JsonValueKind.True;
            return (path, force);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }
}
