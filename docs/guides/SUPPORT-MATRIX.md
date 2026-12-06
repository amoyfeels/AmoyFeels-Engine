# Support Matrix — AmoyFeels Engine

Honest status of what the engine supports and *how well we know it works*. Where
verification is partial, it says so.

## Platforms

| Platform | Status | Notes |
|---|---|---|
| **macOS (Apple silicon)** | ✅ Proven | Fully exercised on macOS arm64 (Apple M5): all subsystems, native AOT publish, both demo scenes, hardened `.app` bundle (codesign + notarize flow in `build/`). **Intel macOS is not a target.** |
| **Windows x64** | 🔶 CI-built, verification pending | Upstream BRUTAL natives ship `win-x64` for every library the engine uses; the release workflow builds + publishes hardened (`/GUARD:CF`) artifacts natively. Engine-level verification runs are pending. |
| **Windows arm64** | 🔶 CI-built, verification pending | Built on the `windows-11-arm` runner (fallback: cross-publish from `win-x64` with the VS arm64 toolset). |
| **Linux x64** | 🔶 CI-built, verification pending | Needs a desktop session (X11/Wayland) and distro Vulkan packages (e.g. `libvulkan1` + Mesa/NVIDIA drivers). Hardened ELF (full RELRO, stripped) via `build/`. |
| **Linux arm64** | 🔶 CI-built, verification pending | Built on `ubuntu-24.04-arm`. Same runtime needs as x64. |
| **AmoyFeels.Editor.Panel + GameLink** (dev tooling) | ✅ Proven on macOS | The live loop (game attach → live stats over SSE → console verbs over HTTP) is verified on macOS arm64. `AmoyFeels.GameLink` is on by default in **dev builds only** — players' Release ships are unaffected (`AMOY_GAMELINK=0` opts out). The Panel host is ASP.NET Core (cross-platform); Windows/Linux runs follow the platform-verification status above. |

All targets ship as **NativeAOT** native binaries (no decompilable IL); see
[INSTALL.md](INSTALL.md) for the build matrix and the honest hardening table.

### macOS note (Vulkan loader)

