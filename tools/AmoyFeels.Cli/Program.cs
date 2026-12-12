using System.Reflection;

namespace AmoyFeels.Editor.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintHelp();
            return 0;
        }

        var cmd = args[0].ToLowerInvariant();
        var rest = args.Length > 1 ? args[1..] : [];

        return cmd switch
        {
            "help" or "-h" or "--help" => ReturnZero(PrintHelp),
            "version" or "-v" or "--version" => ReturnZero(PrintVersion),
            "versions" or "list" => PrintVersions(),
            "doctor" => DoctorCommand.Run(rest),
            "new" => NewCommand.Run(rest),
            "run" => RunAndShipCommands.RunGame(rest),
            "ship" => RunAndShipCommands.ShipGame(rest),
            "hub" => HubCommand.Run(rest),
            _ => Unknown(args[0]),
        };
    }

    internal static string CliVersion()
    {
        var info = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
        return typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.1.0-dev";
    }

    private static int ReturnZero(Action action) { action(); return 0; }

    private static void PrintVersion() => Console.WriteLine($"amoyfeels {CliVersion()}");

    private static int PrintVersions()
    {
        var root = SdkLocator.FindSdkRoot();
        if (root is null)
        {
            Console.WriteLine("No installed AmoyFeels SDK found.");
            Console.WriteLine($"Expected prefix: {SdkLocator.DefaultSdkRoot()}");
            return 1;
        }

        var versions = SdkLocator.InstalledVersions(root);
        Console.WriteLine($"SDK root: {root}");
        Console.WriteLine($"Feed:     {Path.Combine(root, "feed")}");
        if (versions.Count == 0)
        {
            Console.WriteLine("Installed versions: (none)");
            return 1;
        }
        Console.WriteLine("Installed versions:");
        foreach (var v in versions)
            Console.WriteLine($"  - {v}");
        return 0;
    }

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine($"amoyfeels: unknown command '{cmd}'");
        Console.Error.WriteLine("Run 'amoyfeels help' for usage.");
        return 2;
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"""
            AmoyFeels Engine CLI ({CliVersion()})

            Usage:
              amoyfeels <command> [options]

            Commands:
              new <Name> [options]     Scaffold a new standalone AmoyFeels game project
                                         --dir <path>      Target directory (default: ./<Name>)
                                         --sdk <version>   Pin a specific SDK version
                                         --force           Overwrite existing files
              doctor                   Verify .NET 10, NuGet feed, Vulkan runtime, and AOT toolchain
              run [path] [-- <args>]   Build and run a game project (forwards args after --)
              ship [path] [options]    Publish a self-contained hardened NativeAOT game build
                                         --rid <rid>       Target RID (default: host RID)
                                         --out <dir>       Output folder (default: _publish/<rid>)
                                         --no-hardened     Plain Release self-contained (no NativeAOT)
              hub [--port <p>]         Launch the AmoyFeels Hub desktop app
              versions                 List installed side-by-side AmoyFeels SDK versions
              version                  Show CLI version
              help                     Show this help message
            """);
    }
}
