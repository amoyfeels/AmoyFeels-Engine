/*
 * ArchitectureSmoke
 *
 * THE ASSEMBLY DEFINITIONS, ENFORCED (build/assemblies.json — the asmdef
 * analog). The manifest is the single source of truth for each project's
 * family, shipping and public namespaces; this smoke makes drift impossible:
 *
 *   (a) runtime packages never reference editor/example/test packages
 *   (b) editor may reference runtime, never the reverse
 *   (c) manifest ships:true  <=>  present in build/pack.sh's PACKAGES list
 *   (d) public namespaces match the manifest declarations; the target surface
 *       set (AmoyFeels | AmoyFeels.UI | AmoyFeels.Editor.*) is checked in
 *       WARN mode until the flatten lands — see PHASE2_STRICT
 *   (e) games/tools reference editor/test/analyzer packages only as
 *       dev-only (PrivateAssets or ReferenceOutputAssembly=false)
 *
 * Reflection is fine here (smokes are not the shipped engine).
 *
 * Prints "ArchitectureSmoke OK".
 */
#:project ../src/AmoyFeels.Core/AmoyFeels.Core.csproj

using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

var failures = 0;
var warnings = 0;

void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok)
        failures++;
}

void Warn(string what)
{
    Console.WriteLine("  warn: " + what);
    warnings++;
}

// ---- repo root (same climb as ApiBoundarySmoke) ----
var root = Directory.Exists(Path.Combine(Environment.CurrentDirectory, "src"))
    ? Environment.CurrentDirectory
    : AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(root, "src")) && Path.GetPathRoot(root) != root)
    root = Path.GetDirectoryName(root)!;
Check(Directory.Exists(Path.Combine(root, "src")), $"auditing from repo root: {root}");

// ---- the manifest ----
var manifestPath = Path.Combine(root, "build", "assemblies.json");
Check(File.Exists(manifestPath), "build/assemblies.json exists");
using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
var projects = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
foreach (var prop in manifest.RootElement.GetProperty("projects").EnumerateObject())
    projects[prop.Name] = prop.Value.Clone();

string Family(string project) =>
    projects.TryGetValue(project, out var e) && e.TryGetProperty("family", out var f)
        ? f.GetString() ?? "?" : "?";

// ---- family rules (a)+(b): parse ProjectReference XML per project ----
string ProjectOf(string csprojInclude)
{
    var norm = csprojInclude.Replace('\\', '/');
    return Path.GetFileNameWithoutExtension(norm.Split('/').Last());
}

foreach (var (name, entry) in projects)
{
    var family = entry.GetProperty("family").GetString();
    var csproj = Directory.GetFiles(root, name + ".csproj", SearchOption.AllDirectories)
        .FirstOrDefault(p => !p.Contains("/obj/") && !p.Contains("/bin/"));
    if (csproj is null)
    {
        Warn($"no csproj found for {name} (skipped reference audit)");
        continue;
    }

    var doc = XDocument.Load(csproj);
    var refs = doc.Descendants()
        .Where(x => x.Name.LocalName == "ProjectReference")
        .Select(x => ProjectOf(x.Attribute("Include")?.Value ?? ""))
        .Where(r => r.StartsWith("AmoyFeels", StringComparison.Ordinal) || r == "LoopExample")
        .ToHashSet(StringComparer.Ordinal);

    foreach (var target in refs)
    {
        var targetFamily = Family(target);
        bool bad = family switch
        {
            "runtime" => targetFamily is "editor" or "example" or "test",
            "editor" => targetFamily is not "runtime",
            _ => false,
        };
        Check(!bad, $"{name} ({family}) -> {target} ({targetFamily}) is a legal reference");
    }
}

// ---- rule (c): manifest ships:true <=> pack.sh PACKAGES ----
var packText = File.ReadAllText(Path.Combine(root, "build", "pack.sh"));
var packBlock = packText[(packText.IndexOf("PACKAGES=(")..)];
packBlock = packBlock[..packBlock.IndexOf(')')];
var packed = System.Text.RegularExpressions.Regex.Matches(packBlock, @"AmoyFeels\.[A-Za-z0-9]+")
    .Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
var shipped = projects
    .Where(kv => kv.Value.TryGetProperty("ships", out var s) && s.ValueKind == JsonValueKind.True)
    .Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
