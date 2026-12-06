// NativeBrowse — open the OS-native "choose folder" dialog on the user's behalf
// and return the picked PATH. A web page cannot open native dialogs (browsers
// expose no such API), but the panel host is a local process — so it can.
// Cancelled dialogs return {ok:true, cancelled:true}; a missing picker binary
// returns a clear error and the web folder browser remains as the fallback.
//
// macOS: osascript `choose folder` -> Finder dialog, POSIX path on stdout.
// Windows: PowerShell + WinForms FolderBrowserDialog.
// Linux: zenity, falling back to kdialog (both optional).

using System.Diagnostics;

namespace AmoyFeels.Editor.Panel;

internal static class NativeBrowse
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    public static (string? Path, bool Cancelled, string? Error) Pick()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                return Run("osascript",
                    "-e", "POSIX path of (choose folder with prompt \"Add AmoyFeels project\")");
            if (OperatingSystem.IsWindows())
                return Run("powershell", "-NoProfile", "-Command",
                    "Add-Type -AssemblyName System.Windows.Forms; " +
                    "$d = New-Object System.Windows.Forms.FolderBrowserDialog; " +
                    "if ($d.ShowDialog() -eq 'OK') { $d.SelectedPath }");
            // Linux (and other unix): try zenity then kdialog; a cancelled dialog
            // must NOT fall through to the next tool (Error is null on cancel).
            var zenity = RunOrNull("zenity", "--file-selection", "--directory",
                "--title=Add AmoyFeels project");
            if (zenity.Error is null)
                return zenity;
            return Run("kdialog", "--getexistingdirectory", Environment.CurrentDirectory);
        }
        catch (Exception e)
        {
            return (null, false, e.Message);
        }
    }

    private static (string? Path, bool Cancelled, string? Error) Run(string file, params string[] args)
    {
        using var proc = Process.Start(new ProcessStartInfo(file, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        });
        if (proc is null)
            return (null, false, $"could not start {file}");
        if (!proc.WaitForExit((int)Timeout.TotalMilliseconds))
        {
            try { proc.Kill(true); } catch { }
            return (null, false, "dialog timed out");
        }
        var stdout = proc.StandardOutput.ReadToEnd().Trim();
        // osascript exits 1 with "User canceled." (-128) on cancel; zenity/kdialog
        // exit non-zero with empty stdout. Anything empty/non-zero => cancelled.
        if (proc.ExitCode != 0 || stdout.Length == 0)
            return (null, true, null);
        return (stdout.TrimEnd('/'), false, null);
    }

    private static (string? Path, bool Cancelled, string? Error) RunOrNull(string file, params string[] args)
    {
        try { return Run(file, args); }
        catch (Exception e) { return (null, false, e.Message); }
    }
}
