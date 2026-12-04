# AmoyFeels SDK installers — platform-native packages

Builders for the customer-facing SDK installers (what this is: a **developer kit** —
engine packages + starter + docs. Players install nothing; they run the game's
hardened binary).

| Builder | Artifact | Runs on |
|---|---|---|
| `macos/build-pkg.sh` | `AmoyFeelsSDK-<version>.pkg` (signed + notarized when secrets present) | macOS |
| `windows/build-msi.sh` | `AmoyFeelsSDK-<version>.msi` (WiX v4; per-user default, `ALLUSERS=1` machine-wide) | Windows only (WiX is Windows-only) — CI builds it |
| `linux/build-deb.sh` | `amoyfeels-sdk-<version>.deb` | Debian/Ubuntu (CI) |
| `linux/build-rpm.sh` | `amoyfeels-sdk-<version>.rpm` (fpm) | any with fpm (CI) |
| `linux/build-tar.sh` | `AmoyFeelsSDK-<version>.tar.gz` + `install.sh`/`uninstall.sh` | any (fallback) |

All of them call `stage-payload.sh` first — the single payload contract:

```
<prefix>/{sdk/<version>/, feed/}
  sdk/<version>/   starter/ (game skeleton, versions substituted)
                   docs/    (offline site incl. llms.txt)
                   VERSION
  feed/            ALL installed versions' .nupkg files, side by side
```

**Install prefixes:** macOS `/usr/local/amoyfeels` · Windows `%LOCALAPPDATA%\AmoyFeels`
(per-user default) or `%ProgramFiles%\AmoyFeels` (`ALLUSERS=1`) · Linux `/opt/amoyfeels`.

**Rules every installer obeys:**
- installs are **additive** — a new version adds `sdk/<version>/` + its `.nupkg`s into
  `feed/` and never removes older versions;
- `feed/` is registered **once** as NuGet source **`amoyfeels-local`** (idempotent —
  checked before adding; user-scope by default, machine-level `%ProgramData%\NuGet\Config`
  on Windows with `ALLUSERS=1`; NuGet has no machine-wide config on macOS/Linux —
  per-user registration + documented command for other users);
- uninstall is **per-version** and ends with source-cleanup instructions when the
  last version goes away (`dotnet nuget remove source amoyfeels-local`).

Full customer story (incl. multiple-projects policy): `docs/customer/INSTALL.md`.
