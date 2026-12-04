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

---

## 1. Prerequisites

| Platform | Needs |
|---|---|
| **All** | [.NET 10 SDK](https://dotnet.microsoft.com/download) |
| **macOS** | Xcode Command Line Tools (`xcode-select --install`) · Vulkan via **MoltenVK**: [LunarG Vulkan SDK](https://vulkan.lunarg.com/sdk/home) or `brew install vulkan-loader molten-vk` |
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
  <ProjectReference Include="path/to/engine/src/AmoyFeels.Core/AmoyFeels.Core.csproj" />
  <ProjectReference Include="path/to/engine/src/AmoyFeels.Render/AmoyFeels.Render.csproj" />
  <!-- …only what your game uses -->
</ItemGroup>
```

### Option B — NuGet packages (from `pack.sh`, or a hosted feed)

```bash
./engine/build/pack.sh 0.1.0 ./nupkgs            # builds the 20 public packages
dotnet nuget add source "$PWD/nupkgs" --name amoyfeels-local
dotnet add package AmoyFeels.Core --version 0.1.0
```

> TODO(THE BUSINESS DECISION): the *hosted* feed location (public nuget.org vs.
> private feed vs. licensed download) is not decided yet. Until then the local-feed
> flow above is the supported consumption path. Package versions follow
> [VERSIONING.md](VERSIONING.md).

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
`engine/build/Hardening.props` and flips `AmoyFeelsHardened=true`; ordinary dev
builds are untouched):

```bash
# on each target OS (NativeAOT uses the platform toolchain — no cross-OS):
./engine/build/publish-matrix.sh --rid osx-arm64        # on an Apple-silicon Mac
./engine/build/publish-matrix.sh --rid win-x64          # on Windows x64
./engine/build/publish-matrix.sh --rid win-arm64        # on Windows arm64 (or cross from win-x64 w/ VS arm64 toolset)
./engine/build/publish-matrix.sh --rid linux-x64        # on Linux x64
./engine/build/publish-matrix.sh --rid linux-arm64      # on Linux arm64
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
| **macOS** | `<Game>.app` bundle — `Contents/MacOS/<binary>` + `Contents/Info.plist` (+ `Resources/` for assets). Assembled, signed and notarized by `engine/build/make-app-bundle.sh`. |
| **Windows** | Single self-contained `MyGame.exe`. No `.pdb` in the artifact (hardened builds strip symbols). |
| **Linux** | Single self-contained ELF binary. |

```bash
# macOS: bundle + sign + notarize in one step
./engine/build/make-app-bundle.sh engine/_publish/osx-arm64/MyGame MyGame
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
