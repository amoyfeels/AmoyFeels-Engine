# AmoyFeels SDK installers — platform-native packages

Builders for the SDK installers (what this is: a **developer kit** —
engine NuGet packages + `amoyfeels` CLI + **AmoyFeels Hub** + starter + offline docs.
Players install nothing; they run your game's hardened binary).

| Builder | Artifact | Runs on |
|---|---|---|
| `macos/build-pkg.sh` | `AmoyFeelsSDK-<version>.pkg` (signed + notarized when secrets present; includes `/Applications/AmoyFeels Hub.app`) | macOS (Apple Silicon) |
| `windows/build-msi.sh` | `AmoyFeelsSDK-<version>.msi` (WiX v4; per-user default, `ALLUSERS=1` machine-wide) | Windows only (WiX is Windows-only) — CI builds it |
| `linux/build-deb.sh` | `amoyfeels-sdk-<version>.deb` | Debian/Ubuntu (CI) |
| `linux/build-rpm.sh` | `amoyfeels-sdk-<version>.rpm` (fpm) | any with fpm (CI) |
| `linux/build-tar.sh` | `AmoyFeelsSDK-<version>.tar.gz` + `install.sh`/`uninstall.sh` | any (fallback) |

All builders invoke `stage-payload.sh` first — the single payload contract:

```text
<prefix>/{sdk/<version>/, feed/}
  sdk/<version>/   starter/         (standalone game skeleton, versions substituted)
                   cli/             (`amoyfeels` CLI; symlinked to /usr/local/bin/amoyfeels)
                   hub/             (`AmoyFeels.Editor.Panel` server + wwwroot/ panel-ui bundle)
                   vulkan-runtime/  (macOS only: KosmicKrisp dylibs + ICD JSON)
                   docs/            (offline site incl. llms.txt)
                   VERSION
  feed/            ALL installed versions' .nupkg files (27 packages per version), side by side

macOS also installs:
  /Applications/AmoyFeels Hub.app   (native Cocoa + WKWebView wrapper compiled from macos/hub/AmoyFeelsHub.swift)
```

**Install prefixes:** macOS `/usr/local/amoyfeels` · Windows `%LOCALAPPDATA%\AmoyFeels`
(per-user default) or `%ProgramFiles%\AmoyFeels` (`ALLUSERS=1`) · Linux `/opt/amoyfeels`.

**Rules every installer obeys:**
- installs are **additive** — a new version adds `sdk/<version>/` + its `.nupkg`s into
  `feed/` and never removes older versions;
- `feed/` is registered idempotently as NuGet source **`amoyfeels-local`** (added if
  missing, or updated in place if previously pointing at an older local dev path; user-scope
  on macOS/Linux, user-scope or machine-level `%ProgramData%\NuGet\Config` on Windows with
  `ALLUSERS=1`);
- on macOS, `build/pack-vulkan-runtime.sh` verifies real Mach-O Vulkan binaries (rejecting
  Git LFS pointer stubs — ensure `git lfs pull` or `lfs: true` in CI before building `.pkg`);
- uninstall is **per-version** and ends with source-cleanup instructions when the
  last version goes away (`dotnet nuget remove source amoyfeels-local`).

Full install story (incl. multiple-projects policy): `docs/guides/INSTALL.md`.
