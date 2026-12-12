using System.Runtime.InteropServices;

namespace AmoyFeels.Editor.Cli;

internal static class DoctorCommand
{
    public static int Run(string[] args)
    {
        var failures = 0;
        var warnings = 0;

        void Ok(string label, string detail) => Console.WriteLine($"  [OK]   {label,-20} {detail}");
        void Warn(string label, string detail) { warnings++; Console.WriteLine($"  [WARN] {label,-20} {detail}"); }
        void Fail(string label, string detail) { failures++; Console.WriteLine($"  [FAIL] {label,-20} {detail}"); }

        Console.WriteLine($"AmoyFeels Doctor — {RuntimeInformation.OSDescription.Trim()} ({SdkLocator.HostRid()})");
        Console.WriteLine();

        // 1. .NET 10 SDK
        var (rcDotnet, verOut, _) = SdkLocator.RunCapture("dotnet", ["--version"]);
        var dotnetVer = verOut.Trim();
        if (rcDotnet == 0 && !string.IsNullOrWhiteSpace(dotnetVer))
        {
            var majorStr = dotnetVer.Split('.')[0];
            if (int.TryParse(majorStr, out var major) && major >= 10)
                Ok(".NET SDK", dotnetVer);
            else
                Fail(".NET SDK", $"found {dotnetVer}, but .NET 10.0+ is required (https://dotnet.microsoft.com/download)");
        }
        else
        {
            Fail(".NET SDK", "not found on PATH (install .NET 10 SDK from https://dotnet.microsoft.com/download)");
        }

        // 2. Installed AmoyFeels SDK + feed
        var sdkRoot = SdkLocator.FindSdkRoot();
        string? latestVer = null;
        string? expectedFeed = null;
        if (sdkRoot is not null)
        {
            var versions = SdkLocator.InstalledVersions(sdkRoot);
            expectedFeed = Path.Combine(sdkRoot, "feed");
            if (versions.Count > 0)
            {
                latestVer = versions[0];
                Ok("AmoyFeels SDK", $"{string.Join(", ", versions)} ({sdkRoot})");
            }
            else
            {
                Warn("AmoyFeels SDK", $"directory exists ({sdkRoot}) but no sdk/<version>/ found");
            }

            if (Directory.Exists(expectedFeed))
            {
                var nupkgs = Directory.GetFiles(expectedFeed, "AmoyFeels.*.nupkg").Length;
                if (nupkgs > 0)
                    Ok("Local NuGet feed", $"{nupkgs} package(s) in {expectedFeed}");
                else
                    Fail("Local NuGet feed", $"no AmoyFeels.*.nupkg found in {expectedFeed}");
            }
            else
            {
                Fail("Local NuGet feed", $"missing directory {expectedFeed}");
            }
        }
        else
        {
            Warn("AmoyFeels SDK", $"no installed SDK found at {SdkLocator.DefaultSdkRoot()} (install AmoyFeelsSDK or set AMOYFEELS_SDK_ROOT)");
        }

        // 3. NuGet source `amoyfeels-local`
        if (rcDotnet == 0)
        {
            var (rcSrc, srcOut, _) = SdkLocator.RunCapture("dotnet", ["nuget", "list", "source"]);
            if (rcSrc == 0)
            {
                var lines = srcOut.Split('\n').Select(l => l.Trim()).ToArray();
                string? registeredPath = null;
                for (var i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains(SdkLocator.FeedSourceName, StringComparison.OrdinalIgnoreCase))
                    {
                        registeredPath = i + 1 < lines.Length ? lines[i + 1] : "";
                        break;
                    }
                }

                if (registeredPath is null)
                {
                    var target = expectedFeed ?? Path.Combine(SdkLocator.DefaultSdkRoot(), "feed");
                    Fail("NuGet source", $"'{SdkLocator.FeedSourceName}' is not registered — run: dotnet nuget add source \"{target}\" --name {SdkLocator.FeedSourceName}");
                }
                else if (expectedFeed is not null && !PathsEqual(registeredPath, expectedFeed))
                {
                    Warn("NuGet source", $"'{SdkLocator.FeedSourceName}' points to '{registeredPath}' instead of '{expectedFeed}' — fix: dotnet nuget update source {SdkLocator.FeedSourceName} --source \"{expectedFeed}\"");
                }
                else
                {
                    Ok("NuGet source", $"{SdkLocator.FeedSourceName} -> {registeredPath}");
                }
            }
        }

