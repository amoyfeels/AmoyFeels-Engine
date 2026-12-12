# AmoyFeels Engine

A 2D game engine for **offline single-player games**, built for **every 2D art style** —
visual novels (painted high-resolution art, text-heavy), top-down adventures, pixel art
(pixel-perfect), platformers and other 2D genres, often mixed in the same game. Built on
the [BRUTAL](BrutalFramework/README.md) framework (`Ahwoo.Brutal.*` NuGet packages). (Code name: `Anvil`.)

See `ROADMAP.md` for the decided direction, `ARCHITECTURE.md` for the design and the
hard-won engineering lessons, and [`docs/guides/`](docs/guides/) for the
guides for game developers (start with
[GETTING-STARTED](docs/guides/GETTING-STARTED.md), and read
[LICENSING-AND-ATTRIBUTION](docs/guides/LICENSING-AND-ATTRIBUTION.md) before shipping).
**Install & ship** — prereqs, platform SDK installers, `amoyfeels` CLI, **AmoyFeels Hub**,
and hardened release builds for macOS arm64 · Windows x64/arm64 · Linux x64/arm64:
[INSTALL](docs/guides/INSTALL.md).

📚 **Documentation site:** <https://engine.amoyfeels.com> — guides and the full API
reference. **Agents:** every page has a Markdown twin at the same path — append `.md`
(e.g. `/api/AmoyFeels.Render.Material2D.md`) or fetch the plain URL with
`Accept: text/markdown`; `/API.md` is the entire API in one fetch. The reference is
generated from the engine's XML comments with DocFX; build it locally per
[`docfx/README.md`](docfx/README.md).

**Design rule: AOT-safe by construction.** No reflection anywhere in engine code, so the
whole engine ships as native binaries (`dotnet publish -p:PublishAot=true`) — fast startup,
no JIT, and no decompilable IL (see `upstream/` for why that rule exists).

## Quick start

### Option 1 — SDK Installer + `amoyfeels` CLI & AmoyFeels Hub (recommended)

Install the platform SDK package (`AmoyFeelsSDK-<version>.pkg` on macOS, `.msi` on Windows,
or `.deb`/`.rpm`/`.tar.gz` on Linux — see [INSTALL](docs/guides/INSTALL.md)). It installs
the local NuGet feed (`amoyfeels-local`), the bundled macOS Vulkan runtime, the `amoyfeels`
CLI (`/usr/local/bin/amoyfeels`), and on macOS the native **`/Applications/AmoyFeels Hub.app`**.

```sh
amoyfeels doctor              # verify .NET 10, NuGet feed, Vulkan runtime, and AOT toolchain
amoyfeels new MyGame          # scaffold a standalone C# game pinned to your installed SDK
cd MyGame && amoyfeels run    # build & play (or launch from AmoyFeels Hub)
amoyfeels hub                 # open the desktop AmoyFeels Hub workspace
```

### Option 2 — From engine source checkout (engine contributors)

```sh
# The demo game (starts at the main menu)
cd src/AmoyFeels.DemoGame
../../build/with-vulkan.sh dotnet run    # launcher adds the Vulkan loader path (Apple silicon)
```

On Linux/Windows `dotnet run` works without the launcher (it only fixes a dyld
search-path quirk on macOS Apple silicon — see its header). Standalone SDK games
referencing `AmoyFeels.Hosting` + `AmoyFeels.VulkanMac` self-bootstrap Vulkan automatically.

### Demo controls & features

