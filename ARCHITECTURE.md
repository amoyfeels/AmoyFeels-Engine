# AmoyFeels Engine — Architecture (code name `Anvil`)

## Layers

    AmoyFeels.DemoGame     integration: loop, scenes, menus, glue conversions (the ONLY place packages meet)
    ┌──────────────┬──────────────┬───────────────┬───────────────┐
    AmoyFeels.Core   AmoyFeels.Render  AmoyFeels.UI     AmoyFeels.Save
    AmoyFeels.Ecs    AmoyFeels.Text    AmoyFeels.Input  AmoyFeels.Time
    AmoyFeels.Story  AmoyFeels.Audio   AmoyFeels.Packs  AmoyFeels.Physics2D
    AmoyFeels.CrashLog  AmoyFeels.Permissions  AmoyFeels.Settings  AmoyFeels.GameLink
    AmoyFeels.Tilemaps AmoyFeels.Animate  AmoyFeels.Tween  AmoyFeels.Feel  AmoyFeels.Jobs
    └──────────────┴──────────────┴───────────────┴───────────────┘
    Ahwoo.Brutal.*  (interop, memory, collections, maths, bindings)

**Hard rule: packages do not reference each other** — each references only
`Ahwoo.Brutal.*` NuGets, and all glue lives in `AmoyFeels.DemoGame`. Cross-package shapes
are duplicated on purpose (`RawMesh` in Assets vs `Mesh` in Render) and converted in
DemoGame, so every package builds and tests standalone and the seams stay in one
reviewable place. **Stated exceptions** (documented in the consuming csproj):
`AmoyFeels.Save` → `AmoyFeels.Ecs` (it serializes the `World`) and
`AmoyFeels.UI` → `AmoyFeels.Render`/`AmoyFeels.Text`/`AmoyFeels.Input` (widgets draw
through the renderer and navigate through the focus graph). `AmoyFeels.Tilemaps` →
`AmoyFeels.Render`/`AmoyFeels.Physics2D` (tile drawing and collision body building)
and `AmoyFeels.Feel` → `AmoyFeels.Render` (camera, shake and particles draw through
the renderer) and `AmoyFeels.Tween` (transition easing), `AmoyFeels.Settings` →
`AmoyFeels.Audio` (the `AudioBus` enum in `SettingsAppliers.ApplyAudio`), and
`AmoyFeels.Jobs` wraps `Ahwoo.Brutal.Concurrency` as its executor (see the wave-bridge
note below), and `AmoyFeels.Pathfinding` → `AmoyFeels.Tilemaps`/`AmoyFeels.Core`
(navgrids are built from tilemap collision layers; shared math/log types).

## The frame (DemoGame)

1. `InputHub.Poll()` + `ActionMap.Update` — devices → named actions
2. `TimeSystem.Tick(realDelta)` — master `real` + spawned `gameplay`/`ui` clocks
   (pause, slow-mo, hit-stop are clock properties)
3. `FixedStepAccumulator.Advance(gameplay, physics.Step)` — Box2D steps (1/60),
   scaled/paused by the gameplay clock automatically
4. Scene update (sandbox: body→sprite sync, coin sensors; VN: `DialogueRunner.Update(dt)`)
5. `Renderer.BeginFrame` → `Begin2D(camera)` → `DrawSprite(...)` → `End2D()` per scene
6. UI pass: `UiContext.BeginFrame` (menus/pause) → `EndFrame`, then `Renderer.EndFrame`

Between steps, `LinkServer` pumps queued link commands — console/Panel verbs execute on
the main thread exactly like the in-game console's (the marshal in `AmoyFeels.GameLink`).

## Conventions & decisions

- **Math**: `Brutal.Numerics` at every boundary (`float2/3/4`, `float4x4`, PascalCase
  fields `X,Y,Z,W`). Quaternions at boundaries = `float4` (x,y,z,w) — decided before
  `floatQuat` was discovered; changing is a mechanical follow-up. Row-vector matrix
  convention (v·M). 2D world is **Y-up** (Box2D-friendly); screen pixels are Y-down;
  the 2D projection maps y=0 (top) → NDC −1 and is guarded by
  `Renderer.VerifySpriteProjectionOrientation` (see the lesson below).
