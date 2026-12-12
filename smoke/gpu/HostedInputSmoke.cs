// HostedInputSmoke — proves Game.Run attaches the real AppWindow to Game.Input.
// This intentionally uses a real window and renderer, not an injected-only hub.
#:project ../../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj

using System.Reflection;
using AmoyFeels;

try
{
    var exitCode = Game.Run<HostedInputProbeGame>([]);
    if (exitCode != 0) throw new Exception($"Game.Run returned {exitCode}");
    if (!HostedInputProbeGame.Updated) throw new Exception("The hosted Update never ran.");
    if (!HostedInputProbeGame.AttachedToWindow)
        throw new Exception("Game.Input.Hub is not attached to the real AppWindow.");
    Console.WriteLine("HostedInputSmoke OK (real AppWindow attachment)");
}
finally
{
    var configDir = SettingsStore.DefaultConfigDirectory(HostedInputProbeGame.Title);
    if (Directory.Exists(configDir)) Directory.Delete(configDir, recursive: true);
}

sealed class HostedInputProbeGame : Game
{
    public static readonly string Title = $"HostedInputSmoke-{Environment.ProcessId}";
    public static bool Updated;
    public static bool AttachedToWindow;

    public HostedInputProbeGame() : base(Title, 64, 64) { }

    protected override void Initialize() => Window.SetVisible(false);

    protected override void Update(TimeInfo time)
    {
        Updated = true;
        var windowField = typeof(InputHub).GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic);
        AttachedToWindow = windowField is not null && ReferenceEquals(windowField.GetValue(Input.Hub), Window);
        Window.RequestClose();
    }
}