| Input | Action |
|---|---|
| Arrows / d-pad / stick + `A`·`Space`·`Enter`, mouse hover + click | Menu navigation (gamepad-first, `FocusGraph` + `AmoyFeels.UI`) |
| `1` / `2` (or console `scene vn` / `scene sandbox`) | 🎭 Visual-novel card / 🗺️ pixel sandbox (tilemap world) |
| `Esc` / gamepad `B` | **Pause menu** — Resume, **Save Game**, **Load Game** (3 slots), Quit to Menu, Quit Game |
| `` ` `` | Developer console |
| `F1` | Toggle HUD (FPS, clocks, coins) |

Console commands worth trying: `save <slot>` / `load <slot>` (round-trips sandbox state —
player, coins, score — and story position), `time <scale>` (slow-mo via `AmoyFeels.Time`
clocks; the HUD shows per-clock scales), `panic <reason>` (writes a crash report via
`AmoyFeels.CrashLog` and the game *survives* with a banner), `spawn`, `gravity`, `vsync`,
`stats`, `quit`. Audio/effects/scene flow: `volume <bus> <v>` (Master/Music/Sfx/Ui),
`music <off|calm|upbeat>`, `fx palette <idx>` / `fx flash`, and
`transition <fade|wipeleft|wiperight|slideup>` — every scene change plays a transition.
The window is resizable (swapchain rebuilds live).

The 🗺️ sandbox is a **tilemap world** — 480 tiles with run-merged collision (37 static
bodies), a flipbook walk-cycle player, parallax layers, deadzone camera follow, and
coin juice on pickup: screen shake + a particle burst + an OutBack scale-pop.

### ◈ AmoyFeels Hub (Desktop Workspace & Live Inspector)

**AmoyFeels Hub** is the engine's unified desktop workspace (native `/Applications/AmoyFeels Hub.app`
on macOS, or `amoyfeels hub` on any platform). It combines project management and live engine
inspection in a single **dockable multi-window layout** where every panel can be resized, dragged
to snap left/right/bottom/center, closed, or restored from the **Window** menu:

- **Projects & SDK** — create new games, open existing folders, switch pinned SDK versions per
  project, launch in Finder / VS Code / Rider, and check SDK/Vulkan/AOT environment health.
- **One-click Play / Stop & Live GameLink** — launch dev builds from the top transport bar,
  auto-attach via `AmoyFeels.GameLink` (dev-build only; stripped in Release), pause/step/timescale,
  and mirror the read-only **Game View** framebuffer.
- **Hierarchy & Live Inspector** — browse ECS entities and edit writable component fields live.
- **Project Files & Asset Preview** — inspect images, audio, tilemaps (`.atil`/`.csv`/`.tmx`/`.tmj`),
  and source files directly inside the workspace.
- **Profiler & Mixer** — live FPS/frame-time sparklines, renderer/ECS counters, and audio bus sliders.
- **Unified Console & Output** — view `dotnet run` build/run output, execute interactive GameLink
  console verbs, and filter streaming game logs in one bottom dock.
- **Build & Ship + AI Agent API** — trigger hardened NativeAOT release builds, inspect signing
  env status, and copy the local bearer token for AI coding agents (`GET /api/help` documents
  every REST/SSE endpoint).

Architecture: native desktop shell (`installer/macos/hub/AmoyFeelsHub.swift`) or browser
(Svelte 5 bundle in `panel-ui/`) ⇄ `AmoyFeels.Editor.Panel` host server
(`tools/AmoyFeels.Editor.Panel/` — REST + SSE on localhost, bearer token auth) ⇄ running game via
`AmoyFeels.GameLink`.

```sh
# Installed SDK:
amoyfeels hub                              # opens AmoyFeels Hub.app on macOS (or browser)
amoyfeels hub --browser                    # force browser mode