macOS has no native Vulkan: rendering goes through **MoltenVK** (Vulkan → Metal).
Install the [LunarG Vulkan SDK](https://vulkan.lunarg.com/sdk/home) or
`brew install vulkan-loader molten-vk`. One platform quirk: on Apple silicon, GLFW's
internal loader lookup cannot find Homebrew's `libvulkan` via the default library
search path. The engine ships a launcher helper (`with-vulkan.sh`) that sets the
library path — the engine hides this from your game.

## Art styles (the product thesis)

| Capability | Status |
|---|---|
| **Pixel art** — pixel-perfect mode | ✅ Integer zoom, per-sprite screen-pixel snapping, nearest-neighbour filtering |
| **Painted / hi-res art** (visual novels, illustrated games) | ✅ Fractional scaling, bilinear filtering |
| **Both in the SAME frame** | ✅ Filtering is per-texture: a Nearest pixel sprite and a Linear painted background coexist (proven in the renderer smoke and the VN + sandbox demo scenes) |
| Layered compositing, per-sprite tint/opacity/flip/rotation | ✅ |
| Palette swap + flash/desaturate effects | ✅ Luminance-indexed palette strips (`Material2D`); per-sprite effect params |

## Input (gamepad-first)

| Capability | Status |
|---|---|
| Gamepads (multi-controller, hotplug, triggers, sticks with deadzones) | ✅ |
| Keyboard + mouse | ✅ |
| Action mapping with **rebinding**, bindings persisted to disk | ✅ Human-readable, invariant-culture binding files |
| **UI navigation core** (focus graph: next/prev/activate/cancel from pad + keys + mouse) | ✅ One-move-per-frame semantics, wrap-around, grid columns, hover |
| Input routing (UI consumes vs. gameplay) | ✅ |

## Engine subsystems

Window + game loop · ECS (sparse sets, allocation-free queries) · 2D sprite renderer
(Vulkan 1.3, batched, resize-safe, vsync control) · **materials & effects** (blend
modes, palette swap, per-sprite flash/desaturate, `Material2D` custom shader API with
offline SPIR-V compilation) · player UI widgets (panel, label, button, slider, list —
gamepad-navigable) · text + dialogue/typewriter primitives · tilemap layers (culled
draw, run-merged collision bodies, CSV/Tiled import) · flipbook animation + y-sorting ·
tweening (31 easings.net curves) · scene transitions (fade, wipes, slide) · game-feel
toolkit (camera follow with deadzone/look-ahead, trauma-based screen shake, parallax
layers, particle system — the demo's coin juice is the reference) · Box2D 2D physics
(boxes/circles, sensors with events, raycasts) · save/load (versioned slots,
CRC-verified, migration hooks) · multi-clock time system (pause, slow-mo, fixed-step
physics) · audio with **volume buses** (Master/Music/Sfx/Ui) plus SFX and looping/fading
music · tolerant settings store (platform config dirs, portable mode) · **pathfinding**
(deterministic A* navgrid from tilemap collision, radius erosion for agent size,
string-pulled smoothing, velocity-sampling local avoidance — `Crowd`) · job system
(schedule, parallel-for, dependencies — the frame itself is single-threaded; jobs are
for heavy parallel work and are completed before draw) · asset containers (ZLib,
CRC-verified) · crash reporting (breadcrumbs, panic reports) · OS permission seam ·
dev tooling: `AmoyFeels.GameLink` (dev-build localhost attach seam — live stats, log
ring, console verb registry) + the **AmoyFeels.Editor.Panel** browser control panel (live
inspector, console remote, build/ship view) · developer console + HUD overlay (ImGui —
*tools UI, not player UI*).

## SDK installers (developers install the engine; players install nothing)

| Platform | Installer | Installs to |
|---|---|---|
| macOS arm64 | `AmoyFeelsSDK-<version>.pkg` (signed + notarized) | `/usr/local/amoyfeels/{sdk/<version>/, feed/}` |
| Windows x64 / arm64 | WiX MSI (per-user default; `ALLUSERS=1` for machine-wide) | `%LOCALAPPDATA%\AmoyFeels\{sdk\<version>\, feed\}` |
| Linux x64 / arm64 | `.deb` / `.rpm`, plus tarball fallback | `/opt/amoyfeels/{sdk/<version>/, feed/}` |

All platforms: registers the `amoyfeels-local` NuGet source once (idempotent); versions
install side-by-side and upgrades are additive; uninstall is per-version and removes
the NuGet source with the last version. See [INSTALL](INSTALL.md).

## Offline / anti-reverse-engineering posture

- **Offline single-player only — by design.** No networking, no multiplayer support.
- **NativeAOT-published binaries**: your game compiles to native machine code (no
  decompilable IL on disk), fast startup, no JIT. Verified: the engine publishes with
  **zero trimming warnings** and its self-test passes identically on the native binary.
- **Asset containers** (`AmoyFeels.Packs`): ZLib-compressed binary packs with CRC-32
  verification and a name table — packaging and deterrence for casual extraction
  (not encryption; assume determined attackers can extract client-side data).

## OS permissions

macOS gates microphone/camera/screen/accessibility/input/user-file access behind **TCC**,
and getting it wrong *terminates the process* (missing `Info.plist` usage keys) or
silently resets grants (unsigned/moved binaries). `AmoyFeels.Permissions` provides the
query/request/settings seam across 8 permission kinds; on macOS the microphone/camera
*request* currently falls back to opening Settings (the query is real). Windows/Linux
backends are pending. **Read [PERMISSIONS.md](PERMISSIONS.md) before shipping on macOS.**

## Known limitations (v1)

- **2D physics: no per-body removal** — bodies live until the world is disposed.
- **One frame in flight**; vsync-off falls back to IMMEDIATE (tearing possible) where
  MAILBOX is unavailable (e.g. MoltenVK), and pairs best with two frames in flight
  (planned).
- **UI widgets cover the common case** (panel/label/button/slider/list); text input
  fields and 9-slice panels are still on the roadmap. The ImGui overlay remains a
  *developer* console/HUD.
- **Text range**: ASCII 32..126 baked into the atlas (extended Unicode planned).
- **Texture mip chains** not generated (hi-res art scales without mips).
- **Music plays one track at a time** — looping and fade in/out ship; crossfade is
  planned.
- **Effects are per-sprite** (flash/desaturate); per-material effect params are planned.
- **Verb/console output formats floats with the machine locale** (e.g. `0,5`) —
  culture-invariant output is planned; don't parse these strings yet.
- **Pure local avoidance can reach local minima** in concave geometry (a crowd can
  push an agent into a corner) — pair avoidance with A* replanning.
- **Demo-level choices** (not engine limits): the demo keeps 3 save slots and restarts
  the VN typewriter reveal after a load (story position is saved at node level).
- Legacy artifacts exist in the tree (3D mesh path, glTF loading, a networking layer)
  from earlier development; they are **frozen, unsupported, and outside the product
  scope**.

See also: [GETTING-STARTED.md](GETTING-STARTED.md) · [PERMISSIONS.md](PERMISSIONS.md) ·
[LICENSING-AND-ATTRIBUTION.md](LICENSING-AND-ATTRIBUTION.md) ·
[VERSIONING.md](VERSIONING.md)

## macOS platform requirement (2026-12)

AmoyFeels games on macOS require **Apple silicon (M-series) and macOS 26 or
later**. Intel Macs and older macOS releases are unsupported: the bundled
KosmicKrisp Vulkan driver is built on Apple's Metal 4 API. Windows and Linux
have native Vulkan drivers and need nothing bundled. The KosmicKrisp runtime
itself ships with every SDK install, `.app` bundle and the `AmoyFeels.VulkanMac`
NuGet package — players never install a graphics SDK.
