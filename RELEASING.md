# RELEASING — AmoyFeels Engine

The repeatable, honest process for cutting an engine release. This runbook is
the release machine's checklist; `release.sh` and `collect-release.sh` automate
the mechanical parts. **Nothing here ever pushes to the remote — pushing is a
human decision.**

## 0. Preconditions

- Clean-ish tree on the release branch (`git status --porcelain` — untracked
  build outputs under `engine/_publish _installer _nupkgs _release` are fine)
- Version decided (pre-1.0 policy: `0.x` — public API may still change;
  see `docs/customer/VERSIONING.md`)
- Today's release builds natively per OS (NativeAOT has no cross-OS
  compilation) — see step 4

## 1. Version + changelog

The version flows through **script arguments** (no central version file):
`pack.sh <version>`, the installer builders `<version>`, `release.sh <version>`.
The one place that must always be updated by hand:

1. Add a `## [<version>] — <date>` section to `engine/CHANGELOG.md`
   (Keep-a-Changelog: `Added` / `Changed` / `Known limitations`)

## 2. Smoke gate (must be all green before tagging)

```sh
# the 23 headless smokes
for s in CoreEcsSmoke AssetsPhysicsSmoke PacksSmoke NetSmoke InputSmoke \
         TextStorySmoke AudioSmoke MusicSmoke SaveSmoke UISmoke TimeSmoke \
         CrashLogSmoke PermissionsSmoke TilemapSmoke AnimateSmoke TweenSmoke \
         FeelSmoke MaterialSmoke SettingsSmoke JobsSmoke PathfindingSmoke \
         GameLinkSmoke PanelSmoke; do
  dotnet run engine/smoke/$s.cs || echo "FAIL $s"
done
# windowed render smoke (macOS: needs the Vulkan SDK / MoltenVK)
./with-vulkan.sh dotnet run engine/smoke/Render2DSmoke.cs
# full selftest (behavior markers, 0 FAILs)
ANVIL_SELFTEST=1 ./with-vulkan.sh dotnet run --project engine/src/AmoyFeels.DemoGame
# NativeAOT publish + native selftest (0 trim warnings)
dotnet publish engine/src/AmoyFeels.DemoGame -c Release -r osx-arm64 -p:PublishAot=true -o /tmp/aot-check
```

Shortcut: `./engine/build/release.sh <version> --smoke` runs the headless set.

## 3. Tag

```sh
./engine/build/release.sh 0.1.0          # annotated local tag v0.1.0
./engine/build/release.sh 0.1.0 --dry-run  # show what it would do
```

The tag message is the changelog section for that version. The script prints
the push command (`git push origin v0.1.0`) and **never runs it**.

## 4. Build artifacts (per OS, native only)

| Artifact | Command | Built on |
|---|---|---|
| NuGet packages (22) | `./engine/build/pack.sh 0.1.0 engine/_nupkgs` | any |
| Hardened game binary | `./engine/build/publish-matrix.sh --rid <rid>` | per-OS (see matrix) |
| macOS `.app` bundle | `./engine/build/make-app-bundle.sh <binary> <GameName> --out <dir>` | macOS |
| macOS SDK `.pkg` | `./engine/installer/macos/build-pkg.sh 0.1.0 engine/_installer` | macOS |
| Windows SDK `.msi` | `./engine/installer/windows/build-msi.sh 0.1.0 engine/_installer` | Windows (WiX) |
| Linux `.deb` | `./engine/installer/linux/build-deb.sh 0.1.0 engine/_installer` | Linux (or macOS with dpkg-deb) |
| Linux `.rpm` | `./engine/installer/linux/build-rpm.sh 0.1.0 engine/_installer` | Linux (fpm) |
| Portable tarball | `./engine/installer/linux/build-tar.sh 0.1.0 engine/_installer` | any |

Release RID matrix (user-confirmed): `osx-arm64` · `win-x64` · `win-arm64` ·
`linux-x64` · `linux-arm64`. Cross-OS NativeAOT does not exist — the CI
workflow (`.github/workflows/engine-release.yml`) runs each natively.

## 5. Collect + checksum

```sh
./engine/build/collect-release.sh 0.1.0
# → engine/_release/0.1.0/ with every artifact + SHA256SUMS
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
2. Create the GitHub release from the tag; attach `engine/_release/<version>/`
   (the SHA256SUMS travels with it)
3. Upload the `.nupkgs` to the NuGet feed (or keep the SDK installers as the
   distribution channel — the installers carry the feed)
4. Verify from a clean machine: install the SDK package → copy starter →
   `dotnet run` (the customer journey in `docs/customer/INSTALL.md`)

## Known CI-only items (tracked, not forgotten)

- Windows `.msi` + Linux `.rpm` installer builds
- win-x64 / win-arm64 / linux-x64 / linux-arm64 game binaries and their smoke runs
- The release workflow ties these together on the runners