# From source checkout:
dotnet run --project tools/AmoyFeels.Editor.Panel    # opens on http://localhost:5177
```

### Headless smokes (CI-friendly)

Single-file smoke programs live under `smoke/`, split into two tiers:

- **`smoke/cpu/`** — pure CPU / headless tests (ECS, input, story, physics2D, tilemaps, animation,
  tweening, assets, packs, save, time, crash log, permissions, settings, jobs, pathfinding,
  architecture manifest rules, panel/GameLink). Run fast on headless Linux CI runners (`dotnet run smoke/cpu/CoreEcsSmoke.cs`).
- **`smoke/gpu/`** — GPU / window / audio-device tests (Vulkan renderer + materials, UI, text,
  game feel + transitions, audio + music, legacy 3D triangle). Run on desktop/GPU machines.

Exit `0` = healthy.

## Packages

The SDK publishes **27** public NuGet packages (plus `AmoyFeels.DemoGame` as an in-tree reference):

| Package | What it is | Built from |
|---|---|---|
| `AmoyFeels.Core` | Game loop, `AppWindow` (GLFW), `InputState`, `TimeInfo`, `Log`, `Transform`, `Value<T>` | Brutal.Core/Glfw/Logging |
| `AmoyFeels.Hosting` | `Game` lifecycle (`Initialize`/`FixedUpdate`/`Update`/`Draw`), `GameConfig`, `GameInput`, `SettingsScreen`, Vulkan self-bootstrap | Core/Render/Input/UI/Audio/Settings |
| `AmoyFeels.Numerics` | Boundary math types (`float2/3/4`, `float4x4`, `int2`, `Color`) isolating `Brutal.Numerics` | Brutal.Numerics |
| `AmoyFeels.Generator` | Roslyn source generator emitting `Main` from a `Game` subclass (zero `Program.cs`) | — (analyzer) |
| `AmoyFeels.VulkanMac` | Bundled macOS Apple Silicon KosmicKrisp Vulkan runtime + ICD manifest (self-bootstrapped by `AmoyFeels.Hosting`) | Mesa KosmicKrisp / Vulkan Loader |
| `AmoyFeels.Ecs` | `World`, `Entity`, struct components, `ISystem`, `SystemScheduler` (archetype/SoA columns, SIMD spans, parallel sweeps) | Core/Jobs |
| `AmoyFeels.Render` | Vulkan 1.3 renderer: 2D sprite batch (dual filter modes, layers, pixel-perfect), **materials & effects** (blend modes, `Material2D` custom shader API + offline SPIR-V, palette swap, per-sprite flash/desaturate), resize, vsync, textures, ImGui debug overlay, legacy 3D path | Brutal.Vulkan/Vma/ShaderC |
| `AmoyFeels.Input` | `InputHub` (gamepads + hotplug), `ActionMap` (rebinding, persisted), `FocusGraph` (UI nav) | Brutal.Glfw |
| `AmoyFeels.UI` | Player UI widgets (`UiContext`: panel, label, button, slider, list) on the nav core | Render/Text/Input (stated exceptions) |
| `AmoyFeels.Text` | `FontAtlas` (FreeType bake), `TextLayout` (wrap, quads) | Brutal.FreeType (natives) |
| `AmoyFeels.Story` | VN dialogue: `DialogueGraph`, `DialogueRunner` (typewriter, choices) | — |
| `AmoyFeels.Tilemaps` | `TileMap`/`TileSet`: layers, culled draw, run-merged collision, CSV/Tiled import | Render/Physics2D (stated exceptions) |
| `AmoyFeels.Animate` | Flipbooks: `SpriteSheet`, `AnimationClip`, `Animator`, `YSort` | Brutal.Numerics |
| `AmoyFeels.Tween` | `Tween`/`TweenManager`: 31 easings.net curves, `TweenMath` | Brutal.Numerics |
| `AmoyFeels.Feel` | `CameraFollow2D`, `ScreenShake` (trauma), `Parallax`, `ParticleSystem2D`, scene transitions (`TransitionController`) | Render/Tween (stated exceptions) |
| `AmoyFeels.Save` | `SaveGame`/`SaveRegistry`/`SaveSlots`: versioned ECS snapshots, CRC + migrations | Ecs (stated exception) |
| `AmoyFeels.Time` | `GameClock`, `TimeSystem` ("spawn another time"), `FixedStepAccumulator` | — |
| `AmoyFeels.Jobs` | `JobSystem`/`JobHandle`: schedule, parallel-for, `DependsOn` dependencies | Brutal.Concurrency |
| `AmoyFeels.Pathfinding` | `NavGrid` + `Pathfinder` (deterministic A*, expansion budget), `PathSmoother` (string-pulled), `Crowd`/`CrowdAgent` (velocity-sampling local avoidance) — zero-alloc `Update` | Tilemaps/Core (stated exceptions) |
| `AmoyFeels.CrashLog` | `CrashReporter`, `Panic`, breadcrumbs, unclean-shutdown detection | — |
| `AmoyFeels.Permissions` | OS permission seam: `PermissionService` (Query/Request/OpenSettings), macOS TCC backend | — |
| `AmoyFeels.Settings` | Tolerant settings store (`settings.ini`, platform config dirs, portable mode) + appliers | — |
| `AmoyFeels.GameLink` | Dev-build game link: localhost HTTP (stats, log ring, console verb registry) — AmoyFeels Hub's attach seam; off in Release | — (BCL only) |
| `AmoyFeels.Physics2D` | `PhysicsWorld2D`: boxes/circles, sensors, raycasts, px→m conversion | Brutal.Box2D |
| `AmoyFeels.Audio` | Audio buses (Master/Music/Sfx/Ui), `AudioPlayer` SFX, `MusicPlayer` (SDL3_mixer loops/fades) | Brutal.OpenAl / Brutal.Sdl.Mixer |
| `AmoyFeels.Packs` | `PackWriter`/`PackReader`: ZLib asset container (CRC + name table) | Brutal.ZLib (natives) |
| `AmoyFeels.Assets` | glTF → `RawMesh`, image → `RawTexture` (legacy — 3D era) | Brutal.Gltf/MeshOptimizer/Stb |
| `AmoyFeels.Physics` | Jolt 3D (legacy — frozen with the 3D era) | Brutal.Jolt |
| `AmoyFeels.Net` | `NetServer`/`NetClient` (frozen — product is offline-only) | Brutal.RakNet |
| `AmoyFeels.DemoGame` | The demo game: menu, pause, save/load, 🎭 VN card + 🗺️ tilemap sandbox with juice | — |

## NativeAOT (anti-reverse-engineering)

```sh
# Standalone SDK game:
amoyfeels ship --rid osx-arm64