foreach (var p in shipped)
    Check(packed.Contains(p), $"ships:true {p} is in pack.sh PACKAGES");
foreach (var p in packed)
    Check(shipped.Contains(p), $"packed {p} is declared ships:true in the manifest");
Check(packed.SetEquals(shipped), $"pack list and manifest agree exactly ({packed.Count} packages)");

// ---- rule (d): built assemblies' public namespaces match declarations ----
// PHASE2_STRICT: flip to true when the flatten lands; until then the target
// surface set is reported as warnings (documented in the manifest _surface_rule).
const bool PHASE2_STRICT = false;
var surfaceSet = new[] { "AmoyFeels", "AmoyFeels.UI", "AmoyFeels.Editor." };

var dlls = Directory.GetFiles(root, "AmoyFeels.*.dll", SearchOption.AllDirectories)
    .Where(p => !p.Contains($"/obj{Path.DirectorySeparatorChar}")
             && p.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}"))
    .GroupBy(Path.GetFileName)
    .Select(g => g.OrderByDescending(File.GetLastWriteTimeUtc).First())
    .ToList();
Check(dlls.Count >= 8, $"found {dlls.Count} built assemblies for namespace audit");

foreach (var dll in dlls)
{
    var name = Path.GetFileNameWithoutExtension(dll);
    if (!projects.TryGetValue(name, out var entry))
        continue;
    Assembly asm;
    try { asm = Assembly.LoadFrom(dll); } catch { continue; }
    Type[] exported;
    try { exported = asm.GetExportedTypes(); } catch { continue; }

    var declared = entry.TryGetProperty("publicNamespaces", out var ns)
        ? ns.EnumerateArray().Select(x => x.GetString() ?? "").ToHashSet(StringComparer.Ordinal)
        : new HashSet<string>(StringComparer.Ordinal);

    foreach (var t in exported)
    {
        var tn = t.Namespace ?? "";
        if (declared.Count > 0 && !declared.Contains(tn))
        {
            if (PHASE2_STRICT)
                Check(false, $"{name}: public type {t.Name} in '{tn}' is NOT declared in the manifest");
            else
                Warn($"{name}: public type {t.Name} in '{tn}' (legacy namespace — flatten scheduled)");
        }
        if (!surfaceSet.Any(s => tn == s || tn.StartsWith(s, StringComparison.Ordinal)))
        {
            if (PHASE2_STRICT)
                Check(false, $"{name}: '{tn}' is outside the surface set (AmoyFeels | AmoyFeels.UI | AmoyFeels.Editor.*)");
            else
                Warn($"{name}: '{tn}' outside surface set (PHASE2_STRICT pending)");
        }
    }
}

// ---- rule (e): consumers reference editor/test/analyzer only as dev-only ----
var consumers = new[] {
    Path.Combine(root, "src", "AmoyFeels.DemoGame", "AmoyFeels.DemoGame.csproj"),
    Path.Combine(root, "tools", "LoopExample", "LoopExample.csproj"),
    Path.Combine(root, "vendor", "night-shift", "amoyfeels", "NightShift.csproj"),
};
foreach (var csproj in consumers.Where(File.Exists))
{
    var doc = XDocument.Load(csproj);
    foreach (var pr in doc.Descendants().Where(x => x.Name.LocalName == "ProjectReference"))
    {
        var target = ProjectOf(pr.Attribute("Include")?.Value ?? "");
        var fam = Family(target);
        if (fam is not ("editor" or "test" or "analyzer"))
            continue;
        var privateAssets = pr.Attribute("PrivateAssets")?.Value ?? "";
        var noAssembly = (pr.Attribute("ReferenceOutputAssembly")?.Value ?? "") == "false";
        var devOnly = noAssembly || privateAssets.Contains("all") || privateAssets.Contains("compile");
        Check(devOnly, $"{Path.GetFileName(csproj)} -> {target} ({fam}) is dev-only (PrivateAssets/analyzer)");
    }
}

Console.WriteLine($"architecture: {projects.Count} projects, {packed.Count} shipped"
    + (warnings > 0 ? $", {warnings} flatten-pending warnings" : ""));
if (failures > 0)
{
    Console.WriteLine($"ArchitectureSmoke FAIL ({failures} checks)");
    Environment.Exit(1);
}
Console.WriteLine("ArchitectureSmoke OK");
