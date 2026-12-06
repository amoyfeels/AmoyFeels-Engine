# RELEASING — AmoyFeels Engine

The repeatable, honest process for cutting an engine release. This runbook is
the release machine's checklist; `release.sh` and `collect-release.sh` automate
the mechanical parts. **Nothing here ever pushes to the remote — pushing is a
human decision.**

## 0. Preconditions

- Clean-ish tree on the release branch (`git status --porcelain` — untracked
  build outputs under `_publish _installer _nupkgs _release` are fine)
- Version decided (pre-1.0 policy: `0.x` — public API may still change;
  see `docs/customer/VERSIONING.md`)
- Today's release builds natively per OS (NativeAOT has no cross-OS
  compilation) — see step 4

## 1. Version + changelog

The version flows through **script arguments** (no central version file):
`pack.sh <version>`, the installer builders `<version>`, `release.sh <version>`.
The one place that must always be updated by hand:

1. Add a `## [<version>] — <date>` section to `CHANGELOG.md`
   (Keep-a-Changelog: `Added` / `Changed` / `Known limitations`)

## 2. Smoke gate (must be all green before tagging)

```sh
# pack-allowlist vs docs drift gate (the allowlist has missed packages twice)
./build/check-pack-list.sh
# all headless smokes — enumerate smoke/*.cs so the list cannot go stale
# (26 today; the two windowed smokes are excluded and run below)
for f in smoke/*.cs; do
  s=$(basename "$f" .cs)
  case "$s" in Render2DSmoke|RenderTriangleSmoke) continue ;; esac
  dotnet run "$f" || echo "FAIL $s"
done
# windowed render smokes (macOS: needs the Vulkan SDK / MoltenVK)
./build/with-vulkan.sh dotnet run smoke/Render2DSmoke.cs
./build/with-vulkan.sh dotnet run smoke/RenderTriangleSmoke.cs
# full selftest (behavior markers, 0 FAILs)
ANVIL_SELFTEST=1 ./build/with-vulkan.sh dotnet run --project src/AmoyFeels.DemoGame
# NativeAOT publish + native selftest (0 trim warnings)
dotnet publish src/AmoyFeels.DemoGame -c Release -r osx-arm64 -p:PublishAot=true -o /tmp/aot-check
```

Shortcut: `./build/release.sh <version> --smoke` runs the headless set.

> **Stale-build footgun (dotnet file-apps):** `dotnet run <file>.cs` caches its build
> per file name and does NOT track changes in the referenced project — after editing
> engine sources, a smoke can silently run an OLD engine build (seen: KosmicKrisp-only
> pixel failures that no reproducer could find — the code was already fixed, the smoke
> binary was not). If a smoke fails unexpectedly, `touch smoke/*.cs` (or that one file)
> and re-run before believing it.

## 3. Tag

```sh
./build/release.sh 0.1.0          # annotated local tag v0.1.0
./build/release.sh 0.1.0 --dry-run  # show what it would do
```

The tag message is the changelog section for that version. The script prints
the push command (`git push origin v0.1.0`) and **never runs it**.

## 4. Build artifacts (per OS, native only)

| Artifact | Command | Built on |
|---|---|---|
| NuGet packages (22) | `./build/pack.sh 0.1.0 _nupkgs` | any |
| Hardened game binary | `./build/publish-matrix.sh --rid <rid>` | per-OS (see matrix) |
| macOS `.app` bundle | `./build/make-app-bundle.sh <binary> <GameName> --out <dir>` | macOS |
| macOS SDK `.pkg` | `./installer/macos/build-pkg.sh 0.1.0 _installer` | macOS |
| Windows SDK `.msi` | `./installer/windows/build-msi.sh 0.1.0 _installer` | Windows (WiX) |
| Linux `.deb` | `./installer/linux/build-deb.sh 0.1.0 _installer` | Linux (or macOS with dpkg-deb) |
| Linux `.rpm` | `./installer/linux/build-rpm.sh 0.1.0 _installer` | Linux (fpm) |
| Portable tarball | `./installer/linux/build-tar.sh 0.1.0 _installer` | any |
| Third-party natives | CI `natives` job artifacts → `native/<rid>/` (see `native/README.md`) | per-RID |

Game binaries ship with the third-party NATIVE libraries copied beside them
(`publish-matrix.sh` does this automatically: repo `native/<rid>/` first, then
the NuGet `*.native` package runtimes — a safe superset; trim if size matters).
Upstream's native packages cover `osx-arm64`/`linux-x64`/`win-x64`; the arm64
gaps are built by the CI `natives` job (consume loop in `native/README.md`),
and smokes for missing natives skip-with-note instead of failing.

Release RID matrix (user-confirmed): `osx-arm64` · `win-x64` · `win-arm64` ·
`linux-x64` · `linux-arm64`. Cross-OS NativeAOT does not exist — the CI
workflow (`.github/workflows/engine-release.yml`) runs each natively.

## 5. Collect + checksum

```sh
./build/collect-release.sh 0.1.0
# → _release/0.1.0/ with every artifact + SHA256SUMS
```

Absent artifacts are skipped with a note (e.g. MSI on a Mac) — the release
checklist records which platform produced what.

## 6. Signing & notarization (honest semantics)

macOS app + pkg signing/notarization activates **only** when these environment
variables are present (never stored in the repo):

- `APPLE_SIGNING_IDENTITY` — "Developer ID Application: …" (app) /
  "Developer ID Installer: …" (pkg)
- `APPLE_ID` / `APPLE_TEAM_ID` — notarization via `notarytool`

Without them the artifacts are **UNSIGNED development builds**: they run
locally, but Gatekeeper blocks them on other Macs until signed+notarized.
Windows (Authenticode) and Linux (GPG) signing are not wired yet — say so on
the release page rather than pretending.

Anti-RE posture (what "hardened" means): NativeAOT = no IL to decompile;
stripped symbols; macOS hardened runtime; Windows `/GUARD:CF`; Linux full
RELRO/PIE. This raises the cost of reverse engineering substantially — it is
**hardening, not DRM**.

## 7. Publish (human step)

1. `git push origin <branch>` and `git push origin v<version>` (from step 3)
2. Create the GitHub release from the tag; attach `_release/<version>/`
   (the SHA256SUMS travels with it)
3. Upload the `.nupkgs` to the NuGet feed (or keep the SDK installers as the
   distribution channel — the installers carry the feed)
4. Verify from a clean machine: install the SDK package → copy starter →
   `dotnet run` (the customer journey in `docs/customer/INSTALL.md`)

## Known CI-only items (tracked, not forgotten)

- Windows `.msi` + Linux `.rpm` installer builds
- win-x64 / win-arm64 / linux-x64 / linux-arm64 game binaries and their smoke runs
- The release workflow ties these together on the runners
