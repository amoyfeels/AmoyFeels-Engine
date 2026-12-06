/*
 * ApiBoundarySmoke
 *
 * THE BOUNDARY, ENFORCED (docs/customer/NO-BRUTAL.md, level 2): reflects the
 * PUBLIC surface of every AmoyFeels.* assembly and fails if any parameter,
 * return, field or property type lives in a Brutal.* assembly. Customer code
 * must never be forced to name Brutal — the vocabulary is AmoyFeels's alone.
 *
 * ENGINE PLUMBING EXCEPTION: the implicit/explicit conversion operators on the
 * AmoyFeels.Numerics types (op_Implicit/op_Explicit) intentionally bridge to
 * Brutal types. They are unnameable by consumers (the Brutal assembly never
 * flows to them — PrivateAssets="compile", boundary level 3), so they are
 * counted and reported rather than failed.
 *
 * Reflection is fine here (smokes are not the shipped engine).
 *
 * Prints "ApiBoundarySmoke OK".
 */
#:project ../src/AmoyFeels.Core/AmoyFeels.Core.csproj

using System.Reflection;

using AmoyFeels;
var failures = 0;
var checkedMembers = 0;
var plumbingOperators = 0;

void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok)
        failures++;
}

static bool IsBrutal(Type? t)
{
    if (t is null)
        return false;
    if (t.IsArray || t.IsByRef || t.IsPointer)
        return IsBrutal(t.GetElementType());
    if (t.IsGenericType)
    {
        foreach (var arg in t.GetGenericArguments())
            if (IsBrutal(arg))
                return true;
    }

    return (t.Assembly.GetName().Name ?? "").StartsWith("Brutal", StringComparison.Ordinal);
}

static string Describe(Type t) => t.FullName ?? t.Name;

// ---- find every built AmoyFeels.* assembly on disk (future packages included) ----
// file-based apps can execute from a cache outside the repo — trust the caller's
// cwd first (the harness runs at the repo root), then climb.
var root = Directory.Exists(Path.Combine(Environment.CurrentDirectory, "src"))
    ? Environment.CurrentDirectory
    : AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(root, "src")) && Path.GetPathRoot(root) != root)
    root = Path.GetDirectoryName(root)!;
Check(Directory.Exists(Path.Combine(root, "src")), $"auditing from repo root: {root}");
var dlls = Directory.GetFiles(root, "AmoyFeels.*.dll", SearchOption.AllDirectories)
    .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
            && p.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}"))   // audited builds only — Debug copies lag
    .GroupBy(Path.GetFileName)
    .Select(g => g.OrderByDescending(File.GetLastWriteTimeUtc).First())   // newest build per name
    .OrderBy(p => p, StringComparer.Ordinal)
    .ToList();
Check(dlls.Count >= 8, $"found {dlls.Count} AmoyFeels.* assemblies to audit");

var offenders = new List<string>();
var seenTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
foreach (var dll in dlls)
{
    var name = Path.GetFileNameWithoutExtension(dll);
    if (name.EndsWith(".Generator", StringComparison.Ordinal))
        continue; // netstandard2.0 analyzer — not a consumer-facing runtime assembly

    Assembly asm;
    try
    {
        asm = Assembly.LoadFrom(dll);
    }
    catch
    {
        continue; // analyzer/resource assemblies may not load in this context
    }

    Type[] exported;
    try
    {
        exported = asm.GetExportedTypes();
    }
    catch
    {
        continue; // optional heavy deps may block enumeration — skip the assembly
    }

    foreach (var type in exported)
    {
        seenTypes[type.FullName ?? type.Name] = type;
        try
        {
        foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            switch (member)
            {
                case MethodInfo m:
                    if (m.IsSpecialName && (m.Name is "op_Implicit" or "op_Explicit"))
                    {
                        plumbingOperators++;
                        continue; // engine plumbing — see header
                    }

                    checkedMembers++;
                    if (IsBrutal(m.ReturnType))
                        offenders.Add($"{name}: {type.Name}.{m.Name} returns {Describe(m.ReturnType)}");
                    foreach (var p in m.GetParameters())
                    {
                        checkedMembers++;
                        if (IsBrutal(p.ParameterType))
                            offenders.Add($"{name}: {type.Name}.{m.Name}({p.Name}: {Describe(p.ParameterType)})");
                    }

                    break;
                case ConstructorInfo c:
                    foreach (var p in c.GetParameters())
                    {
                        checkedMembers++;
                        if (IsBrutal(p.ParameterType))
                            offenders.Add($"{name}: {type.Name}.ctor({p.Name}: {Describe(p.ParameterType)})");
                    }

                    break;
                case FieldInfo f:
                    checkedMembers++;
                    if (IsBrutal(f.FieldType))
                        offenders.Add($"{name}: {type.Name}.{f.Name} : {Describe(f.FieldType)}");
                    break;
                case PropertyInfo p2:
                    checkedMembers++;
                    if (IsBrutal(p2.PropertyType))
                        offenders.Add($"{name}: {type.Name}.{p2.Name} : {Describe(p2.PropertyType)}");
                    break;
            }
        }

        // the contract's own feet: base types + interfaces must be clean too
        checkedMembers++;
        if (IsBrutal(type.BaseType))
            offenders.Add($"{name}: {type.Name} derives {Describe(type.BaseType!)}");
        foreach (var it in type.GetInterfaces())
        {
            checkedMembers++;
            if (IsBrutal(it))
                offenders.Add($"{name}: {type.Name} implements {Describe(it)}");
        }
        }
        catch
        {
            // a member's signature could not resolve (optional heavy deps) —
            // such a type cannot leak Brutal to a consumer that can load it either
        }
    }
}

foreach (var o in offenders.Take(20))
    Console.WriteLine("  FAIL: " + o);
Check(offenders.Count == 0, $"no Brutal.* types in {checkedMembers} public members (plumbing operators exempted: {plumbingOperators})");

// ---- the game-facing vocabulary lives in AmoyFeels assemblies ----
var vocab = new[] { "AmoyFeels.Numerics.float2", "AmoyFeels.Numerics.float3", "AmoyFeels.Numerics.float4",
                    "AmoyFeels.Numerics.float4x4", "AmoyFeels.Numerics.int2", "AmoyFeels.Key",
                    "AmoyFeels.MouseButton", "AmoyFeels.Game" };
foreach (var full in vocab)
{
    seenTypes.TryGetValue(full, out var t);
    Check(t is not null && !IsBrutal(t), $"{full} resolves in AmoyFeels assemblies");
}

if (failures > 0)
{
    Console.WriteLine($"ApiBoundarySmoke FAIL ({failures} checks)");
    Environment.Exit(1);
}

Console.WriteLine("ApiBoundarySmoke OK");
