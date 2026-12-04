// macOS permission backend — real TCC detection/requests where the OS offers a
// C API, honest Settings-fallback where it does not. Which path each kind takes
// is documented per member below and summarised in PermissionService.

using static AmoyFeels.Permissions.TccNative;

namespace AmoyFeels.Permissions;

/// <summary>
/// First-class macOS backend (TCC).
/// <para>
/// Query semantics note: for kinds backed by a *preflight* C API (Accessibility,
/// ScreenRecording, InputMonitoring) the OS reports only granted / not-granted —
/// "never asked" and "denied" look identical. Not-granted therefore reports
/// <see cref="PermissionStatus.NotDetermined"/> ("no grant yet, state unknown"),
/// which is what games need: show your help UI for anything that is not
/// <see cref="PermissionStatus.Granted"/>. Microphone and Camera query exactly.
/// </para>
/// </summary>
public sealed class MacOsPermissionBackend : IPermissionBackend, ISettingsOpener
{
    // Settings deep links (System Settings anchors). These anchors are
    // community-documented, not public API — verify on your target OS version.
    private const string SecurityPrivacy = "x-apple.systempreferences:com.apple.preference.security?";
    private const string LinkAccessibility = SecurityPrivacy + "Privacy_Accessibility";
    private const string LinkScreenCapture = SecurityPrivacy + "Privacy_ScreenCapture";
    private const string LinkListenEvent = SecurityPrivacy + "Privacy_ListenEvent";
    private const string LinkMicrophone = SecurityPrivacy + "Privacy_Microphone";
    private const string LinkCamera = SecurityPrivacy + "Privacy_Camera";
    private const string LinkFilesAndFolders = SecurityPrivacy + "Privacy_FilesAndFolders";
    private const string LinkNotifications = "x-apple.systempreferences:com.apple.preference.notifications";

