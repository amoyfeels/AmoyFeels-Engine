# AmoyFeels Engine — Roadmap

## Fixed direction (decided)

**Product stack:** game developers → **AmoyFeels Engine** (our product —
renamed from code name `Anvil`; namespaces `AmoyFeels.*`) → BRUTAL framework (upstream
`Ahwoo.Brutal.*`). The engine is a product for game developers, not an internal tool —
API stability, docs, licensing clarity and support boundaries all follow from that.

- **Offline single-player games only.** No netcode, no multiplayer architecture,
  no server-authoritative thinking. (`AmoyFeels.Net` stays in-tree, frozen.)
- **2D only. No 3D.** Sprites, tilemaps, 2D physics. The 3D mesh/lambert path and
  glTF loading are legacy (kept for reference, not developed further).
- **Art-style agnostic — every 2D game.** Visual novels (hi-res painted art, text-heavy),
  top-down games, pixel art (pixel-perfect), platformers, and other 2D genres. The engine
  must render BOTH crisp pixel art AND smooth high-resolution art — often in the same game.
- **Gamepad + UI navigation first-class.** Couch/Steam-Deck play is a target, not an
  afterthought.
- **Anti-RE posture stays**: NativeAOT-published binaries + `AmoyFeels.Packs` asset
  containers, since offline games ship everything to the player's machine.

## The pivot map (historical — all done)

| Keep (unaffected) | Refit for 2D | Freeze (legacy) |
|---|---|---|
| AmoyFeels.Core (loop, input, window) | Renderer → ortho camera, **sprite batcher**, pixel-perfect scaling | 3D mesh/lambert pipeline, perspective camera |
| AmoyFeels.Ecs | Physics → **Box2D** (`Brutal.Box2D`) with pixel/meter scale, sensors, raycasts | Jolt 3D (`AmoyFeels.Physics`) |
| AmoyFeels.Audio, AmoyFeels.Packs | Assets → sprite sheets/atlases (PNG path stays) | glTF loader (`AmoyFeels.Assets`) |
| ImGui overlay + console | Game feel → 2D camera follow, tweens, hit-stop | AmoyFeels.Net (frozen, tested) |

## 2D engineering pillars (status)

1. ✅ **Style-agnostic sprite renderer** — batched textured quads with TWO scaling modes:
   pixel-perfect AND smooth, coexisting in one frame. Per-sprite tint/opacity/flip;
   layered compositing. (Crossfades: draw two layers with alpha — game-side.)
2. ✅ **Input & UI navigation (device-complete)** — gamepads first-class (multi-controller,
   hotplug, deadzones, triggers, stick-as-dpad), keyboard + mouse, action mapping with
   **rebinding** (persisted), `FocusGraph` UI nav with input routing.
3. ✅ **Text & narrative** — FreeType text at any size, typewriter reveal, dialogue graph +
   choices (`AmoyFeels.Story`). Visual novels unlocked.
4. ✅ **Box2D 2D physics** — dynamic/static/kinematic bodies, sensors, raycasts,
   character-friendly (px→m convention).
5. ✅ **Save/Load** — versioned slots with migrations, CRC corruption detection,
   AOT-safe explicit serializers (`AmoyFeels.Save`).
6. ✅ **Player UI** — `AmoyFeels.UI` widgets (panel/label/button/slider/list) on the nav
   core; menus, pause menu, slot pickers shipped in the demo.
7. ✅ **2D game feel** — camera follow (deadzone/look-ahead), screen shake (trauma
   model), tweens (31 easings.net curves), flipbook animation, y-sorting, particles,
   hit-stop and **scene transitions** (fade/wipes/slide) all shipped
   (`AmoyFeels.Feel`/`Tween`/`Animate` + demo coin juice). Audio buses + music
   crossfade (`AmoyFeels.Audio`) shipped.
8. 🔶 **Content iteration & visual authoring** — tilemap runtime & Tiled CSV/TMX/TMJ/ATIL
   inspection shipped (`AmoyFeels.Tilemaps`, **AmoyFeels Hub**). Next up (Phase 3): dockable
   visual editors inside AmoyFeels Hub (2D Tilemap painter, Sprite-Sheet/Animation slicer,
   Palette & Lighting previewer, Story dialogue graph) plus hot-reload from `AmoyFeels.Packs`.
9. ✅ **Developer experience (`amoyfeels` CLI & AmoyFeels Hub)** — standalone `amoyfeels` CLI
   (`new`, `doctor`, `run`, `ship`, `hub`, `versions`) and native macOS `/Applications/AmoyFeels Hub.app`
   with a unified dockable multi-window workspace (Projects, SDK version switcher, Play/Stop,
   Hierarchy, Live Inspector, Game View, Profiler/Mixer, Project Files/Preview, Console/Output,
   Build & Ship, and AI Agent REST API).
10. 🔶 **Ship kit** — crash log done (`AmoyFeels.CrashLog`); permissions seam done for
    macOS (`AmoyFeels.Permissions`); **docs site live at <https://engine.amoyfeels.com>**
    (DocFX, generated from XML comments); **hardened release matrix + platform-native
    SDK installers shipped** (`INSTALL.md`: `.pkg` / MSI / `.deb` / `.rpm` / tar, bundling
    27 SDK packages, `amoyfeels` CLI, and `AmoyFeels Hub.app` on macOS).
    Remaining: Windows/Linux engine-level verification runs, Windows/Linux permission backends,
    and Windows/Linux native Hub wrappers.

