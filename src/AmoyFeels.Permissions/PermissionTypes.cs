// Permission kinds, statuses and the backend seam for AmoyFeels.Permissions.
//
// The seam exists so every OS reports through one vocabulary: macOS TCC is the
// first-class backend; Windows/Linux ship the honest stub today and grow real
// backends (Windows Settings-toggled MediaCapture + UAC semantics, Linux XDG
// desktop portals) behind the same interface.

namespace AmoyFeels.Permissions;

/// <summary>What a game wants to use.</summary>
public enum PermissionKind
{
    /// <summary>Saving/loading in user-chosen folders (saves, screenshots, mods).</summary>
    UserFiles,

    /// <summary>Voice input (in-game voice, mic-driven features).</summary>
    Microphone,

    /// <summary>Camera input.</summary>
    Camera,

    /// <summary>Capturing the screen (recording/streaming features).</summary>
    ScreenRecording,

    /// <summary>Accessibility API access (global input control, automation).</summary>
    Accessibility,

    /// <summary>Input monitoring (listening to input outside the app's own windows).</summary>
    InputMonitoring,

    /// <summary>Desktop notifications.</summary>
    Notifications,

    /// <summary>Reading removable volumes (USB drives, memory cards).</summary>
    RemovableVolumes,
}

/// <summary>Where a permission stands right now.</summary>
public enum PermissionStatus
{
    /// <summary>The app may use the feature.</summary>
    Granted,

    /// <summary>The user (or OS policy) refused. Only fixable in OS settings.</summary>
    Denied,

    /// <summary>
    /// The OS has no decision yet — OR the platform cannot distinguish
    /// "never asked" from "denied" for this kind (see the backend docs).
    /// Treat "not Granted" as "show the player your help UI".
    /// </summary>
    NotDetermined,

    /// <summary>This kind has no runtime query/request path on this platform.</summary>
    Unavailable,

    /// <summary>Only fixable by the user in the OS settings pane.</summary>
    RequiresOsSettings,
}

/// <summary>Outcome of a <see cref="IPermissionBackend.Request"/> call.</summary>
public struct PermissionRequestResult
{
    /// <summary>Resulting status (may equal the pre-request status).</summary>
    public PermissionStatus Status;

    /// <summary>
    /// Best-effort "the OS prompt may have been shown": true when the request
    /// invoked a prompt-capable API AND the permission was previously
    /// NotDetermined. Settings-fallback paths always report false.
    /// </summary>
    public bool PromptShown;

    /// <summary>
    /// Settings deep link, set when <see cref="Status"/> is
    /// <see cref="PermissionStatus.RequiresOsSettings"/> or when the request
    /// opened the OS settings pane.
    /// </summary>
    public string? SettingsDeepLink;
}

/// <summary>OS-specific implementation of permission query/request.</summary>
public interface IPermissionBackend
{
    /// <summary>Current status. Must never show UI.</summary>
    PermissionStatus Query(PermissionKind kind);

    /// <summary>
    /// Ask for the permission. May show a one-shot OS prompt, open OS settings,
    /// or do nothing — the result says which.
    /// </summary>
    PermissionRequestResult Request(PermissionKind kind);
}

/// <summary>
/// Optional capability: a backend that knows how to open its OS settings pane.
/// <see cref="PermissionService.OpenSettings"/> routes to this when the backend
/// implements it (so tests can intercept the call), and does nothing otherwise.
/// </summary>
public interface ISettingsOpener
{
    /// <summary>Opens the OS settings pane for <paramref name="kind"/> (user-facing).</summary>
    void OpenSettings(PermissionKind kind);
}
