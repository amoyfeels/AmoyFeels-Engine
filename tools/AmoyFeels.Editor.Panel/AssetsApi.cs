// AssetsApi — project-scoped asset browsing and previews for the panel.
//
// Every path is RELATIVE to the active project root. The server resolves it
// against that root and rejects rooted paths, ".." escapes, and symlink targets
// that leave the project. No endpoint ever serves an arbitrary filesystem path.

using System.Text.Json;
using System.Xml.Linq;

namespace AmoyFeels.Editor.Panel;

internal static class AssetsApi
{
    private const int SampleSize = 12;

    public static void Map(WebApplication app, ProjectsStore store)
    {
        app.MapGet("/api/assets/list", (Func<HttpContext, IResult>)(ctx =>
        {
            if (!TryRoot(store, out var root, out var error))
                return error!;
            var relative = ctx.Request.Query["path"].ToString();
            if (!TryResolve(root, relative, out var full))
                return Fail("path outside the active project");
            if (!Directory.Exists(full))
                return Fail("no such folder", 404);

            var entries = new List<object>();
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(full)
                             .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileName(dir);
                    if (name is "bin" or "obj" or "node_modules" or ".git")
                        continue;
                    entries.Add(new { name, isDir = true, size = 0L, ext = "" });
                }
                foreach (var file in Directory.EnumerateFiles(full)
                             .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
                {
                    var info = new FileInfo(file);
                    entries.Add(new
                    {
                        name = info.Name,
                        isDir = false,
                        size = info.Length,
                        ext = info.Extension.TrimStart('.').ToLowerInvariant(),
                    });
                }
            }
            catch (Exception e)
            {
                return Fail(e.Message, 403);
            }

            var current = Relative(root, full);
            string? parent = current.Length == 0
                ? null
                : current.Contains('/') ? current[..current.LastIndexOf('/')] : "";
            return Results.Json(new { ok = true, path = current, parent, entries });
        }));

        app.MapGet("/api/assets/file", (Func<HttpContext, IResult>)(ctx =>
        {
            if (!TryRoot(store, out var root, out var error))
                return error!;
            var relative = ctx.Request.Query["path"].ToString();
            if (relative.Length == 0 || !TryResolve(root, relative, out var full))
                return Fail("path outside the active project");
            if (!File.Exists(full))
                return Fail("no such file", 404);

            return Results.File(full, ContentType(full), enableRangeProcessing: true);
        }));

