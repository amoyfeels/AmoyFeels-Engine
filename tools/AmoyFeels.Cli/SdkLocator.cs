using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AmoyFeels.Editor.Cli;

internal static class SdkLocator
{
    internal const string FeedSourceName = "amoyfeels-local";

    internal static string DefaultSdkRoot()
    {
        if (OperatingSystem.IsMacOS())
            return "/usr/local/amoyfeels";
        if (OperatingSystem.IsWindows())
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AmoyFeels");
        return "/opt/amoyfeels";
    }

    internal static string? FindSdkRoot()
    {
        var env = Environment.GetEnvironmentVariable("AMOYFEELS_SDK_ROOT");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
            return Path.GetFullPath(env);

        var candidates = new List<string> { DefaultSdkRoot() };
        if (OperatingSystem.IsWindows())
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(pf))
                candidates.Add(Path.Combine(pf, "AmoyFeels"));
        }

        // Also infer from the running binary's own location (<root>/sdk/<ver>/cli/amoyfeels)
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var maybeRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "..", ".."));
        if (Directory.Exists(Path.Combine(maybeRoot, "sdk")) || Directory.Exists(Path.Combine(maybeRoot, "feed")))
            candidates.Insert(0, maybeRoot);

        foreach (var c in candidates)
        {
            if (Directory.Exists(c))
                return Path.GetFullPath(c);
        }
        return null;
    }

    internal static List<string> InstalledVersions(string sdkRoot)
    {
        var sdkDir = Path.Combine(sdkRoot, "sdk");
        if (!Directory.Exists(sdkDir))
            return [];

        var list = new List<(string Version, DateTime Modified)>();
        foreach (var dir in Directory.GetDirectories(sdkDir))
        {
            var verFile = Path.Combine(dir, "VERSION");
            var ver = File.Exists(verFile)
                ? File.ReadAllText(verFile).Trim()
                : Path.GetFileName(dir);
            if (!string.IsNullOrWhiteSpace(ver))
                list.Add((ver, Directory.GetLastWriteTimeUtc(dir)));
        }

        list.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        return list.Select(x => x.Version).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static string? LatestVersion(string? sdkRoot)
    {
        if (sdkRoot is null) return null;
        var versions = InstalledVersions(sdkRoot);
        return versions.Count > 0 ? versions[0] : null;
    }

    internal static string HostRid()
    {
        var arch = RuntimeInformation.OSArchitecture;
        if (OperatingSystem.IsMacOS())
            return "osx-arm64";
        if (OperatingSystem.IsWindows())
            return arch == Architecture.Arm64 ? "win-arm64" : "win-x64";
        return arch == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
    }

    internal static string? ResolveProject(string? pathOrDir)
    {
        var target = string.IsNullOrWhiteSpace(pathOrDir)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(pathOrDir);

        if (File.Exists(target) && target.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            return target;

        if (!Directory.Exists(target))
            return null;

        var csprojs = Directory.GetFiles(target, "*.csproj", SearchOption.TopDirectoryOnly);
        return csprojs.Length == 1 ? csprojs[0] : null;
    }

    internal static (int ExitCode, string StdOut, string StdErr) RunCapture(
        string fileName,
        IReadOnlyList<string> args,
        string? workingDirectory = null)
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
            if (!string.IsNullOrWhiteSpace(workingDirectory))
                psi.WorkingDirectory = workingDirectory;
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc is null)
                return (-1, "", $"failed to start '{fileName}'");

            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            return (proc.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }

    internal static int RunPassthrough(
        string fileName,
        IReadOnlyList<string> args,
        string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
        };
        if (!string.IsNullOrWhiteSpace(workingDirectory))
            psi.WorkingDirectory = workingDirectory;
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            Console.Error.WriteLine($"amoyfeels: failed to start '{fileName}'");
            return 1;
        }
        proc.WaitForExit();
        return proc.ExitCode;
    }

    internal static bool IsGitLfsPointer(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists)
                return true;
            if (info.Length < 10_000)
            {
                using var reader = new StreamReader(filePath);
                var first = reader.ReadLine() ?? "";
                if (first.StartsWith("version https://git-lfs.github.com/", StringComparison.Ordinal))
                    return true;
                return true;
            }
            return false;
        }
        catch
        {
            return true;
        }
    }
}