# Or from the engine repo:
dotnet publish src/AmoyFeels.DemoGame -c Release -r osx-arm64 -p:PublishAot=true -o out
./build/with-vulkan.sh out/AmoyFeels.DemoGame
```

Known upstream limitations (details and reports in `upstream/`):

1. **`Brutal.Vulkan.Abstractions` `VertexInput` reflection helper** is trimmed away under
   NativeAOT (empty vertex layouts → SIGSEGV in `vkCmdBindPipeline`). `AmoyFeels.Render`
   therefore builds `VkVertexInput*` state explicitly — never call `VertexInput.For<T>()`
   in AOT builds.
2. **`Brutal.Gltf` uses reflection-based `System.Text.Json`** — samples disable AOT for it
   (`#:property PublishAot=false`). Keep glTF loading tooling-side or feature-gate it out
   of AOT builds.
3. **`Ahwoo.Brutal.ZLib` ships natives only** (no managed compression API) — `AmoyFeels.Packs`
   carries a minimal AOT-safe `LibraryImport("zlib")` layer (compress2/uncompress + managed
   CRC-32) to fill the gap.
4. **`Ahwoo.Brutal.FreeType` is also natives-only** — `AmoyFeels.Text` carries its own minimal
   AOT-safe `LibraryImport("freetype")` layer (see `FreeTypeNative.cs` for the struct-alignment
   ABI notes).

Everything else (Stb, MeshOptimizer, Box2D, Jolt, Vulkan, GLFW, RakNet) is AOT-clean.

## Shipping a game on this stack

BRUTAL's licence (MIT-based + attribution) applies to your shipped game: credits notice,
BRUTAL logo before gameplay, ship `NOTICE.txt` (waivers available). The obligations are
explained in plain language — with a shipping checklist — in
[docs/guides/LICENSING-AND-ATTRIBUTION.md](docs/guides/LICENSING-AND-ATTRIBUTION.md).
On macOS, also read [docs/guides/PERMISSIONS.md](docs/guides/PERMISSIONS.md) before
you touch microphone/camera/user files.

## Layout

```text
README.md  ARCHITECTURE.md  ROADMAP.md  LICENSE.md
docs/guides/                  guides (getting started, install, licensing, support matrix,
                              versioning, permissions)
src/AmoyFeels.*/              one package per folder (own .csproj, own NuGet pins)
tools/AmoyFeels.Cli/          the `amoyfeels` CLI (new, doctor, run, ship, hub, versions)
tools/AmoyFeels.Editor.Panel/ the AmoyFeels Hub host server (REST/SSE, serves panel-ui)
panel-ui/                     AmoyFeels Hub Svelte 5 dockable workspace (npm run build -> dist/)
installer/                    platform-native SDK installers (.pkg / .msi / .deb / .rpm / tar)
                              + macOS native AmoyFeels Hub.app wrapper
smoke/cpu/                    headless CPU smokes (CI-fast)
smoke/gpu/                    GPU / window / audio smokes
upstream/                     ready-to-file issue reports for BRUTAL
```

## License

**Free engine — forever.** Use, modify, and fork AmoyFeels Engine for anything,
including commercial games. Your games are 100% yours. Two rules keep the engine
healthy: **the engine itself is not for sale**, and **engine improvements flow
back** (even from private forks). Full terms: [LICENSE.md](LICENSE.md) ·
[CONTRIBUTING.md](CONTRIBUTING.md) · third-party pass-through:
[THIRD-PARTY.md](THIRD-PARTY.md).