- **AOT-safety is a build invariant**: no reflection (no `GetFields`/`Activator`/STJ
  reflection). `Directory.Build.props` sets `IsAotCompatible=true` so analyzers enforce it.
  Known upstream trap: `Brutal.Vulkan.Abstractions` `VertexInput.GetFieldLayout` breaks
  under trimming — Vulkan vertex input state is built explicitly
  (`VkVertexInputBindingDescription` + `VkVertexInputAttributeDescription`) everywhere.
- **Package boundaries**: math types only `float2/3/4`/`float4x4`/`int2` at package APIs;
  packages without a stated exception reference only `Ahwoo.Brutal.*`.
- **ECS**: sparse-set stores keyed by static generic type ids; `Query<T>(Span<Entity>,
  out int)` is allocation-free, truncates at span length (grow-and-retry to collect —
  no paging yet); entity ids are never recycled.
- **Physics (2D)**: engine works in PIXELS, Box2D in meters — `PhysicsWorld2D` converts
  at the boundary (`pixelsPerMeter`, default 32; gravity is the one m/s² exception).
- **Save format**: `"ASAV"` envelope + CRC-32 over the body; explicit per-type
  serializers registered in order (registration index = type key — never reorder,
  remap in a migration); `ISaveMigration` upgrades bodies between versions.
- **Upstream pins**: exact `#:package Ahwoo.Brutal.X@...` versions copied from the
  sample headers into csproj `PackageReference`s; `samples/` are the BRUTAL reference
  implementations (read them, never edit them).
- **Jobs (wave-bridge)**: `AmoyFeels.Jobs` adds the semantics (handles, `DependsOn`,
  completion counting, exception capture) while `Ahwoo.Brutal.Concurrency` executes —
  ready work is fed to its runners in waves; items with unmet dependencies are re-pended,
  never blocked (a blocked runner would deadlock the upstream's queue drain).
  **Frame rule: `JobSystem.CompleteAll()` before draw** — every job is finished before the
  frame is submitted.
- **Legacy (frozen, unsupported)**: 3D mesh/lambert path + `Mesh`/`Camera`,
  `AmoyFeels.Assets` (glTF), `AmoyFeels.Physics` (Jolt), `AmoyFeels.Net`.

## Lessons learned (hard-won — read before changing test/loop/input code)

1. **Budget test waits in SECONDS, never frames.** An occluded window's render loop
   runs at ~2600 fps (no vsync throttle), so a "600-frame" budget expires in 0.23 s of
   wall-clock and a perfectly-moving player covers 22 px instead of the expected
   distance. The selftest's budgets (`BudgetExceeded(seconds)` against
   `Real.TotalUnscaled`) are time-based for exactly this reason.
2. **UI input-edge race.** `UiContext` OR-merges *raw* device edges (sampled from
   `InputHub` directly) while `ActionMap.IsPressed` edges are sampled at
   `ActionMap.Update` time — input arriving between the two samplings makes the UI
   cancel edge fire one frame *before* the map edge (seen: Esc closed the pause menu
   and it instantly reopened). The demo guards with a 3-frame reopen cooldown +
   `_justOpened`; the proper fix is a shared edge snapshot — tracked as a
   `UiContext`/`FocusGraph` docs fix.
3. **macOS TCC bites at request time.** Requesting Microphone/Camera permission
   *terminates the process* unless `NSMicrophoneUsageDescription`/`NSCameraUsageDescription`
   are in the app's `Info.plist`, and TCC grants follow the **code signature** (unsigned
   = ad-hoc identity; moving/replacing the binary can reset grants). See
   [`docs/customer/PERMISSIONS.md`](docs/customer/PERMISSIONS.md) — this is customer-
   facing documentation, not an implementation detail.
4. **Never report a commit hash without reading it back from `git log`.** A lane once
   closed out with a hash copied from inherited history instead of its own commit —
   self-reported, repaired, parent-verified. Verifying your own close-out is the step
   you may never skip; the `git log` readback is part of reporting.
5. **Never name a package exactly like its primary type.** `AmoyFeels.Tween.Tween`
   makes `new Tween(...)` a CS0118 compile error inside every `AmoyFeels.*` consumer
   (a sibling namespace beats a using-import in name resolution); the workaround is an
   alias (`using PopTween = AmoyFeels.Tween.Tween;`). Same family as the old
   `Input`/`InputState` hazard. **The lesson is now institutionalized** — M7 applied it
   proactively twice: `SettingsStore.DirectoryPath` (not `Directory`, which would shadow
   `System.IO.Directory`) and `TransitionController.Easing` (not `Ease`, which would
   shadow the static `Tween.Ease`).
