# Versioning and Compatibility — AmoyFeels Engine

> ⚠️ TODO(THE BUSINESS DECISION): this is the **proposed** policy. Confirm or adjust
> before the first public release, then treat it as binding.

## Semantic versioning

Every `AmoyFeels.*` package is versioned as `MAJOR.MINOR.PATCH`:

- **MAJOR** — breaking changes to public API (see below). Migration notes ship with
  the release.
- **MINOR** — new features, new APIs, deprecation warnings, upstream dependency
  bumps. Backward compatible.
- **PATCH** — fixes only. Backward compatible.

**Pre-1.0 exception (honest):** while the engine is `0.x`, MINOR releases may contain
breaking changes; the deprecation policy below still applies where practical. The
first public API contract should target `1.0.0`.

## What counts as public API

- All `public` types and members that carry XML documentation in these packages:
  `AmoyFeels.Core`, `AmoyFeels.Ecs`, `AmoyFeels.Render`, `AmoyFeels.Input`,
  `AmoyFeels.UI`, `AmoyFeels.Text`, `AmoyFeels.Story`, `AmoyFeels.Save`,
  `AmoyFeels.Time`, `AmoyFeels.CrashLog`, `AmoyFeels.Permissions`,
  `AmoyFeels.Physics2D`, `AmoyFeels.Audio`, `AmoyFeels.Packs`, `AmoyFeels.Tilemaps`,
  `AmoyFeels.Animate`, `AmoyFeels.Tween`, `AmoyFeels.Feel`, `AmoyFeels.Settings`,
  `AmoyFeels.Jobs`, `AmoyFeels.Pathfinding`, `AmoyFeels.GameLink`,
  `AmoyFeels.Hosting`, `AmoyFeels.Numerics`, `AmoyFeels.Assets`,
  `AmoyFeels.Generator` (the entry-point analyzer every generated game uses)
  (26 packages).
- Public file formats (save format, asset pack format, bindings file format) —
  versioned independently; readers accept older versions (the save format ships with
  `AmoyFeels.Save` and carries its own version + migration hooks).
- Explicitly **not** public: `internal` members, `AmoyFeels.DemoGame`, smoke programs,
  `AmoyFeels.Editor.Panel` (the host tool under `tools` — an executable, not a package),
  anything under `docs/` internals, and the frozen legacy artifacts (see
  [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md)).

## Deprecation policy

1. A public API is marked `[Obsolete(...)]` with a warning and its replacement named.
2. It stays functional for **at least one MINOR release**.
3. It is removed in the next MAJOR release (or never, where harmless).

## Upstream compatibility promise (`Ahwoo.Brutal.*`)

AmoyFeels Engine sits on the BRUTAL framework (`Ahwoo.Brutal.*` NuGet packages) and
pins **exact upstream versions** per engine release:

- The pinned set is recorded in each release's changelog, and is the set the test
  suite (builds, smokes, self-test, NativeAOT publish) is run against.
- Upstream bumps happen in **MINOR** engine releases, with a changelog note listing
  what moved and any behaviour changes observed.
- Known upstream quirks the engine works around (Vulkan loader lookup on macOS,
  natives-only packages, a console float-parsing locale bug) are tracked in the
  engine; workarounds are removed when upstream fixes land.

## Changelog discipline

- Every release gets a `CHANGELOG.md` entry: Added / Changed / Deprecated / Fixed /
  Removed, plus the pinned `Ahwoo.Brutal.*` versions.
- Developer-visible behaviour changes are called out explicitly, even when the API
  surface is unchanged.

## Support window

> ⚠️ TODO(THE BUSINESS DECISION): how many MINOR releases receive fixes (N / N-1?),
> and the LTS policy if any.

See also: [GETTING-STARTED.md](GETTING-STARTED.md) ·
[SUPPORT-MATRIX.md](SUPPORT-MATRIX.md) ·
[LICENSING-AND-ATTRIBUTION.md](LICENSING-AND-ATTRIBUTION.md)