    /// <summary>Throws on non-macOS — construct <see cref="UnsupportedPermissionBackend"/> there.</summary>
    public MacOsPermissionBackend()
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("MacOsPermissionBackend requires macOS; use UnsupportedPermissionBackend elsewhere.");
    }

    /// <inheritdoc />
    public PermissionStatus Query(PermissionKind kind) => kind switch
    {
        // AXIsProcessTrusted: no prompt, exact "is trusted" answer.
        PermissionKind.Accessibility => AXIsProcessTrusted() != 0 ? PermissionStatus.Granted : PermissionStatus.NotDetermined,

        // Preflight APIs: granted / not-granted only (see class remarks).
        PermissionKind.ScreenRecording => CGPreflightScreenCaptureAccess() != 0 ? PermissionStatus.Granted : PermissionStatus.NotDetermined,
        PermissionKind.InputMonitoring => CGPreflightListenEventAccess() != 0 ? PermissionStatus.Granted : PermissionStatus.NotDetermined,

        // AVFoundation authorization status: exact (0 not determined, 1 restricted,
        // 2 denied, 3 authorized). Restricted maps to Denied: for a game there is no
        // user-facing difference (both need OS settings/MDM to change).
        PermissionKind.Microphone => QueryAv(AVMediaTypeAudio),
        PermissionKind.Camera => QueryAv(AVMediaTypeVideo),

        // No synchronous query API (UNUserNotificationCenter is async/block-based).
        PermissionKind.Notifications => PermissionStatus.NotDetermined,

        // No TCC query for arbitrary folders — the engine-side pattern is a folder
        // picker (NSOpenPanel): picker-granted folders need no prompt at all.
        PermissionKind.UserFiles => PermissionStatus.NotDetermined,

        // Sandbox entitlement matter, not a runtime permission.
        PermissionKind.RemovableVolumes => PermissionStatus.Unavailable,
        _ => PermissionStatus.Unavailable,
    };

    /// <inheritdoc />
    public PermissionRequestResult Request(PermissionKind kind)
    {
        var previous = Query(kind);

        // Already granted: request is a no-op everywhere (never show UI for free).
        if (previous == PermissionStatus.Granted)
            return new PermissionRequestResult { Status = PermissionStatus.Granted, PromptShown = false };

        switch (kind)
        {
            // REAL prompt path: AXIsProcessTrustedWithOptions with {"prompt": true}
            // shows the system dialog the first time; later calls just answer.
            case PermissionKind.Accessibility:
            {
                var options = CreateAxCredentialPromptOptions();
                var trusted = options != 0 && AXIsProcessTrustedWithOptions(options) != 0;
                if (options != 0)
                    CFRelease(options);
                return trusted
                    ? Ok(previous)
                    : NeedSettings(previous, LinkAccessibility);
            }

            // REAL prompt path: CGRequest* shows the one-shot TCC dialog.
            case PermissionKind.ScreenRecording:
                return CGRequestScreenCaptureAccess() != 0 ? Ok(previous) : NeedSettings(previous, LinkScreenCapture);
            case PermissionKind.InputMonitoring:
                return CGRequestListenEventAccess() != 0 ? Ok(previous) : NeedSettings(previous, LinkListenEvent);

            // SETTINGS-FALLBACK (v1): the real one-shot prompt
            // (requestAccessForMediaType:completionHandler:) needs objc block
            // bridging; we open the right pane instead. PromptShown=false by
            // construction. Future: block bridging → real prompt.
            case PermissionKind.Microphone:
                OpenUrl(LinkMicrophone);
                return NeedSettings(PermissionStatus.RequiresOsSettings, LinkMicrophone, prompted: false);
            case PermissionKind.Camera:
                OpenUrl(LinkCamera);
                return NeedSettings(PermissionStatus.RequiresOsSettings, LinkCamera, prompted: false);

            // SETTINGS-FALLBACK (v1): same block-bridging limitation.
            case PermissionKind.Notifications:
                OpenUrl(LinkNotifications);
                return NeedSettings(PermissionStatus.RequiresOsSettings, LinkNotifications, prompted: false);

            // No request API for arbitrary folders. Return the guidance link but do
            // NOT open Settings: the engine-side pattern is a folder picker, and
            // picker-granted folders need no prompt. Keep honest: status stays
            // NotDetermined (the OS has no decision to report).
            case PermissionKind.UserFiles:
                return new PermissionRequestResult
                {
                    Status = PermissionStatus.NotDetermined,
                    PromptShown = false,
                    SettingsDeepLink = LinkFilesAndFolders,
                };

            default:
                return new PermissionRequestResult { Status = PermissionStatus.Unavailable };
        }
    }

    /// <summary>Opens the Privacy settings pane for the kind (no-op without a pane).</summary>
    public void OpenSettings(PermissionKind kind)
    {
        var link = LinkFor(kind);
        if (link != null)
            OpenUrl(link);
    }

    /// <summary>The settings pane for a kind, or null when there is none.</summary>
    public static string? LinkFor(PermissionKind kind) => kind switch
    {
        PermissionKind.Accessibility => LinkAccessibility,
        PermissionKind.ScreenRecording => LinkScreenCapture,
        PermissionKind.InputMonitoring => LinkListenEvent,
        PermissionKind.Microphone => LinkMicrophone,
        PermissionKind.Camera => LinkCamera,
        PermissionKind.UserFiles => LinkFilesAndFolders,
        PermissionKind.Notifications => LinkNotifications,
        _ => null,
    };

    private static PermissionStatus QueryAv(nint mediaType)
    {
        var status = QueryAvAuthorization(mediaType);
        return status switch
        {
            3 => PermissionStatus.Granted,
            2 => PermissionStatus.Denied,
            1 => PermissionStatus.Denied, // restricted: no user-facing difference
            _ => PermissionStatus.NotDetermined, // 0, or -1 when unavailable
        };
    }

    /// <summary>Grant achieved through a prompt-capable call.</summary>
    private static PermissionRequestResult Ok(PermissionStatus previous) => new()
    {
        Status = PermissionStatus.Granted,
        PromptShown = previous == PermissionStatus.NotDetermined,
    };

    /// <summary>Not granted: the user must act in OS settings.</summary>
    private static PermissionRequestResult NeedSettings(PermissionStatus previous, string link, bool prompted = true) => new()
    {
        Status = PermissionStatus.RequiresOsSettings,
        PromptShown = prompted && previous == PermissionStatus.NotDetermined,
        SettingsDeepLink = link,
    };
}