6. **World-coordinate conventions flip silently — record and cross-check them.**
   Parallax layers are vertically anchored (scroll factors act horizontally; a Y factor
   leaves gaps at view extremes — see `Parallax`'s XML docs), and tilemaps use
   row 0 = TOP of the map in the Y-up world, with Tiled CSV import 1-based (CSV cell
   `n` → tile `n−1`; ≤ 0 = empty, so our raw tile 0 must be written as 1 — see
   `AmoyFeels.Tilemaps` XML docs).
7. **Avoidance systems must size neighbor queries by LOOKAHEAD, not body size.** The
   first local-avoidance pass never engaged: the neighbor ring was body-sized, so
   agents only saw each other when it was already too late, and a segment-distance
   score cannot discriminate at close range (every candidate is equally penalized by
   the t=0 point → drive-through or deadlock). Fix: ring sized
   `2·maxR + 2·maxSpeed·horizon`, and candidate scoring on **time-of-closest-approach**
   with the neighbor's *predicted* intent (its preferred velocity — reciprocal
   blame). Found and fixed during verification (head-on swap evidence).
8. **The runfile stale-build trap (recurring — third strike).** `dotnet run
   smoke/X.cs` can serve a cached build and silently ignore project-source
   changes (three identical failing runs of changed code). Bust it with the
   content-bump header edit; when code changes "didn't take", suspect the cache
   before the code.
9. **The cd-trap survives authorship of its own lesson.** A lane that had *written*
   the worktree lesson still `cd`'d into the parent checkout mid-verification — its
   audits ran against nothing and its selftest ran the OLD game. The guard is a
   branch-sanity line (`git branch --show-current`) BEFORE trusting any shell-based
   git/grep evidence (file tools are worktree-correct; the shell has lied before).
10. **Locale leaks into strings agents parse.** Verb output formats floats with the
   machine locale ("volume: sfx = 0,5") — culture-invariant formatting is a pending
   fix and matters as soon as humans/agents parse those strings (see also the
   milestone-2 culture-sensitive parser note).

## Vulkan on macOS

**Official Mac requirement: Apple silicon, macOS 26 or later.** Intel Macs and
macOS releases older than 26 are NOT supported (the driver is built on Metal 4
and exists only for Apple silicon).

- **KosmicKrisp only (2026-12 decision).** Khronos deprecated MoltenVK on
  2026-11-25 when LunarG's KosmicKrisp reached full Vulkan 1.4 conformance
  (Mesa-based, MIT). We bundle KosmicKrisp + the Vulkan loader (Apache-2.0) in
  `native/vulkan-osx-arm64/`. No MoltenVK is bundled, scripted, or tested; a
  system loader that happens to find something else is user-land, not support.
- **How the driver is found** — `build/vk-driver.sh` (sourced by
  `with-vulkan.sh` / `with-natives.sh`): bundled repo runtime → scoped installs
  (`~/Tools/kosmickrisp`, `~/VulkanSDK/*`) → system loader. `AMOYFEELS_VK_DRIVER=<icd.json>`
  overrides the choice; `=system` opts out. The runtime's lib dir is placed
  FIRST on the loader path so the bundled `libvulkan.1.dylib` wins the
  `dlopen`, and `VK_DRIVER_FILES`/`VK_ICD_FILENAMES` pin the ICD manifest.
  Missing runtime → a clear warning ("install the LunarG SDK") and the run
  proceeds (and fails with that reason).
- **Shipping** — the same runtime travels three ways: the `AmoyFeels.VulkanMac`
  NuGet runtime package (`runtimes/osx-arm64/native/` + licenses), macOS `.app`
  bundles (`Contents/Resources/vulkan-runtime/` + a launcher that pins
  `VK_DRIVER_FILES`; an added rpath covers dylib lookup when hardened-runtime
  signing strips `DYLD_*`), and the macOS `.pkg` (`sdk/vulkan-runtime/` + the
  nupkg in `feed/`). Windows and Linux have native Vulkan — their installers
  bundle nothing Vulkan-related.
