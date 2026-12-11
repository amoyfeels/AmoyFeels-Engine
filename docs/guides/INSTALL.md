# Install & Ship — AmoyFeels Engine

How to get the engine, build a game with it, and ship **hardened release builds**.
Target matrix (what we build and verify):

| Target | RID | Status |
|---|---|---|
| macOS **Apple silicon only** | `osx-arm64` | ✅ Proven locally (M5) + CI |
| Windows x64 | `win-x64` | CI-built (verification runs pending) |
| Windows arm64 | `win-arm64` | CI-built (`windows-11-arm` runner; fallback below) |
| Linux x64 | `linux-x64` | CI-built (verification runs pending) |
| Linux arm64 | `linux-arm64` | CI-built |

Intel macOS is **not** a target. Every build is **NativeAOT** — the base
anti-reverse-engineering layer (see [the posture section](#anti-reverse-engineering-posture)).

**Audience split:** *developers* install the SDK (this document). *Players* install
**nothing** — they just run your game's hardened binary (a `.app`, an `.exe` or an
ELF you ship).

---

## 1. Prerequisites

| Platform | Needs |
|---|---|
| **All** | [.NET 10 SDK](https://dotnet.microsoft.com/download) |
| **macOS** | Apple silicon, macOS 26+ · Xcode Command Line Tools (`xcode-select --install`) · Vulkan via **KosmicKrisp** (bundled in `native/vulkan-osx-arm64/` and self-bootstrapped by `AmoyFeels.Hosting`) |
| **Windows** | Visual Studio 2022/2026 **Build Tools with the C++ workload** (NativeAOT links with `link.exe`) · a Vulkan runtime (GPU driver ships one) |
| **Linux** | `gcc` or `clang` + `zlib1g-dev` (NativeAOT toolchain) · Vulkan: `libvulkan1` + Mesa or NVIDIA drivers · a desktop session (X11/Wayland) for windowed games |

> **macOS quirk (known, worked around):** on Apple silicon, GLFW's internal Vulkan
> loader lookup misses Homebrew's `libvulkan`. The repo ships `with-vulkan.sh` which
> sets the library path; the engine's launcher helpers hide this from your game.

## 2. Install the engine

### Option A — source reference (works today)

Clone the repository and reference the packages as projects, as the
[Getting Started](GETTING-STARTED.md) guide shows:

```xml
<ItemGroup>
  <ProjectReference Include="path/to/src/AmoyFeels.Core/AmoyFeels.Core.csproj" />
  <ProjectReference Include="path/to/src/AmoyFeels.Render/AmoyFeels.Render.csproj" />
  <!-- …only what your game uses -->
</ItemGroup>
```

### Option B — NuGet packages (from `pack.sh`, or a hosted feed)

```bash
./build/pack.sh 0.2.0 ./nupkgs            # builds the 26 public packages
dotnet nuget add source "$PWD/nupkgs" --name amoyfeels-local
dotnet add package AmoyFeels.Core --version 0.2.0
```

> TODO(THE BUSINESS DECISION): the *hosted* feed location (public nuget.org vs.
> private feed vs. licensed download) is not decided yet. Until then the local-feed
> flow above is the supported consumption path. Package versions follow
> [VERSIONING.md](VERSIONING.md).

### Option C — platform-native SDK installer (recommended)

Build the installers from `installer/` (or take the CI-built artifacts):

| Platform | Artifact | Command |
|---|---|---|
| macOS | `AmoyFeelsSDK-<version>.pkg` | double-click (signed + notarized) · or `sudo installer -pkg AmoyFeelsSDK-<version>.pkg -target /` |
| Windows | `AmoyFeelsSDK-<version>.msi` | double-click (per-user, no admin) · machine-wide: `msiexec /i AmoyFeelsSDK-<version>.msi ALLUSERS=1` |
| Debian/Ubuntu | `amoyfeels-sdk-<version>.deb` | `sudo dpkg -i amoyfeels-sdk-<version>.deb` |
| Fedora/RHEL | `amoyfeels-sdk-<version>.rpm` | `sudo rpm -i amoyfeels-sdk-<version>.rpm` |
| any Linux | `AmoyFeelsSDK-<version>.tar.gz` | `tar -xzf … && sudo ./install.sh` |

Each installer puts in place (and does **nothing else** — no .NET bundling, no
PATH mutation, no telemetry):

- **`<prefix>/sdk/<version>/`** — the starter project (`starter/`, ready to
  `dotnet run`), offline docs (`docs/`, includes `llms.txt`), `VERSION`.
- **`<prefix>/feed/`** — the shared NuGet feed: this version's 22 `AmoyFeels.*`
  `.nupkg` files, **merged alongside other installed versions** (additive — a new
  installer version never removes old packages).
- **One-time, idempotent feed registration** as NuGet source **`amoyfeels-local`**
  (checked before adding, never clobbers): user-scope by default; machine-level
  (`%ProgramData%\NuGet\Config`) on Windows with `ALLUSERS=1`. NuGet has no
  machine-wide config on macOS/Linux, so there registration is per-user and the
  installers print the exact command for additional users.

| Platform | Install prefix |
|---|---|
| macOS | `/usr/local/amoyfeels` |
| Windows | `%LOCALAPPDATA%\AmoyFeels` (per-user default) or `%ProgramFiles%\AmoyFeels` (`ALLUSERS=1`) |
| Linux | `/opt/amoyfeels` |

**Prerequisite (checked, not bundled):** the .NET 10 SDK. Installers detect it and
print a clear instruction if it is missing (files still land; the feed registration
is retried when you run it yourself).

### Uninstall (per-version, complete)

Uninstalling removes **that version only**; other versions and their packages stay:

| Platform | Remove one version | Then (when the last version is gone) |
|---|---|---|
| macOS | `sudo rm -rf /usr/local/amoyfeels/sdk/<version>` · `sudo pkgutil --forget com.amoyfeels.sdk.<version>` | `dotnet nuget remove source amoyfeels-local` · `sudo rm -rf /usr/local/amoyfeels` |
| Windows | `msiexec /x AmoyFeelsSDK-<version>.msi` | `dotnet nuget remove source amoyfeels-local` (machine installs: delete `%ProgramData%\NuGet\Config\amoyfeels-local.config`) · delete `%LOCALAPPDATA%\AmoyFeels` |
| Linux (deb) | `sudo dpkg -r amoyfeels-sdk-<version>` | `dotnet nuget remove source amoyfeels-local` · `sudo rm -rf /opt/amoyfeels` |
| Linux (rpm) | `sudo rpm -e amoyfeels-sdk-<version>` | same |
| tarball | `sudo ./uninstall.sh <version>` | same |

The **feed keeps older versions' packages** until those versions are uninstalled
too; the NuGet source is shared, so clean it up only when you remove the SDK for
good.

## 2b. Multiple projects / engine versions

Every project **pins its engine version** in its own `.csproj`
(`<PackageReference Include="AmoyFeels.Core" Version="0.2.0" />`). Consequences,
by design:

- **Multiple projects on different engine versions run side by side** — NuGet's
  global package cache isolates them completely.
- **Upgrading a project = an explicit version bump** in its csproj. There are
  **no surprise upgrades, ever** — installing a new SDK version changes nothing
  for existing projects.
- **Upgrading the SDK installer is additive**: new `sdk/<version>/` + new packages
  merged into `feed/`; old ones stay until their installers are uninstalled.
- Teams can centralize pins with
  [`Directory.Packages.props`](https://learn.microsoft.com/nuget/consume-packages/central-package-management)
  (central package management) if one repo should own the engine version.

## 3. Build your game

Development build (fast, debuggable):

```bash
dotnet run --project MyGame/MyGame.csproj
```

Release build (managed — fine for local testing, still contains IL):

```bash
dotnet publish MyGame/MyGame.csproj -c Release
```

## 4. Ship — hardened native builds

The hardened path compiles your game to **native machine code** with stripped
symbols and platform hardening. Use the wrapper (it imports
`build/Hardening.props` and flips `AmoyFeelsHardened=true`; ordinary dev
builds are untouched):

```bash
# on each target OS (NativeAOT uses the platform toolchain — no cross-OS):
./build/publish-matrix.sh --rid osx-arm64        # on an Apple-silicon Mac
./build/publish-matrix.sh --rid win-x64          # on Windows x64
./build/publish-matrix.sh --rid win-arm64        # on Windows arm64 (or cross from win-x64 w/ VS arm64 toolset)
./build/publish-matrix.sh --rid linux-x64        # on Linux x64
./build/publish-matrix.sh --rid linux-arm64      # on Linux arm64
```

Or let CI do it: `.github/workflows/engine-release.yml` builds the full matrix on
native runners (macos-14, windows-latest, windows-11-arm, ubuntu-latest,
ubuntu-24.04-arm), runs the headless smoke set, publishes hardened artifacts and
uploads them. `windows-11-arm` fallback if the label is unavailable on your plan:
cross-publish `win-arm64` from `windows-latest` with the VS arm64 toolset, or build
on any arm64 Windows machine.

### Artifact layout per platform

| Platform | What ships |
|---|---|
| **macOS** | `<Game>.app` bundle — `Contents/MacOS/<binary>` + `Contents/Info.plist` (+ `Resources/` for assets). Assembled, signed and notarized by `build/make-app-bundle.sh`. |
| **Windows** | Single self-contained `MyGame.exe`. No `.pdb` in the artifact (hardened builds strip symbols). |
| **Linux** | Single self-contained ELF binary. |

```bash
# macOS: bundle + sign + notarize in one step
./build/make-app-bundle.sh _publish/osx-arm64/MyGame MyGame
```

### Signing prerequisites (placeholders — set these in your CI secrets / shell env)

| Platform | Secret / env var | What it is |
|---|---|---|
| macOS | `APPLE_SIGNING_IDENTITY` | e.g. `Developer ID Application: Your Name (TEAMID)` |
| macOS | `APPLE_ID` | Apple ID email for notarytool |
| macOS | `APPLE_TEAM_ID` | Developer team id (e.g. `ABCD123456`) |
| macOS | `APPLE_APP_PASSWORD` | app-specific password from appleid.apple.com |
| Windows (optional) | `WINDOWS_SIGNING_CERT` | Authenticode cert for `signtool` (unsigned Windows builds run, but SmartScreen will complain) |
| Linux (optional) | `GPG_KEY` | to GPG-sign release tarballs |

Nothing is signed without these; missing values produce **unsigned dev artifacts
plus a warning**, never a failed build. Never commit real values to the repo.

Also on macOS: TCC usage keys in `Info.plist` before shipping (microphone/camera
etc.) — see [PERMISSIONS.md](PERMISSIONS.md).

<a id="anti-reverse-engineering-posture"></a>
## 5. Anti-reverse-engineering posture

**Honest framing:** this is *hardening*, not DRM. It raises the cost of reverse
engineering substantially; no userland binary is unbreakable.

- **NativeAOT is the big win** — your game compiles to native machine code; there is
  **no IL on disk** for ILSpy-style decompilers to recover your logic from.
- **Stripped symbols** — no method names/line info in shipped binaries.
- **Metadata diet** — no stack-trace strings, no debugger/event plumbing (trade-off:
  crash-log stack traces are bare; set `StackTraceSupport=true` to opt back in).
- **Platform hardening** — see the table below.
- **Asset containers** (`AmoyFeels.Packs`) — compressed + CRC-verified packs deter
  casual extraction (not encryption).

### What is applied vs not applicable (honest)

| Hardening | macOS arm64 | Windows x64/arm64 | Linux x64/arm64 |
|---|---|---|---|
| NativeAOT (no IL) | ✅ applied | ✅ applied | ✅ applied |
| Symbol stripping (`StripSymbols`) | ✅ | ✅ (no `.pdb` shipped) | ✅ |
| Metadata diet (no stack-trace strings) | ✅ | ✅ | ✅ |
| PIE | ✅ (Mach-O default) | ✅ (`/DYNAMICBASE`, MSVC default) | ✅ (NativeAOT default since .NET 8 — confirm with `file`) |
| DEP / NX | ✅ | ✅ (`/NXCOMPAT`, MSVC default) | ✅ (`-z noexecstack`, applied) |
| Control Flow Guard | ❌ n/a (macOS has no CF guard; use the platform's own mitigations) | ✅ `/GUARD:CF` + `/CETCOMPAT` applied via `Hardening.props` — CI-verify with `dumpbin /headers` | ❌ n/a |
| RELRO (full) | ❌ n/a (Mach-O, different mechanism) | ❌ n/a | ✅ `-z relro -z now`, applied |
| Build-id removed | n/a | n/a | ✅ `--build-id=none` |
| Code signing + hardened runtime | ✅ `codesign --options runtime` + minimal entitlements (`make-app-bundle.sh`) | n/a (Authenticode optional) | n/a |
| Notarization (Gatekeeper) | ✅ `notarytool` + `stapler` (`make-app-bundle.sh`) | n/a | n/a |

"applied" = the flag demonstrably reaches the toolchain (`Hardening.props` /
scripts). Items marked CI-verify are honest that Windows-side confirmation runs in
CI, not on this Mac. Windows/Linux artifacts are **built** in CI but their engine-level
verification runs are still pending (see [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md)).

What we deliberately do **NOT** claim: anti-debug tricks, string encryption,
obfuscation, tamper-proofing, or any DRM. Those are separate engineering with real
trade-offs and are not part of v1.

---

See also: [GETTING-STARTED.md](GETTING-STARTED.md) ·
[SUPPORT-MATRIX.md](SUPPORT-MATRIX.md) · [PERMISSIONS.md](PERMISSIONS.md) ·
[VERSIONING.md](VERSIONING.md)

## Vulkan runtime (macOS)

The macOS `.pkg` ships the KosmicKrisp Vulkan runtime under `sdk/vulkan-runtime/`
(also inside the `AmoyFeels.VulkanMac` nupkg in `feed/`). The Windows `.msi` and
the Linux `.deb`/`.rpm` installers bundle **nothing** Vulkan-related — those
platforms have native Vulkan drivers. Per-component licenses: `NOTICE.txt` +
`LICENSES/` (Apache-2.0 for the Vulkan loader, MIT for KosmicKrisp/Mesa).
