// Honest stub backend: everything is Unavailable — never a false "Granted".
//
// This is the Windows/Linux v1 story — the seam is real, the backend is not. It exists so
// games can call PermissionService.Query/Request unconditionally and get HONEST answers on
// platforms where we have not wired a real check: it reports Unavailable (no runtime
// query/request path here) and NEVER claims a grant we did not verify. A silent "granted"
// would hide a real permission problem from players, so this backend deliberately cannot
// return Granted.
//
// Per-kind reason it is Unavailable (documented, per the ship honesty rule):
//   UserFiles          — no OS permission gate; a file dialog grants per-use folder access.
//   Microphone         — Windows: Settings > Privacy > Microphone toggle, but no lightweight
//                        reliable read API; Linux: XDG/PipeWire portal (not wired yet).
//   Camera             — same shape as Microphone (Windows privacy toggle / XDG portal).
//   ScreenRecording    — no TCC-style runtime gate on Windows/Linux; capture is not a
//                        per-app grant here, so there is nothing to query honestly.
//   Accessibility      — no macOS-style per-app TCC grant; Windows UI Automation has no
//                        equivalent preflight, Linux AT-SPI is not wired yet.
//   InputMonitoring    — no per-app global-input grant to query (raw input / evdev differ).
//   Notifications      — app-managed on Windows/Linux (no OS query surface to read).
//   RemovableVolumes   — policy/entitlement, not a runtime permission (same on macOS).
//
// Future backends implement the same interface and replace this one on their platform:
//   Windows: Settings-toggled MediaCapture (mic/camera) via the ConsentStore registry,
//            UAC/consent semantics for elevation-sensitive features, ms-settings: deep links.
//   Linux:   XDG desktop portals (org.freedesktop.portal.{ScreenCast,DeviceAccess}) — the
//            distro-agnostic path; PipeWire session handles follow.
// Until a real backend is VERIFIED on that OS, this honest stub stays the default there.

namespace AmoyFeels.Permissions;

/// <summary>
/// Backend for platforms with no verified permission integration yet (Windows/Linux v1).
/// Returns <see cref="PermissionStatus.Unavailable"/> for every kind — it never reports
/// <see cref="PermissionStatus.Granted"/> (see the per-kind reasons in the file header).
/// </summary>
public sealed class UnsupportedPermissionBackend : IPermissionBackend
{
    /// <inheritdoc />
    public PermissionStatus Query(PermissionKind kind) => PermissionStatus.Unavailable;

    /// <inheritdoc />
    public PermissionRequestResult Request(PermissionKind kind) =>
        new() { Status = PermissionStatus.Unavailable, PromptShown = false, SettingsDeepLink = null };
}