- **Renderer-side hardening** — the surface format prefers `B8G8R8A8_UNORM`
  (an sRGB surface gamma-encodes every write and breaks exact-value readback —
  the `formats[0]` pitfall KosmicKrisp exposed), and the device pick prefers
  conformant (non-portability) devices, then discrete GPUs.
- **Licensing** — `NOTICE.txt` + `LICENSES/` (Apache-2.0 loader, MIT Mesa/KosmicKrisp)
  ship with every copy of the runtime, per the Apache-2.0 NOTICE requirement.
- **Regenerating BRUTAL bindings caveat** — the Vulkan SDK planned for
  mid-December 2026 removes `VK_KHR_portability_subset` from the headers: pin
  pre-December headers or drop the portability usages when regenerating.

## Names — the surface vocabulary law (2026-12-06)

The customer-facing vocabulary is small and deliberate; `build/assemblies.json`
(assembly definitions) + `smoke/ArchitectureSmoke.cs` enforce it.

- **One surface namespace: `AmoyFeels`.** Every public runtime type lives there —
  one `using AmoyFeels;` is the whole import. Exactly two declared exceptions:
  `AmoyFeels.UI` (widgets) and `AmoyFeels.Editor.*` (dev tooling, never ships).
  `AmoyFeels.Generator` (analyzer) and example/test projects keep their own.
  Internal types may use any namespace.
- **`float2` / `float3` / `float4` / `float4x4` / `int2`** — math. The lowercase
  names are a **deliberate math-notation exception** to .NET PascalCase: HLSL and
  Unity.Mathematics heritage, universally read as "vector", and collision-free
  with `System.Numerics` under the flat namespace. Confirmed: never renamed.
- **`Color`** — color. Never `float4` in customer code for a color; `Color`
  converts implicitly both ways (so every `float4` color parameter accepts a
  `Color` with zero churn). Three presets only (White/Black/Transparent) —
  games keep their own palettes game-side.

## Verification

- Smokes per area (`smoke/`), headless where possible; input/UI/save/time/
  crashlog/permissions all have headless seams (injected input, fake draw sink, fake
  permission backend) so the suite runs without a window or devices.
- `dotnet publish -p:PublishAot=true` is the AOT gate (DemoGame is the reference target,
  0 trim warnings) and the selftest must pass identically on the native binary.
- The selftest drives the real pipelines end to end (console commands, injected gamepad
  input, save/load round-trip + corruption rejection, panic → crash report) and starts
  with the projection-orientation guard.
- Run-time proven on macOS arm64 (Apple M5, MoltenVK) — see `README.md` for the
  launcher note.

## Decision record — v2 interop (WASM previews): Bootsharp

**Decision:** the panel's v2 preview layer (story graph / settings / pathfinding
previews) compiles the pure-logic `AmoyFeels.*` packages to WASM with **Bootsharp**
(MIT, <https://github.com/elringus/bootsharp> — "Embind for C#": NativeAOT-LLVM +
generated TypeScript bindings) and runs the REAL engine C# in the browser instead of
TS re-implementations (the Naninovel story-editor pattern). **Validated by spike**
(`spike/bootsharp-story/`, commit `dc8fe3a`): unmodified
`DialogueGraph`/`DialogueRunner` ran in browser + Node — boot 90 ms, 1.16 MB gzip
WASM payload, flawless binding type mapping (DTO → TS interfaces, camelCase, arrays).

**Risks (recorded):** (1) NativeAOT-LLVM cannot build on Apple Silicon hosts (Bootsharp
0.9.0 maps host tools for win-x64/linux-x64 only) → Release WASM builds run on the CI
linux/win runners; local macOS dev uses Debug or trimmed-Mono (`-p:BsLlvm=false`).
(2) Single-maintainer dependency — MIT; vendoring is the fallback. (3) Toolchain
gotchas (`RunBootsharp()` injection requirement, writable-SDK wasm-tools workload)
are catalogued in `spike/bootsharp-story/README.md`. Panel v1 (host-first:
Svelte ⇄ ASP.NET ⇄ game) is unchanged by this decision.

## Future work (ordered)

1. Windows/Linux engine-level verification actually running against the CI artifacts
   (the hardened release matrix + installers ship; macOS arm64 is the proven platform).
2. Panel v2: asset/story previews via the Bootsharp WASM layer (decision recorded
   above), Photino/webview desktop shell option, culture-invariant verb output
   (lesson 10), panel polish per `docs/design/panel-uiux-map.html`.
