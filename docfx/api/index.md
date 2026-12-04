# AmoyFeels Engine — API Reference

The public `AmoyFeels.*` packages, generated from their XML doc comments.

| Namespace | What it covers |
|---|---|
| `AmoyFeels` (Core) | Game loop, window, input state, time info, transforms |
| `AmoyFeels.Ecs` | Entities, components, systems |
| `AmoyFeels.Render` | 2D sprite renderer, textures, cameras |
| `AmoyFeels.Input` | Gamepads, action maps, rebinding, UI focus navigation |
| `AmoyFeels.Text` / `AmoyFeels.Story` | Font atlases, text layout; dialogue graphs and typewriter |
| `AmoyFeels.Physics2D` | Box2D bodies, sensors, raycasts |
| `AmoyFeels.Audio` | Audio buses (Master/Music/Sfx/Ui), SFX playback, music (loops, fades) |
| `AmoyFeels.Packs` / `AmoyFeels.Save` | Asset containers; save/load with slots and migrations |
| `AmoyFeels.UI` | Player-facing widgets on the focus-nav core |
| `AmoyFeels.Time` / `AmoyFeels.Feel` | Clocks, fixed-step; camera follow, shake, parallax, particles, scene transitions |
| `AmoyFeels.Tilemaps` / `AmoyFeels.Animate` / `AmoyFeels.Tween` | Tile layers + collision; flipbooks; easing/tweens |
| `AmoyFeels.Pathfinding` | Deterministic A* navgrid paths, string-pulled smoothing, crowd local avoidance |
| `AmoyFeels.CrashLog` / `AmoyFeels.Permissions` | Crash reports and breadcrumbs; macOS TCC permissions |
| `AmoyFeels.Settings` / `AmoyFeels.Jobs` | Tolerant settings store + appliers; job system (schedule, parallel-for, dependencies) |
| `AmoyFeels.GameLink` | Dev-build localhost link: stats, log ring, console verb registry (the Panel's attach seam) |

Not part of the public API (excluded on purpose): `AmoyFeels.DemoGame` (samples),
`AmoyFeels.Panel` (the host tool under `engine/tools` — an executable, not a package),
`AmoyFeels.Assets` / `AmoyFeels.Physics` (frozen 3D-era legacy), `AmoyFeels.Net` (frozen —
the product is offline-only).
