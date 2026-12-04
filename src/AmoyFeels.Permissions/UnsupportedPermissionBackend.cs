// Honest stub backend: everything is Unavailable.
//
// This is the Windows/Linux v1 story — the seam is real, the backend is not.
// Future backends implement the same interface:
//   Windows: Settings-toggled MediaCapture (mic/camera), UAC/consent semantics
//            for elevation-sensitive features, Settings deep links via ms-settings:
//   Linux:   XDG desktop portals (org.freedesktop.portal.{ScreenCast,DeviceAccess})
//            — the distro-agnostic path; PipeWire session handles follow.
// Until then games can call PermissionService.Query/Request unconditionally and
// get honest Unavailable answers on those platforms.

namespace AmoyFeels.Permissions;

/// <summary>Backend for platforms with no permission integration yet (Windows/Linux v1).</summary>
public sealed class UnsupportedPermissionBackend : IPermissionBackend
{
    /// <inheritdoc />
    public PermissionStatus Query(PermissionKind kind) => PermissionStatus.Unavailable;

    /// <inheritdoc />
    public PermissionRequestResult Request(PermissionKind kind) =>
        new() { Status = PermissionStatus.Unavailable, PromptShown = false, SettingsDeepLink = null };
}