3. Games-in-browser (WASM/WebGPU) decision pending — separate, much larger scope than
   tooling.
4. Docs site ops: pm2 auto-redeploy webhook for <https://engine.amoyfeels.com>.
5. Content iteration remainder: asset hot-reload from `AmoyFeels.Packs`.
6. Music crossfade (loops + fades ship; crossfade is the remainder).
7. Per-material effect params (per-sprite flash/desaturate ship today).
8. Wipe-continues polish (v1 reveal mirrors the cover; continuing across is v2).
9. Pathfinding extensions if ever needed: navmesh / flow fields (A* + local avoidance
   ship).
10. Smaller open items: autotiling, data-driven prefabs (binary, no reflection), shared
    input-edge snapshot (lesson 2), text input field, 9-slice panels, real mic/camera
    *request* on macOS via objc (query is real today).

## Milestone records

**Done in the panel wave (Panel v1 + v2 interop spike):** `AmoyFeels.GameLink` (public
package **#22**) — the dev-build attach seam: localhost HTTP (`/stats`, `/logs`,
`/commands`, `/console`, `/hello`), discovery files `~/.amoyfeels/gamelinks/<name>-<pid>.json`
with a per-session token (`X-GameLink-Token`), `VerbRegistry` with a per-frame main-thread
marshal (link commands queue and pump like console verbs), seq-keyed log ring; on by
default in DEBUG builds, `AMOY_GAMELINK=0` opt-out, off in Release. `AmoyFeels.Panel`
(`tools/`, a tool, NOT a package) — ASP.NET Core host on 127.0.0.1:5177: REST +
SSE proxies, panel-token Bearer auth (SSE also accepts `?ptoken=` because EventSource
cannot set headers — panel token and per-game link token are deliberately distinct),
dead-pid discovery pruning, static UI hosting, `/api/help` self-documenting endpoint
list, `/api/build/signing` env-presence booleans. `panel-ui` — Svelte 5 + Vite
bundle (dashboard, live inspector with canvas sparklines over SSE, console remote,
build/ship, settings/docs; mock-backed with an honest "SIMULATED DATA" banner).
Live loop proven on macOS: attach → live stats SSE → console verbs over HTTP.
UX source of truth: `docs/design/panel-uiux-map.html`. Two lessons recorded (9: the
cd-trap self-catch; 10: locale leaks into agent-parsed strings). The v2 interop
decision (Bootsharp) is recorded above.

**Done in milestone 8 (ship kit + pathfinding):** `AmoyFeels.Pathfinding` — `NavGrid`
(tilemap-backed, radius-eroded, supercover line-of-sight), `Pathfinder` (binary-heap
A* with strict total order **F asc → lower H → lower cell Y → lower cell X**, fixed
neighbor order, expansion budget → `BudgetExceeded`, never hangs — the determinism
contract), `PathSmoother` (string-pull), `Crowd`/`CrowdAgent` ORCA-lite local
avoidance (17-candidate velocity fan scored by time-of-closest-approach with
reciprocal intent prediction, spatial-hash neighbors, zero-alloc `Update`) — plus the
ship kit: hardened release matrix for osx-arm64 / win-x64 / win-arm64 / linux-x64 /
linux-arm64 (codesign + hardened runtime + notarization flow, `/GUARD:CF`, full
RELRO; `build/`), platform-native SDK installers (`.pkg` / MSI / `.deb` /
`.rpm` / tarball) with version-stamped `sdk/<version>/` + shared `feed/` and the
idempotent `amoyfeels-local` NuGet source (`installer/`), and `INSTALL.md`
(devs install the SDK; players install nothing). Two lessons recorded (7: avoidance
lookahead sizing; 8: runfile stale-build trap).

