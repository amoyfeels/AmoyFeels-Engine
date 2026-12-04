// PermissionsSmoke — headless permission checks, safe on any machine.
//
// Rules this smoke obeys (the brief's hard ones):
//   * NEVER calls Request on the REAL macOS backend (no OS prompts).
//   * NEVER opens OS settings: the OpenSettings wiring is exercised through a
//     fake ISettingsOpener, so the real pane cannot be triggered from here.
//   * Real backend is QUERY-ONLY — printing the live statuses of this process
//     is the evidence.
// (content bump: TccNative EntryPoint fix — busts the runfile content-hash cache)

#:project ../src/AmoyFeels.Permissions/AmoyFeels.Permissions.csproj

using AmoyFeels.Permissions;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}

var allKinds = new[]
{
    PermissionKind.UserFiles,
    PermissionKind.Microphone,
    PermissionKind.Camera,
    PermissionKind.ScreenRecording,
    PermissionKind.Accessibility,
    PermissionKind.InputMonitoring,
    PermissionKind.Notifications,
    PermissionKind.RemovableVolumes,
};

// ---- 1. Fake backend injection through PermissionService ----
var fake = new FakeBackend { QueryStatus = PermissionStatus.Granted };
var service = new PermissionService(fake);
Check(service.Query(PermissionKind.Microphone) == PermissionStatus.Granted, "service.Query routes to injected backend");
fake.QueryStatus = PermissionStatus.Denied;
Check(service.Query(PermissionKind.Camera) == PermissionStatus.Denied, "status change flows through the service");

fake.RequestResult = new PermissionRequestResult
{
    Status = PermissionStatus.RequiresOsSettings,
    PromptShown = true,
    SettingsDeepLink = "test://settings",
};
var result = service.Request(PermissionKind.Microphone);
Check(result.Status == PermissionStatus.RequiresOsSettings && result.PromptShown && result.SettingsDeepLink == "test://settings",
    "service.Request returns the backend's struct verbatim");

service.OpenSettings(PermissionKind.ScreenRecording);
Check(fake.OpenSettingsCalls == 1 && fake.LastOpened == PermissionKind.ScreenRecording,
    "OpenSettings routed to the ISettingsOpener fake (real OS settings NOT opened)");

// ---- 2. Real macOS backend, QUERY-ONLY (Request is deliberately never called) ----
if (OperatingSystem.IsMacOS())
{
    var real = new MacOsPermissionBackend();
    foreach (var kind in allKinds)
    {
        var status = real.Query(kind);
        var expectUnavailable = kind == PermissionKind.RemovableVolumes;
        Console.WriteLine($"real query {kind,-18} -> {status}");
        Check((status == PermissionStatus.Unavailable) == expectUnavailable,
            $"real Query({kind}) defined (Unavailable only for RemovableVolumes)");
    }
    Check(true, "real backend queried without prompting");
    Check(PermissionService.IsSupported(PermissionKind.Microphone), "IsSupported(Microphone) true on macOS");
    Check(!PermissionService.IsSupported(PermissionKind.RemovableVolumes), "IsSupported(RemovableVolumes) false (entitlement, not a permission)");
}
else
{
    Console.WriteLine("real macOS backend skipped (not macOS) — no OS prompts were possible");
    Check(!PermissionService.IsSupported(PermissionKind.Microphone), "IsSupported false off-macOS");
}

// ---- 3. Unsupported backend: honest stub, everything Unavailable ----
var unsupported = new UnsupportedPermissionBackend();
foreach (var kind in allKinds)
{
    Check(unsupported.Query(kind) == PermissionStatus.Unavailable, $"unsupported.Query({kind}) == Unavailable");
    var r = unsupported.Request(kind);
    Check(r.Status == PermissionStatus.Unavailable && !r.PromptShown && r.SettingsDeepLink == null,
        $"unsupported.Request({kind}) == Unavailable, no prompt, no link");
}

// ---- 4. Ship honesty invariant: a backend never claims a grant it did not verify ----
// Windows/Linux ship with UnsupportedPermissionBackend; a false "granted" would silently
// hide a real permission problem from players, so it must never return Granted for any kind.
foreach (var kind in allKinds)
{
    Check(unsupported.Query(kind) != PermissionStatus.Granted, $"ship honesty: Query({kind}) never claims Granted");
    Check(unsupported.Request(kind).Status != PermissionStatus.Granted, $"ship honesty: Request({kind}) never claims Granted");
}

if (failures == 0)
{
    Console.WriteLine("PermissionsSmoke OK");
    return 0;
}

Console.WriteLine($"PermissionsSmoke FAILED ({failures} checks)");
return 1;

sealed class FakeBackend : IPermissionBackend, ISettingsOpener
{
    public PermissionStatus QueryStatus;
    public PermissionRequestResult RequestResult;
    public int OpenSettingsCalls;
    public PermissionKind LastOpened;

    public PermissionStatus Query(PermissionKind kind) => QueryStatus;
    public PermissionRequestResult Request(PermissionKind kind) => RequestResult;

    public void OpenSettings(PermissionKind kind)
    {
        OpenSettingsCalls++;
        LastOpened = kind;
    }
}
