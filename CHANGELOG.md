# Changelog — AmoyFeels Engine

All notable changes to the AmoyFeels Engine are documented here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and
the project follows [Semantic Versioning](https://semver.org/) — see
[docs/guides/VERSIONING.md](docs/guides/VERSIONING.md) for the compatibility
contract (pre-1.0: the public API may still change).

## [0.2.0] — 2026-12-13 (draft — pending review)

The "a game is a class" release. A game is now one small class with three verbs —
no entry point to write, no loop to wire — and everything under it grew faster,
more honest, and more yours: your own audio mixers, observable UI values, an ECS
measured past plain arrays, and a template that turns `dotnet run` into a
playable window.

### Added

**A game is a class — the engine owns the loop** (`Game.Run<T>`):

- `Game` lifecycle: `Initialize` / `Update(TimeInfo)` / `FixedUpdate` / `Draw` —
  the frame order is the contract (`FixedUpdate → Update → Draw`)
- **Zero `Program.cs`**: the entry point is generated from the single `Game`
  subclass (Roslyn analyzer; a hand-written `Main` disables it silently) —
  see the [no-Program.cs guide](https://engine.amoyfeels.com/guides/NO-PROGRAM-CS)
- `GameConfig` basics (window mode / size / vsync) as player-editable config
- engine-owned input edges (`Input.Pressed`/`Released`), `SetFullscreen`, cursor shapes

**One command to a running game**:

- `dotnet new amoyfeels -n MyGame` → `dotnet run` — no environment variables, no
  setup: the Vulkan runtime finds itself (self-bootstrap; KosmicKrisp bundled) —
  see [Getting started](https://engine.amoyfeels.com/guides/GETTING-STARTED)
- 26 packages on the `amoyfeels-local` feed; the generator ships as an analyzer package

**Player settings, engine-built** — `SettingsScreen` (`Game.Settings.Toggle()`):
window mode / resolution / vsync, plus per-bus audio sliders and mute toggles on
live `Value<T>` bindings, persisted (`[mixer]` keys in the game's settings file) —
see the [settings screen guide](https://engine.amoyfeels.com/guides/SETTINGS-SCREEN)

**Audio mixer + sound policy** — see the [audio mixer guide](https://engine.amoyfeels.com/guides/AUDIO-MIXER):

- game-defined bus tree under `Master` (any depth): `CreateBus`, `Gain`, `Mute`
  (subtree), `Solo`, `EffectiveGain`, duck rules (`AddDuck`); live changes reach
  playing voices
- plays whatever codec you bring; recommended defaults when silent (`.wav`/`.adpcm`
  on-load, `.opus`/`.ogg`/`.mp3` streaming); an explicit `SoundLoad` always wins

**`Value<T>` — bindable/observable values** — see the
[value bindings guide](https://engine.amoyfeels.com/guides/VALUE-BINDINGS):
setting a *new* value notifies (setting the same value fires nothing), `Changed` /
`BindTo`, and widget bindings (`BindText`, `BindValue`, `BindToggle`)

**Render program**:

- `RenderTarget2D` offscreen rendering + `Readback`, in-game screenshots
  (`AMOYFEELS_SHOT` headless mode)
- `PostFx` chain: vignette, color-grade and **blur** (the depth-of-field money-focus
  composure), on ping-pong targets
- `ShapeBatch` (lines / rects / circles / polygons), `Pick2D` + `ScreenToWorld`,
  scissor clipping, texture wrap modes + opt-in mip chains, `UpdateTexture2D`

**ECS, measured past plain arrays** — see
[plain vs ECS](https://engine.amoyfeels.com/guides/PLAIN-VS-ECS):

- aligned columns with true span pairs (`Query` / `QuerySpans` / `QuerySoa`),
  `UseSoa` field splitting; lockstep add/remove keeps rows paired by construction
- multithreading: data-parallel span sweeps and opt-in parallel system batches over
  `AmoyFeels.Jobs` — deterministic (parallel results are bit-identical to sequential)

**Music & assets**: crossfading music with queue/playlist and loop modes; asset
hot-reload (stat-poll watcher, debounced, zero-alloc) with live texture/tilemap
reload.

**Night Shift** — a laundromat night-shift sim, a real game in active development on
the engine, was migrated fully onto `AmoyFeels` and converted to the new lifecycle:
the counting register with its check-once law, customers and machines, the night
director and anomalies, secrets, the audio kit — its 406-check suite rides every
change.

**Dev & safety**:

- `AmoyFeels.Editor.*` tooling family (panel rehomed); `build/assemblies.json` +
  `ArchitectureSmoke` enforce what ships where (the manifest catches missing
  packages the way a missing door catches a draft)
- crash-detection gauntlet verdicts: PASS / CRASH(signal) / TIMEOUT / FAIL, with
  crash-report evidence pointers

### Changed

- **License v1.0**: the AmoyFeels Engine License — free engine, your games' outputs
  are yours, no selling the engine itself, give-back on engine modifications
- **One namespace**: the public engine lives in `AmoyFeels` (widgets keep
  `AmoyFeels.UI`) — one `using`; `Color` joins `float2/3/4` and the naming law is
  documented (lowercase math types are deliberate)
- **The low-level framework leaves game code entirely** — three-level enforcement
  (source, public-API audit, package compile-block): a game build cannot reference
  it even by accident
- **Vulkan on macOS**: KosmicKrisp (Vulkan 1.4 conformant) is the only supported
  path (Apple silicon, macOS 26+); MoltenVK is no longer bundled or tested
- **Diagnostics are automatic**: crash reports, breadcrumbs and unclean-shutdown
  detection attach at boot (opt out with `AMOYFEELS_CRASHLOG=0`), and diagnostics
  never take the game down
- docs moved to `/guides/` (old `/articles/` links redirect)

### Fixed

- multi-block 2D frames could clobber earlier draws (per-chunk regions now — the
  50k-sprite stress scene used to render the last chunk repeatedly)
- `ShapeBatch.Circle` input validation; `FontAtlas` renders tiny sizes (< 8 px)
- Windows: FreeType LLP64 text dispatch; capture alpha pinned (screenshots no
  longer composite onto white); `.app` bundles carry natives and assets
- crash reporting survives read-only working directories (bundled games under launchd)
- CI matrix green on 5 platforms (builds, `.pkg`/`.msi`/`.deb`/`.rpm`, natives, pack)

### Performance

Measured in `LoopEcsStressSmoke` (500k entities), one change per step —
change → measure → attribute:

| step | vs plain arrays |
|---|---|
| baseline (`Get<T>` per entity) | ≈14× slower |
| de-hashed lookups + sparse-probe `Query` | ≈7.7× slower (≈2× the old path) |
| aligned columns (`QuerySpans`) | **1.31× faster** |
| field-level SoA + SIMD (`UseSoa`) | **3.63× faster** (4.95B entity-updates/s) |
| parallel batches (`Jobs`) | +2.6× over sequential |

Small scenes (≤ ~10k entities) still favor plain C# — measured and documented.

### Known limitations

- per-bus audio effects (OpenAL Soft EFX) not yet — the seam exists
- FMOD bindings exist upstream; the engine speaks OpenAL/SDL_mixer (decision open)
- macOS: Apple silicon + macOS 26+ (KosmicKrisp); Windows/Linux: native Vulkan
- pre-1.0: the public API may still change — see
  [VERSIONING](https://engine.amoyfeels.com/guides/VERSIONING)

## [0.1.0] — 2026-12-05

First public release. AmoyFeels Engine is a code-first 2D game engine built on
the [BRUTAL](https://github.com/ahwootech/BRUTAL) framework: NativeAOT-safe
(zero reflection in the engine), ships as standalone hardened binaries —
players install nothing.

### Added

**Engine — 22 `AmoyFeels.*` packages** (restored from the `amoyfeels-local` feed):

- Core: windowing, per-frame timing, logging, transforms (`AmoyFeels.Core`,
  `AmoyFeels.Time`), reflection-free ECS (`AmoyFeels.Ecs`)
- Rendering (`AmoyFeels.Render`): Vulkan via BRUTAL / MoltenVK, sprite batching,
  materials & effects — blend modes, custom fragment shaders with offline SPIR-V
  validation, palette swap, per-sprite flash/desaturate
- Input (`AmoyFeels.Input`): gamepads first-class, action maps + rebinding,
  focus-graph UI navigation
- Audio (`AmoyFeels.Audio`): Master/Music/Sfx/Ui buses with live ducking,
  music player with loops and fades (SDL3_mixer)
- Text & story (`AmoyFeels.Text`, `AmoyFeels.Story`): FreeType atlases and
  layout, dialogue graphs, typewriter playback
- World & motion (`AmoyFeels.Tilemaps`, `AmoyFeels.Animate`, `AmoyFeels.Tween`,
  `AmoyFeels.Feel`): tilemaps + collision, flipbook animation, easings/tweens,
  camera follow, screen shake, parallax, particles, scene transitions
- Pathfinding (`AmoyFeels.Pathfinding`): deterministic A* navgrid, string-pulled
  smoothing, velocity-sampling local avoidance, zero-allocation updates
- Jobs (`AmoyFeels.Jobs`): schedule / parallel-for / dependencies over
  Brutal.Concurrency; all frame jobs complete before draw
- Persistence & player UI (`AmoyFeels.Save`, `AmoyFeels.UI`,
  `AmoyFeels.Settings`): versioned saves, player UI toolkit, tolerant
  settings store
- Networking & assets (`AmoyFeels.Net`, `AmoyFeels.Packs`)
- Platform (`AmoyFeels.Permissions`, `AmoyFeels.CrashLog`): OS permission
  checks, crash reports with breadcrumbs
- Dev-tooling seam (`AmoyFeels.GameLink`): live stats, logs, console verbs and
  world introspection over localhost for the panel

**Tools**

- `AmoyFeels.Editor.Panel` + the Svelte panel UI: live inspector (hierarchy, inspector
  with live field editing, play/pause/step/time-scale, console remote, live
  stats), project management with native OS folder pickers, build & ship view,
  and an agent-friendly REST/SSE API (`/api/help` is self-documenting)

**Distribution**

- SDK installers: macOS `.pkg` (signed + notarized when secrets are present),
  Windows `.msi` (per-user, no admin), Linux `.deb`/`.rpm`, portable tarball —
  versioned side-by-side layout with the `amoyfeels-local` NuGet feed registered
- Hardened NativeAOT release builds: symbols stripped, PIE, macOS hardened
  runtime + notarization flow, Windows `/GUARD:CF`, Linux full RELRO
- Docs site (engine.amoyfeels.com) with per-page Markdown twins and `/llms.txt`
  for AI assistants

### Known limitations

- One music track at a time (no crossfade yet)
- "New project" = copy the starter (no `dotnet new` template yet)
- Windows `.msi` and Linux `.rpm` installers build in CI only (WiX is
  Windows-only; rpm packaging needs fpm)
- Windows/Linux runtime verification runs in the CI matrix — artifacts for those
  platforms are built and smoke-gated there, not on the release machine
- The `AmoyFeels.Save` save format may still migrate before 1.0 (it is versioned
  and carries migration hooks)

[0.1.0]: https://github.com/ahwootech/BRUTAL/releases/tag/v0.1.0
