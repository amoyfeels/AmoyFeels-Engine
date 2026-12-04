# Changelog — AmoyFeels Engine

All notable changes to the AmoyFeels Engine are documented here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and
the project follows [Semantic Versioning](https://semver.org/) — see
[docs/customer/VERSIONING.md](docs/customer/VERSIONING.md) for the compatibility
contract (pre-1.0: the public API may still change).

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
  `AmoyFeels.Settings`): versioned saves, 9-slice UI toolkit, tolerant
  settings store
- Networking & assets (`AmoyFeels.Net`, `AmoyFeels.Packs`)
- Platform (`AmoyFeels.Permissions`, `AmoyFeels.CrashLog`): OS permission
  checks, crash reports with breadcrumbs
- Dev-tooling seam (`AmoyFeels.GameLink`): live stats, logs, console verbs and
  world introspection over localhost for the panel

**Tools**

- `AmoyFeels.Panel` + the Svelte panel UI: live inspector (hierarchy, inspector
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
