// The customer-facing entry point: one vocabulary for "can my game use this?".

namespace AmoyFeels.Permissions;

/// <summary>
/// Detects and requests OS permissions for a game.
/// <para>
/// <b>Customer checklist (macOS) — read before shipping:</b>
/// </para>
/// <list type="bullet">
/// <item>
/// <b>Info.plist usage keys are mandatory where TCC shows a prompt.</b>
/// Requesting Microphone or Camera without
/// <c>NSMicrophoneUsageDescription</c> / <c>NSCameraUsageDescription</c> in
/// Info.plist gets the process terminated by TCC at request time. Verify the
/// exact key names against current Apple docs for your target OS.
/// (Accessibility, Screen Recording and Input Monitoring take no usage key.)
/// </item>
/// <item>
/// <b>TCC identity follows code signing / bundle id.</b> Unsigned binaries get an
/// ad-hoc identity — moving or replacing the executable can silently reset every
/// grant. Ship signed (and notarised) builds so grants survive updates.
/// </item>
/// <item>
/// <b>Full Disk Access has no request API at all</b> (by design at Apple). It is
/// Settings-only (Privacy &amp; Security → Full Disk Access) and is therefore not a
/// <see cref="PermissionKind"/> — don't promise players an in-game prompt for it.
/// </item>
/// <item>
/// <b>UserFiles has no prompt by design:</b> use a folder picker (NSOpenPanel);
/// folders the player picks need no permission. See
/// <see cref="MacOsPermissionBackend"/> for the exact per-kind behaviour.
/// </item>
/// <item>
/// Prompt-fallback kinds (Microphone/Camera/Notifications requests in v1) open
/// the OS settings pane instead of the one-shot prompt; result
/// <see cref="PermissionRequestResult.PromptShown"/> is false there. Check
/// <see cref="PermissionRequestResult.SettingsDeepLink"/> and show your own
/// "enable it in Settings" UI.
/// </item>
/// </list>
/// </summary>
public sealed class PermissionService
{
    private readonly IPermissionBackend _backend;

    /// <summary>
    /// Creates the service. With <paramref name="backend"/> null, uses the
    /// platform default: <see cref="MacOsPermissionBackend"/> on macOS,
    /// <see cref="UnsupportedPermissionBackend"/> elsewhere.
    /// </summary>
    public PermissionService(IPermissionBackend? backend = null)
    {
        _backend = backend ?? CreatePlatformDefault();
    }

    /// <summary>The backend in use (tests inject fakes through the ctor).</summary>
    public IPermissionBackend Backend => _backend;

    /// <summary>Current status. Never shows UI.</summary>
    public PermissionStatus Query(PermissionKind kind) => _backend.Query(kind);

    /// <summary>Asks for the permission (may prompt, open Settings, or do nothing).</summary>
    public PermissionRequestResult Request(PermissionKind kind) => _backend.Request(kind);

    /// <summary>
    /// Opens the OS settings pane for the kind. Routes through
    /// <see cref="ISettingsOpener"/> when the backend implements it (so tests can
    /// intercept it and real OS settings never open from a smoke); otherwise a
    /// documented no-op.
    /// </summary>
    public void OpenSettings(PermissionKind kind)
    {
        if (_backend is ISettingsOpener opener)
            opener.OpenSettings(kind);
    }

    /// <summary>
    /// Whether this platform has any real handling for the kind.
    /// False for everything off-macOS today (the stub answers
    /// <see cref="PermissionStatus.Unavailable"/>), and false for
    /// <see cref="PermissionKind.RemovableVolumes"/> everywhere (entitlement
    /// matter, not a runtime permission). Use this to hide features in
    /// settings UI, not to gate gameplay — Query/Request are always safe to call.
    /// </summary>
    public static bool IsSupported(PermissionKind kind) =>
        OperatingSystem.IsMacOS() && kind != PermissionKind.RemovableVolumes;

    private static IPermissionBackend CreatePlatformDefault() =>
        OperatingSystem.IsMacOS() ? new MacOsPermissionBackend() : new UnsupportedPermissionBackend();
}
