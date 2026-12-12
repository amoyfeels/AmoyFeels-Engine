using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace AmoyFeels.Editor.Cli;

internal static class HubCommand
{
    public static int Run(string[] args)
    {
        int? requestedPort = null;
        var forceBrowser = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], out var p):
                    requestedPort = p;
                    i++;
                    break;
                case "--browser":
                    forceBrowser = true;
                    break;
                case "-h" or "--help":
                    Console.WriteLine("Usage: amoyfeels hub [--port <port>] [--browser]");
                    return 0;
                default:
                    Console.Error.WriteLine($"amoyfeels hub: unknown option '{args[i]}'");
                    return 2;
            }
        }

        // On macOS, launch the native /Applications/AmoyFeels Hub.app when installed
        // unless the user explicitly requested --browser or a custom --port.
        if (OperatingSystem.IsMacOS() && !forceBrowser && requestedPort is null)
        {
            const string appBundle = "/Applications/AmoyFeels Hub.app";
            if (Directory.Exists(appBundle))
            {
                Console.WriteLine($"Launching {appBundle}...");
                return SdkLocator.RunPassthrough("open", [appBundle]);
            }
        }

        var hubBinary = FindHubServerBinary();
        if (hubBinary is null)
        {
            Console.Error.WriteLine("amoyfeels hub: could not find AmoyFeels.Editor.Panel binary.");
            Console.Error.WriteLine("Install AmoyFeelsSDK (sdk/<version>/hub/) or run from an AmoyFeels-Engine checkout.");
            return 1;
        }

        var port = requestedPort ?? FindFreePort(5177);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var url = $"http://{IPAddress.Loopback}:{port}/?token={token}";

        var psi = new ProcessStartInfo
        {
            FileName = hubBinary.Value.FileName,
            WorkingDirectory = hubBinary.Value.WorkDir,
            UseShellExecute = false,
        };
        foreach (var a in hubBinary.Value.PrefixArgs) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--port");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("--token");
        psi.ArgumentList.Add(token);

        using var server = Process.Start(psi);
        if (server is null)
        {
            Console.Error.WriteLine("amoyfeels hub: failed to start Hub server.");
            return 1;
        }

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            try { if (!server.HasExited) server.Kill(entireProcessTree: true); } catch { }
        };

        if (WaitForHealth(port, token, TimeSpan.FromSeconds(10)))
        {
            Console.WriteLine($"Opening AmoyFeels Hub at http://{IPAddress.Loopback}:{port}");
            OpenUrl(url);
        }
        else
        {
            Console.Error.WriteLine($"amoyfeels hub: server started but /api/health did not respond on port {port}.");
        }

        server.WaitForExit();
        return server.ExitCode;
    }

    private static (string FileName, string[] PrefixArgs, string WorkDir)? FindHubServerBinary()
    {
        var sdkRoot = SdkLocator.FindSdkRoot();
        var latest = SdkLocator.LatestVersion(sdkRoot);
        if (sdkRoot is not null && latest is not null)
        {
            var hubDir = Path.Combine(sdkRoot, "sdk", latest, "hub");
            var exeName = OperatingSystem.IsWindows() ? "AmoyFeels.Editor.Panel.exe" : "AmoyFeels.Editor.Panel";
            var exe = Path.Combine(hubDir, exeName);
            if (File.Exists(exe))
                return (exe, [], hubDir);
            var dll = Path.Combine(hubDir, "AmoyFeels.Editor.Panel.dll");
            if (File.Exists(dll))
                return ("dotnet", [dll], hubDir);
        }

        // Dev checkout fallback: climb from CWD to tools/AmoyFeels.Editor.Panel
        var dir = new DirectoryInfo(Environment.CurrentDirectory);
        for (var i = 0; dir is not null && i < 6; i++, dir = dir.Parent)
        {
            var csproj = Path.Combine(dir.FullName, "tools", "AmoyFeels.Editor.Panel", "AmoyFeels.Editor.Panel.csproj");
            if (File.Exists(csproj))
                return ("dotnet", ["run", "--project", csproj, "--"], dir.FullName);
        }
        return null;
    }

    private static int FindFreePort(int preferred)
    {
        try
        {
            using var l = new TcpListener(IPAddress.Loopback, preferred);
            l.Start();
            l.Stop();
            return preferred;
        }
        catch
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }

    private static bool WaitForHealth(int port, string token, TimeSpan timeout)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://{IPAddress.Loopback}:{port}/api/health");
                req.Headers.Add("Authorization", $"Bearer {token}");
                using var resp = http.Send(req);
                if (resp.IsSuccessStatusCode) return true;
            }
            catch { }
            Thread.Sleep(150);
        }
        return false;
    }

    private static void OpenUrl(string url)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                Process.Start("open", url);
            else if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else
                Process.Start("xdg-open", url);
        }
        catch (Exception e)
        {
            Console.WriteLine($"Open this URL in your browser: {url} ({e.Message})");
        }
    }
}
