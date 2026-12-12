namespace AmoyFeels.Editor.Cli;

internal static class RunAndShipCommands
{
    public static int RunGame(string[] args)
    {
        string? projectArg = null;
        var gameArgs = new List<string>();
        var passthrough = false;

        foreach (var a in args)
        {
            if (a == "--" && !passthrough)
            {
                passthrough = true;
                continue;
            }
            if (passthrough)
                gameArgs.Add(a);
            else if (a is "-h" or "--help")
            {
                Console.WriteLine("Usage: amoyfeels run [project-or-dir] [-- <game-args...>]");
                return 0;
            }
            else if (projectArg is null)
                projectArg = a;
            else
                gameArgs.Add(a);
        }

        var csproj = SdkLocator.ResolveProject(projectArg);
        if (csproj is null)
        {
            Console.Error.WriteLine("amoyfeels run: could not find a unique .csproj in the target directory.");
            Console.Error.WriteLine("Pass a path explicitly: amoyfeels run path/to/MyGame.csproj");
            return 2;
        }

        // Enable GameLink automatically for dev runs unless the caller opted out.
        if (Environment.GetEnvironmentVariable("AMOY_GAMELINK") is null)
            Environment.SetEnvironmentVariable("AMOY_GAMELINK", "1");

        var dotnetArgs = new List<string> { "run", "--project", csproj };
        if (gameArgs.Count > 0)
        {
            dotnetArgs.Add("--");
            dotnetArgs.AddRange(gameArgs);
        }

        return SdkLocator.RunPassthrough("dotnet", dotnetArgs, Path.GetDirectoryName(csproj));
    }

    public static int ShipGame(string[] args)
    {
        string? projectArg = null;
        string? rid = null;
        string? outDir = null;
        var hardened = true;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--rid" when i + 1 < args.Length:
                    rid = args[++i];
                    break;
                case "--out" or "-o" when i + 1 < args.Length:
                    outDir = args[++i];
                    break;
                case "--no-hardened":
                    hardened = false;
                    break;
                case "-h" or "--help":
                    Console.WriteLine("Usage: amoyfeels ship [project-or-dir] [--rid <rid>] [--out <dir>] [--no-hardened]");
                    return 0;
                default:
                    if (args[i].StartsWith('-'))
                    {
                        Console.Error.WriteLine($"amoyfeels ship: unknown option '{args[i]}'");
                        return 2;
                    }
                    projectArg ??= args[i];
                    break;
            }
        }

        var csproj = SdkLocator.ResolveProject(projectArg);
        if (csproj is null)
        {
            Console.Error.WriteLine("amoyfeels ship: could not find a unique .csproj in the target directory.");
            return 2;
        }

        var hostRid = SdkLocator.HostRid();
        rid ??= hostRid;
        string[] supported = ["osx-arm64", "win-x64", "win-arm64", "linux-x64", "linux-arm64"];
        if (!supported.Contains(rid, StringComparer.Ordinal))
        {
            Console.Error.WriteLine($"amoyfeels ship: unsupported RID '{rid}' (supported: {string.Join(", ", supported)})");
            return 2;
        }

        if (rid != hostRid)
            Console.WriteLine($"WARN: cross-publish {hostRid} -> {rid} requested; NativeAOT requires the target OS toolchain.");

        var projDir = Path.GetDirectoryName(csproj)!;
        var outputPath = Path.GetFullPath(outDir ?? Path.Combine(projDir, "_publish", rid));
        Directory.CreateDirectory(outputPath);

        Console.WriteLine($"Shipping {Path.GetFileName(csproj)} -> {outputPath} (RID={rid}, {(hardened ? "HARDENED NativeAOT" : "Release")})");

        var dotnetArgs = new List<string>
        {
            "publish", csproj,
            "-c", "Release",
            "-r", rid,
            "--self-contained", "true",
            "-o", outputPath,
            "--nologo",
        };

        if (hardened)
        {
            dotnetArgs.Add("-p:PublishAot=true");
            dotnetArgs.Add("-p:StripSymbols=true");
            dotnetArgs.Add("-p:DebugType=none");
            dotnetArgs.Add("-p:DebugSymbols=false");
            dotnetArgs.Add("-p:StackTraceSupport=false");
            dotnetArgs.Add("-p:EventSourceSupport=false");
            dotnetArgs.Add("-p:DebuggerSupport=false");
        }

        var rc = SdkLocator.RunPassthrough("dotnet", dotnetArgs, projDir);
        if (rc != 0)
            return rc;

        Console.WriteLine();
        Console.WriteLine($"Ship complete -> {outputPath}");
        if (rid == "osx-arm64")
            Console.WriteLine("macOS note: wrap into a signed/notarized .app bundle before distribution (see docs/guides/INSTALL.md).");
        return 0;
    }
}
