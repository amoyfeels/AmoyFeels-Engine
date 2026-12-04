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
| `AmoyFeels.Audio` | Tones, WAV playback, listener |
| `AmoyFeels.Packs` / `AmoyFeels.Save` | Asset containers; save/load with slots and migrations |
| `AmoyFeels.UI` | Player-facing widgets on the focus-nav core |
| `AmoyFeels.Time` / `AmoyFeels.Feel` | Clocks, fixed-step; camera follow, shake, parallax, particles |
| `AmoyFeels.Tilemaps` / `AmoyFeels.Animate` / `AmoyFeels.Tween` | Tile layers + collision; flipbooks; easing/tweens |
| `AmoyFeels.CrashLog` / `AmoyFeels.Permissions` | Crash reports and breadcrumbs; macOS TCC permissions |

Not part of the public API (excluded on purpose): `AmoyFeels.DemoGame` (samples),
`AmoyFeels.Assets` / `AmoyFeels.Physics` (frozen 3D-era legacy), `AmoyFeels.Net` (frozen —
the product is offline-only).