**Done in milestone 7 (user-ordered program — materials/effects → audio → settings →
transitions → jobs):** `AmoyFeels.Render` materials & effects (blend modes, `Material2D`
custom shader API + offline SPIR-V via ShaderC, palette swap, per-sprite flash/desaturate
— sprite vertex stride 32→40), `AmoyFeels.Audio` buses (Master/Music/Sfx/Ui with live
gain re-application) + `MusicPlayer` (SDL3_mixer loops and Update-driven fades),
`AmoyFeels.Settings` (tolerant `settings.ini` store: platform config dirs + portable
mode, skipped-line counting, atomic saves, `SettingsAppliers.ApplyAudio`),
`AmoyFeels.Feel` scene transitions (`TransitionController`: Fade/WipeLeft/WipeRight/
SlideUp, eased via `AmoyFeels.Tween`, midpoint scene switch — every scene change in the
demo plays one), `AmoyFeels.Jobs` (wave-bridge over `Brutal.Concurrency`: `JobSystem`/
`JobHandle`, `ScheduleFor` parallel-for, `DependsOn`, `CompleteAll` before draw). Demo:
`volume`/`music`/`fx`/`transition` console commands, music per scene. Naming lesson
applied proactively twice (Settings.DirectoryPath, TransitionController.Easing).

**Done in milestone 6 (basic engine complete):** `AmoyFeels.Tilemaps` (`TileSet`/
`TileMap` layers, culled `VisibleRange` draw, greedy run-merged static collision, ATIL
map save/load + Tiled CSV import), `AmoyFeels.Animate` (`SpriteSheet` flipbooks,
clock-agnostic `Animator` clips, `YSort`), `AmoyFeels.Tween` (31 easings.net curves,
`TweenManager`, `TweenMath`), `AmoyFeels.Feel` (`CameraFollow2D` deadzone/look-ahead,
deterministic trauma `ScreenShake`, `Parallax`, `ParticleSystem2D` emission-order
pool). Demo sandbox upgraded to a tilemap world (480 tiles, 37 run-merged collision
bodies) with flipbook player, parallax layers, camera follow and coin juice (shake +
particle burst + OutBack pop). Docs site <https://engine.amoyfeels.com> (DocFX,
generated from XML comments).

**Done in milestone 5 (productisation):** rebrand to AmoyFeels Engine (namespaces
`AmoyFeels.*`), `AmoyFeels.Save` (versioned slots, CRC, migrations),
`AmoyFeels.UI` (widget set on the nav core), demo: main menu + pause menu + save/load
slots + UI-driven VN choices, `AmoyFeels.Time` (GameClock/TimeSystem/
FixedStepAccumulator — pause, slow-mo `time <scale>`, 0.08 s hit-stop on coin pickup),
`AmoyFeels.CrashLog` (breadcrumbs, panic reports with catch path, unclean-shutdown
detection), `AmoyFeels.Permissions` (macOS TCC seam: 8 kinds, real
Accessibility/Screen/InputMonitoring + objc mic/camera query), customer pack
(GETTING-STARTED, LICENSING-AND-ATTRIBUTION, SUPPORT-MATRIX, VERSIONING, PERMISSIONS).

**Done in milestone 4 (the 2D pivot):** style-agnostic sprite renderer (Linear + Nearest
filtering in one frame, layers, pixel-perfect snapping), `AmoyFeels.Input` (gamepads,
action maps + rebinding, FocusGraph UI nav), `AmoyFeels.Text` + `AmoyFeels.Story`
(FreeType atlas, typewriter dialogue), `AmoyFeels.Physics2D` (Box2D: bodies, sensors,
raycasts, px→m), and the two proof scenes (VN dialogue card + pixel sandbox) with an
injected-gamepad selftest. The projection-mirror bug was found visually, fixed, and
locked behind the orientation guard.

**Done in milestone 3:** swapchain resize (poll-based rebuild + OutOfDate retry +
minimize skip), vsync control (`vsync on|off`; MAILBOX absent on MoltenVK → honest
IMMEDIATE fallback), textured materials, `AmoyFeels.Packs` (ZLib container with CRC +
corruption rejection), `AmoyFeels.Net` (RakNet, localhost echo verified). Three upstream
BRUTAL reports written (`upstream/`).

**Done in milestone 2:** real ImGui debug overlay (Vulkan backend via a compatibility
render pass + second dynamic-rendering block), in-game console with `[TerminalAction]`
commands, `PhysicsWorld.SetGravity`, `AmoyFeels.Audio`. Known quirk:
`Brutal.ImGui.Abstractions` terminal float parsing is culture-sensitive — commands parse
numeric tokens with InvariantCulture as a workaround.

**Done in milestone 1:** Core, Ecs, Render (Vulkan), Assets, Physics (Jolt), DemoGame —
5 packages, NativeAOT clean.