## Open questions (for the user)

None open on the engine direction. License v1.0 is finalized in `LICENSE.md`.

## Milestone history

- **M1** — Core, Ecs, Render (Vulkan), Assets, Physics (Jolt), DemoGame: 5 packages,
  NativeAOT clean. Interop/memory/concurrency proven on BRUTAL.
- **M2** — ImGui debug overlay (Vulkan backend) + in-game console, Audio,
  `PhysicsWorld.SetGravity`; `[TerminalAction]` reflection proven AOT-safe.
- **M3** — Resize, vsync, textured materials, `AmoyFeels.Packs`, `AmoyFeels.Net`;
  3 upstream BRUTAL reports written (VertexInput trim, Gltf JSON, terminal culture-parse).
- **M4** — The 2D pivot: style-agnostic sprite renderer (dual filters, pixel-perfect),
  `AmoyFeels.Input` (gamepads, rebinding, FocusGraph), `AmoyFeels.Text` + `AmoyFeels.Story`,
  `AmoyFeels.Physics2D` (Box2D), two proof scenes (VN card + pixel sandbox) with an
  injected-gamepad selftest. Projection-mirror bug found + fixed + guarded.
- **M5** — Productised: rebrand to **AmoyFeels Engine**, `AmoyFeels.Save`, `AmoyFeels.UI`,
  menu/pause/save-load demo wiring, `AmoyFeels.Time` (clocks, hit-stop, fixed-step),
  `AmoyFeels.CrashLog` (panic/breadcrumbs/unclean-shutdown), `AmoyFeels.Permissions`
  (macOS TCC seam), install pack (getting started, licensing, support matrix,
  versioning, permissions guide).
- **M6** — Basic engine complete: `AmoyFeels.Tilemaps` (layers, culled draw, run-merged
  collision, CSV/Tiled import), `AmoyFeels.Animate` (flipbooks, `YSort`),
  `AmoyFeels.Tween` (31 easings.net curves), `AmoyFeels.Feel` (camera follow, trauma
  screen shake, parallax, particles); demo sandbox → tilemap world (480 tiles, 37
  collision bodies) with flipbook player + coin juice; docs site
  <https://engine.amoyfeels.com> (DocFX).
- **M7** — Materials & effects (blend modes, `Material2D` custom shaders + offline
  SPIR-V, palette swap, flash/desaturate), audio buses + music (SDL3_mixer loops/fades),
  `AmoyFeels.Settings` (tolerant settings store — platform config dirs, portable mode),
  scene transitions (`TransitionController`: fade/wipes/slide), `AmoyFeels.Jobs`
  (wave-bridge over `Brutal.Concurrency`: handles, parallel-for, `DependsOn`).
- **M8 (ship kit + pathfinding)** — `AmoyFeels.Pathfinding` (deterministic A* navgrid,
  string-pulled smoothing, ORCA-lite local avoidance via time-of-closest-approach
  velocity sampling), hardened release matrix (osx-arm64 · win-x64/arm64 ·
  linux-x64/arm64: codesign+notarize, `/GUARD:CF`, full RELRO) and platform-native SDK
  installers (`.pkg` / MSI / `.deb` / `.rpm` / tar; version-stamped `sdk/<version>/` +
  shared `feed/`, `amoyfeels-local` NuGet source) with `INSTALL.md`.
- **Panel wave (M8 continuation)** — Panel v1: `AmoyFeels.GameLink` (dev-build localhost
  attach seam), `AmoyFeels.Editor.Panel` host tool + Svelte 5 `panel-ui` (live stats, log
  stream, console verbs over HTTP), plus `AmoyFeels.Hosting`, `AmoyFeels.Generator`,
  `AmoyFeels.Numerics`, and `AmoyFeels.VulkanMac` (zero-`Program.cs` games + macOS Vulkan
  self-bootstrap).
- **M9 (DX wave — `dev`)** —
  - **Phase 1 (SDK CLI & Installer Hardening):** `smoke/cpu/` vs `smoke/gpu/` split,
    Git LFS Vulkan pointer guard in `build/pack-vulkan-runtime.sh`, idempotent NuGet feed
    updates in macOS/Linux installers, and standalone `tools/AmoyFeels.Cli` (`amoyfeels new`,
    `doctor`, `run`, `ship`, `versions`, `hub`) symlinked to `/usr/local/bin/amoyfeels`.
  - **Phase 2 (AmoyFeels Hub Desktop App):** Native macOS `/Applications/AmoyFeels Hub.app`
    (Cocoa + WKWebView) managing `AmoyFeels.Editor.Panel`, auto-token handoff, project
    lifecycle (`create`, `play`/`stop`, `open`, `upgrade-sdk`, `ship`), and a unified
    dockable multi-window IDE workspace (smooth resize, drag-to-snap, close/reopen, presets).
  - **Phase 3 (Next — Visual Authoring Panels):** Dockable 2D Tilemap Editor, Sprite-Sheet /
    Animation Slicer, Palette & Lighting Previewer, and Story Dialogue Graph inside AmoyFeels Hub.