        app.MapGet("/api/assets/tilemap", (Func<HttpContext, IResult>)(ctx =>
        {
            if (!TryRoot(store, out var root, out var error))
                return error!;
            var relative = ctx.Request.Query["path"].ToString();
            if (relative.Length == 0 || !TryResolve(root, relative, out var full))
                return Fail("path outside the active project");
            if (!File.Exists(full))
                return Fail("no such file", 404);

            try
            {
                object summary = Path.GetExtension(full).ToLowerInvariant() switch
                {
                    ".atil" => ReadAtil(full),
                    ".csv" => ReadCsv(full),
                    ".tmx" => ReadTmx(full),
                    ".tmj" or ".json" => ReadTiledJson(full),
                    _ => throw new ArgumentException("unsupported tilemap format"),
                };
                return Results.Json(summary);
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException
                                         or JsonException or FormatException or OverflowException
                                         or EndOfStreamException or System.Xml.XmlException)
            {
                return Fail(e.Message);
            }
        }));
    }

    private static bool TryRoot(ProjectsStore store, out string root, out IResult? error)
    {
        var active = store.ActivePath;
        if (string.IsNullOrWhiteSpace(active) || !Directory.Exists(active))
        {
            root = "";
            error = Fail("no active project");
            return false;
        }
        root = Path.GetFullPath(active);
        error = null;
        return true;
    }

    private static bool TryResolve(string root, string relative, out string full)
    {
        full = "";
        if (Path.IsPathRooted(relative))
            return false;

        var candidate = Path.GetFullPath(Path.Combine(root, relative));
        // Resolve a symlink target too: a link inside the project must not serve
        // files from outside it.
        var target = Directory.Exists(candidate)
            ? Directory.ResolveLinkTarget(candidate, true)?.FullName
            : File.Exists(candidate) ? File.ResolveLinkTarget(candidate, true)?.FullName : null;
        if (target is not null)
            candidate = Path.GetFullPath(target);

        var check = Path.GetRelativePath(root, candidate);
        if (check == ".." || check.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathRooted(check))
            return false;

        full = candidate;
        return true;
    }

    private static string Relative(string root, string full)
    {
        var rel = Path.GetRelativePath(root, full);
        return rel == "." ? "" : rel.Replace(Path.DirectorySeparatorChar, '/');
    }

    private static IResult Fail(string message, int status = 400) =>
        Results.Json(new { ok = false, error = message }, statusCode: status);

    private static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".svg" => "image/svg+xml",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".opus" => "audio/ogg",
        ".mp3" => "audio/mpeg",
        ".json" or ".tmj" => "application/json; charset=utf-8",
        ".csv" or ".txt" or ".md" or ".tmx" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    };

    private static object ReadAtil(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x4C49_5441)
            throw new InvalidDataException("not an ATIL tilemap (bad magic)");
        if (reader.ReadByte() != 1)
            throw new InvalidDataException("unsupported ATIL version");

        var width = reader.ReadInt32();
        var height = reader.ReadInt32();
        var tileSize = reader.ReadInt32();
        var layerCount = reader.ReadInt32();
        if (width <= 0 || height <= 0 || tileSize <= 0 || layerCount is < 0 or > 1024)
            throw new InvalidDataException("corrupt ATIL header");

        var layers = new List<string>();
        var sample = new List<int[]>();
        var sampleW = Math.Min(SampleSize, width);
        var sampleH = Math.Min(SampleSize, height);
        for (var layer = 0; layer < layerCount; layer++)
        {
            var nameLen = reader.ReadInt32();
            if (nameLen < 0 || nameLen > 4096)
                throw new InvalidDataException("corrupt ATIL layer name");
            layers.Add(System.Text.Encoding.UTF8.GetString(reader.ReadBytes(nameLen)));

            if (layer == 0)
            {
                for (var y = 0; y < height; y++)
                {
                    var row = y < sampleH ? new int[sampleW] : null;
                    for (var x = 0; x < width; x++)
                    {
                        var tile = reader.ReadInt32();
                        if (row is not null && x < sampleW)
                            row[x] = tile;
                    }
                    if (row is not null)
                        sample.Add(row);
                }
            }
            else
            {
                stream.Seek((long)width * height * sizeof(int), SeekOrigin.Current);
            }
        }

        return new
        {
            ok = true,
            format = "ATIL",
            width,
            height,
            tileWidth = tileSize,
            tileHeight = tileSize,
            layers,
            sample,
        };
    }

    private static object ReadCsv(string path)
    {
        var lines = File.ReadAllLines(path).Where(l => l.Trim().Length > 0).ToArray();
        if (lines.Length == 0)
            throw new InvalidDataException("CSV layer is empty");
        var width = lines[0].Split(',').Length;
        var sample = lines.Take(SampleSize).Select(line =>
            line.Split(',').Take(SampleSize).Select(ParseCsvCell).ToArray()).ToArray();
        return new
        {
            ok = true,
            format = "Tiled CSV",
            width,
            height = lines.Length,
            tileWidth = 0,
            tileHeight = 0,
            layers = new[] { Path.GetFileNameWithoutExtension(path) },
            sample,
        };
    }

    private static object ReadTmx(string path)
    {
        var doc = XDocument.Load(path);
        var map = doc.Root;
        if (map is null || map.Name.LocalName != "map")
            throw new InvalidDataException("not a Tiled TMX map");

        var width = AttrInt(map, "width");
        var height = AttrInt(map, "height");
        var tileWidth = AttrInt(map, "tilewidth");
        var tileHeight = AttrInt(map, "tileheight");
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("corrupt TMX dimensions");
        var layers = map.Elements()
            .Where(e => e.Name.LocalName is "layer" or "objectgroup" or "imagelayer")
            .Select(e => (string?)e.Attribute("name") ?? "layer")
            .ToArray();

        var sample = new List<int[]>();
        var data = map.Descendants().FirstOrDefault(e =>
            e.Name.LocalName == "data" && (string?)e.Attribute("encoding") == "csv");
        if (data is not null && width > 0 && height > 0)
        {
            var values = data.Value
                .Split(new[] { ',', '\n', '\r', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out var v) ? v : 0)
                .ToArray();
            if (values.Length >= width * height)
                FillSample(sample, values, width, height);
        }

        return new
        {
            ok = true,
            format = "Tiled TMX",
            width,
            height,
            tileWidth,
            tileHeight,
            layers,
            sample,
        };
    }

    private static object ReadTiledJson(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        if (!root.TryGetProperty("width", out var widthEl)
            || !root.TryGetProperty("height", out var heightEl)
            || !root.TryGetProperty("layers", out var layersEl)
            || layersEl.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("not a Tiled JSON map");

        var width = widthEl.GetInt32();
        var height = heightEl.GetInt32();
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("corrupt Tiled JSON dimensions");
        var tileWidth = root.TryGetProperty("tilewidth", out var tw) ? tw.GetInt32() : 0;
        var tileHeight = root.TryGetProperty("tileheight", out var th) ? th.GetInt32() : 0;
        var layers = new List<string>();
        var sample = new List<int[]>();

        foreach (var layer in layersEl.EnumerateArray())
        {
            layers.Add(layer.TryGetProperty("name", out var name) ? name.GetString() ?? "layer" : "layer");
            if (sample.Count == 0 && layer.TryGetProperty("data", out var data)
                && data.ValueKind == JsonValueKind.Array)
            {
                var values = data.EnumerateArray()
                    .Select(v => v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0)
                    .ToArray();
                if (values.Length >= width * height)
                    FillSample(sample, values, width, height);
            }
        }

        return new
        {
            ok = true,
            format = "Tiled JSON",
            width,
            height,
            tileWidth,
            tileHeight,
            layers,
            sample,
        };
    }

    private static int AttrInt(XElement element, string name) =>
        int.TryParse((string?)element.Attribute(name), out var value) ? value : 0;

    private static int ParseCsvCell(string cell)
    {
        cell = cell.Trim();
        if (cell.Length == 0 || !int.TryParse(cell, out var value) || value <= 0)
            return -1;
        return value - 1;
    }

    private static void FillSample(List<int[]> sample, int[] values, int width, int height)
    {
        var sampleW = Math.Min(SampleSize, width);
        var sampleH = Math.Min(SampleSize, height);
        for (var y = 0; y < sampleH; y++)
        {
            var row = new int[sampleW];
            for (var x = 0; x < sampleW; x++)
            {
                var value = values[y * width + x];
                row[x] = value <= 0 ? -1 : value - 1;
            }
            sample.Add(row);
        }
    }
}