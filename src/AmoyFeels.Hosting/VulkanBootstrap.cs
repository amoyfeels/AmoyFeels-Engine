using System.Runtime.InteropServices;

namespace AmoyFeels;

/// <summary>
/// Makes <c>dotnet run</c> work out of the box. Before the window exists, this finds
/// the KosmicKrisp Vulkan runtime the game ships (or the machine provides), points
/// the Vulkan loader at its ICD manifest, and preloads the loader dylib by absolute
/// path — so GLFW's plain <c>dlopen("libvulkan.1.dylib")</c> resolves from the
/// already-loaded image instead of the loader path (which a package-based game has
/// no way to set from inside the process).
/// </summary>
/// <remarks>
/// Search order (first hit wins), mirroring <c>build/vk-driver.sh</c>:
/// <list type="number">
/// <item><c>AMOYFEELS_VK_DRIVER</c> — an explicit ICD manifest path, or
/// <c>system</c> to opt out entirely (user override always wins);</item>
/// <item>beside the game (<c>vulkan/icd.d/</c> flattened into the output root,
/// the <c>dotnet publish</c> layout);</item>
/// <item><c>runtimes/osx-arm64/native/vulkan/icd.d/</c> (the <c>dotnet run</c>
/// layout of the <c>AmoyFeels.VulkanMac</c> package);</item>
/// <item>scoped installs: <c>~/Tools/kosmickrisp</c>, <c>~/VulkanSDK/*</c>;</item>
/// <item>a repository checkout (walks up to <c>native/vulkan-osx-arm64/</c>).</item>
/// </list>
/// If <c>VK_DRIVER_FILES</c> / <c>VK_ICD_FILENAMES</c> is already set the process
/// is left untouched. On Windows and Linux the platform ships native Vulkan and
/// this is a no-op. If no runtime is found the game still runs (a system-wide
/// loader may satisfy GLFW) — a warning names the fix. Internal on purpose: the
/// boot is engine plumbing, not customer vocabulary.
/// </remarks>
internal static class VulkanBootstrap
{
    private const string IcdName = "libkosmickrisp_icd.json";
    private static bool s_done;

    /// <summary>Locates and preloads the Vulkan runtime once. Safe to call again.</summary>
    internal static void EnsureLoaded()
    {
        if (s_done) return;
        s_done = true;

        if (!OperatingSystem.IsMacOS())
            return;

        var overrideMode = Environment.GetEnvironmentVariable("AMOYFEELS_VK_DRIVER");
        if (string.Equals(overrideMode, "system", StringComparison.OrdinalIgnoreCase))
            return;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VK_DRIVER_FILES"))
            || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VK_ICD_FILENAMES")))
            return;

        string? icd = null;
        if (!string.IsNullOrEmpty(overrideMode))
        {
            if (File.Exists(overrideMode))
                icd = overrideMode;
        }
        else
        {
            icd = FindIcdManifest();
        }

        if (icd is null)
        {
            var warn =
                "Vulkan runtime not found — rendering will likely fail. Install the LunarG Vulkan SDK "
                + "(vulkan.lunarg.com) or reference AmoyFeels.VulkanMac; AMOYFEELS_VK_DRIVER=<icd.json> "
                + "overrides, 'system' opts out. See ARCHITECTURE.md 'Vulkan on macOS'.";
            Log.Warn(warn);
            Console.Error.WriteLine("amoyfeels: warn: " + warn);   // boot warnings must be visible
            return;
        }

        // The loader reads these with native getenv() — so they must land in the REAL
        // process environ. .NET's Environment.SetEnvironmentVariable only reaches
        // child processes (proven: libc getenv stays empty), so call libc's setenv.
        // (DYLD_* is different again: dyld snapshots its search paths at launch —
        // which is exactly why the loader dylib is PRELOADED below instead.)
        NativeEnv.Set("VK_DRIVER_FILES", icd);
        NativeEnv.Set("VK_ICD_FILENAMES", icd);   // legacy alias, harmless

        var libDir = FindLibDir(icd);
        if (libDir is null) return;

        // Preload the loader by absolute path: dyld then satisfies GLFW's later
        // dlopen("libvulkan.1.dylib") from the loaded-image cache (leaf-name match).
        foreach (var name in new[] { "libvulkan.1.dylib", "libvulkan.dylib" })
        {
            var loader = Path.Combine(libDir, name);
            if (!File.Exists(loader)) continue;
            NativeLibrary.TryLoad(loader, out _);
            break;
        }
    }

    private static string? FindIcdManifest()
    {
        var baseDir = AppContext.BaseDirectory;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string?>
        {
            // publish layout: the nupkg's runtimes/osx-arm64/native/ flattens to the output root
            Path.Combine(baseDir, "vulkan", "icd.d", IcdName),
            // dotnet run layout: the package's natives stay under runtimes/<rid>/native/
            Path.Combine(baseDir, "runtimes", "osx-arm64", "native", "vulkan", "icd.d", IcdName),
            // scoped installs (the vk-driver.sh probe set)
            Path.Combine(home, "Tools", "kosmickrisp", "macOS", "share", "vulkan", "icd.d", IcdName),
        };
        foreach (var sdk in Directory.Exists(Path.Combine(home, "VulkanSDK"))
                     ? Directory.GetDirectories(Path.Combine(home, "VulkanSDK"))
                     : [])
        {
            candidates.Add(Path.Combine(sdk, "macOS", "share", "vulkan", "icd.d", IcdName));
        }

        foreach (var c in candidates)
        {
            if (c is not null && File.Exists(c)) return c;
        }

        // a repository checkout: walk up to native/vulkan-osx-arm64/
        var dir = baseDir;
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            var probe = Path.Combine(dir, "native", "vulkan-osx-arm64", "vulkan", "icd.d", IcdName);
            if (File.Exists(probe)) return probe;
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        }

        return null;
    }

    /// <summary>The dylibs sit where vk-driver.sh looks: two levels above the ICD
    /// (bundled/flattened layouts) or in <c>../lib</c> three up (LunarG SDK).</summary>
    private static string? FindLibDir(string icd)
    {
        var icdDir = Path.GetDirectoryName(icd)!;
        foreach (var probe in new[]
                 {
                     Path.Combine(icdDir, "..", ".."),
                     Path.Combine(icdDir, "..", "..", "..", "lib"),
                 })
        {
            var dir = Path.GetFullPath(probe);
            if (File.Exists(Path.Combine(dir, "libvulkan.1.dylib"))
                || File.Exists(Path.Combine(dir, "libvulkan_kosmickrisp.dylib")))
                return dir;
        }

        return null;
    }
}


/// <summary>
/// Writes into the REAL process environment (the C <c>environ</c> that native
/// libraries read with <c>getenv</c>). .NET's own
/// <see cref="Environment.SetEnvironmentVariable(string, string?)"/> only updates
/// the managed table — native code never sees it (verified against libc's
/// <c>getenv</c>), which silently broke the Vulkan loader's driver search.
/// </summary>
internal static class NativeEnv
{
    /// <summary>Sets a process environment variable where native code can see it.</summary>
    internal static void Set(string name, string value)
    {
        Environment.SetEnvironmentVariable(name, value);   // managed table + children
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            Setenv(name, value, 1);                          // the real environ
    }

    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int Setenv(string name, string value, int overwrite);
}
