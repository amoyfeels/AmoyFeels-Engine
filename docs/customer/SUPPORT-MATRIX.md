# Support Matrix — AmoyFeels Engine

Honest status of what the engine supports and *how well we know it works*. Where
verification is partial, it says so.

## Platforms

| Platform | Status | Notes |
|---|---|---|
| **macOS (Apple silicon)** | ✅ Proven | Fully exercised on macOS arm64 (Apple M5): all subsystems, native AOT publish, both demo scenes. On Intel macOS the engine is not verified. |
| **Windows x64** | 🔶 Supported, verification pending | Upstream BRUTAL natives ship `win-x64` for every library the engine uses; engine-level verification runs are pending. |
| **Linux x64** | 🔶 Supported, verification pending | Same as Windows; needs a desktop session (X11/Wayland) for windowed games and distro Vulkan packages (e.g. `libvulkan1` + Mesa/NVIDIA drivers). |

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
| Text: hi-res and pixel | ✅ FreeType atlas, word wrap; works with either filter for the intended look |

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
(Vulkan 1.3, batched, resize-safe, vsync control) · player UI widgets (panel, label,
button, slider, list — gamepad-navigable) · text + dialogue/typewriter primitives ·
tilemap layers (culled draw, run-merged collision bodies, CSV/Tiled import) · flipbook
animation + y-sorting · tweening (31 easings.net curves) · game-feel toolkit (camera
follow with deadzone/look-ahead, trauma-based screen shake, parallax layers, particle
system — the demo's coin juice is the reference) · Box2D 2D physics (boxes/circles, sensors with events, raycasts) · save/load (versioned
slots, CRC-verified, migration hooks) · multi-clock time system (pause, slow-mo,
fixed-step physics) · audio (tones, WAV, listener) · asset containers (ZLib,
CRC-verified) · crash reporting (breadcrumbs, panic reports) · OS permission seam ·
developer console + HUD overlay (ImGui — *tools UI, not player UI*).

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
- **Demo-level choices** (not engine limits): the demo keeps 3 save slots and restarts
  the VN typewriter reveal after a load (story position is saved at node level).
- Legacy artifacts exist in the tree (3D mesh path, glTF loading, a networking layer)
  from earlier development; they are **frozen, unsupported, and outside the product
  scope**.

See also: [GETTING-STARTED.md](GETTING-STARTED.md) · [PERMISSIONS.md](PERMISSIONS.md) ·
[LICENSING-AND-ATTRIBUTION.md](LICENSING-AND-ATTRIBUTION.md) ·
[VERSIONING.md](VERSIONING.md)