        // 4. macOS KosmicKrisp Vulkan runtime (catches missing files & Git LFS pointer stubs!)
        if (OperatingSystem.IsMacOS())
        {
            if (RuntimeInformation.OSArchitecture != Architecture.Arm64)
            {
                Fail("macOS Arch", "Apple silicon (arm64) is required; Intel Macs are unsupported");
            }
            else if (sdkRoot is not null && latestVer is not null)
            {
                var vkDir = Path.Combine(sdkRoot, "sdk", latestVer, "vulkan-runtime");
                var loader = Path.Combine(vkDir, "libvulkan.1.dylib");
                var driver = Path.Combine(vkDir, "libvulkan_kosmickrisp.dylib");
                var icd = Path.Combine(vkDir, "vulkan", "icd.d", "libkosmickrisp_icd.json");

                if (!File.Exists(loader) || !File.Exists(driver) || !File.Exists(icd))
                {
                    Fail("Vulkan (macOS)", $"incomplete runtime in {vkDir} — reinstall AmoyFeelsSDK");
                }
                else if (SdkLocator.IsGitLfsPointer(loader) || SdkLocator.IsGitLfsPointer(driver))
                {
                    Fail("Vulkan (macOS)", $"dylib in {vkDir} is a Git LFS pointer stub, not a real binary! Reinstall an LFS-backed SDK .pkg and clear ~/.nuget/packages/amoyfeels.vulkanmac/");
                }
                else
                {
                    Ok("Vulkan (macOS)", $"KosmicKrisp runtime verified ({vkDir})");
                }
            }
        }

        // 5. NativeAOT linker toolchain
        if (OperatingSystem.IsMacOS())
        {
            var (rcClang, clangOut, _) = SdkLocator.RunCapture("clang", ["--version"]);
            if (rcClang == 0)
                Ok("AOT toolchain", clangOut.Split('\n')[0].Trim());
            else
                Warn("AOT toolchain", "Xcode Command Line Tools not found (needed for 'amoyfeels ship'): xcode-select --install");
        }
        else if (OperatingSystem.IsLinux())
        {
            var (rcCc, ccOut, _) = SdkLocator.RunCapture("gcc", ["--version"]);
            if (rcCc != 0) (rcCc, ccOut, _) = SdkLocator.RunCapture("clang", ["--version"]);
            if (rcCc == 0)
                Ok("AOT toolchain", ccOut.Split('\n')[0].Trim());
            else
                Warn("AOT toolchain", "gcc/clang not found (needed for 'amoyfeels ship')");
        }
        else if (OperatingSystem.IsWindows())
        {
            var (rcWhere, whereOut, _) = SdkLocator.RunCapture("where", ["link.exe"]);
            if (rcWhere == 0)
                Ok("AOT toolchain", whereOut.Split('\n')[0].Trim());
            else
                Warn("AOT toolchain", "MSVC link.exe not on PATH (install Visual Studio Build Tools with C++ workload for 'amoyfeels ship')");
        }

        Console.WriteLine();
        if (failures > 0)
        {
            Console.WriteLine($"Doctor found {failures} failure(s) and {warnings} warning(s).");
            return 1;
        }
        Console.WriteLine(warnings > 0
            ? $"Doctor passed with {warnings} warning(s)."
            : "Doctor passed — ready to build and run AmoyFeels games.");
        return 0;
    }

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            var na = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var nb = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var cmp = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            return string.Equals(na, nb, cmp);
        }
        catch
        {
            return false;
        }
    }
}
