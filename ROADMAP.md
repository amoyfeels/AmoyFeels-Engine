# AmoyFeels Engine — Roadmap

## Fixed direction (decided)

**Product stack:** customer (game developers) → **AmoyFeels Engine** (our product —
renamed from code name `Anvil`; namespaces `AmoyFeels.*`) → BRUTAL framework (upstream
`Ahwoo.Brutal.*`). The engine is a product with customers, not an internal tool —
API stability, docs, licensing clarity and support boundaries all follow from that.

- **Offline single-player games only.** No netcode, no multiplayer architecture,
  no server-authoritative thinking. (`AmoyFeels.Net` stays in-tree, frozen.)
- **2D only. No 3D.** Sprites, tilemaps, 2D physics.
- **Art-style agnostic — every 2D game.** Visual novels (hi-res painted art, text-heavy),
  top-down games, pixel art (pixel-perfect), platformers, and other 2D genres. The engine
  must render BOTH crisp pixel art AND smooth high-resolution art — often in the same game. The 3D mesh/lambert path and
  glTF loading are legacy (kept for reference, not developed further).
- **Anti-RE posture stays**: NativeAOT-published binaries + `AmoyFeels.Packs` asset
  containers, since offline games ship everything to the player's machine.

## The pivot map

| Keep (unaffected) | Refit for 2D | Freeze (legacy) |
|---|---|---|
| AmoyFeels.Core (loop, input, window) | Renderer → ortho camera, **sprite batcher**, pixel-perfect scaling, tilemaps | 3D mesh/lambert pipeline, perspective camera |
| AmoyFeels.Ecs | Physics → **Box2D** (`Brutal.Box2D`) with pixel/meter scale, sensors, raycasts | Jolt 3D (`AmoyFeels.Physics` v1) |
| AmoyFeels.Audio, AmoyFeels.Packs | Assets → sprite sheets/atlases, tilemaps (PNG path stays) | glTF loader |
| ImGui overlay + console | Game feel → 2D camera follow, tweens, particles, sprite animation | AmoyFeels.Net (frozen, tested) |

The Vulkan base (swapchain, resize, vsync, texture upload, ImGui integration) is
exactly what a 2D batcher needs — that work carries over intact.

## 2D engineering pillars (priority order)

1. **Style-agnostic sprite renderer** — batched textured quads with TWO scaling modes:
   pixel-perfect (integer scaling, nearest filtering, camera snap) AND smooth
   (fractional scaling, bilinear, any resolution) — selectable per project/camera/layer.
   Hi-res VN backgrounds and tiny pixel sprites must coexist in one frame. Per-sprite
   tint/opacity/flip; layered compositing; crossfade transitions.
2. **Input & UI navigation (device-complete)** — gamepads as first-class citizens:
   multi-controller, hotplug, deadzones, triggers, stick-as-dpad; keyboard + mouse.
   Action mapping: named actions → bindings across devices, **rebinding support**,
   bindings persisted in settings. UI navigation core: focus graph (next/prev/activate/
   cancel) driven by gamepad + keyboard + mouse, input routing (UI consumes vs gameplay),
   text input for names. This powers every player-facing menu.
3. **Text & narrative** — FreeType text at any size (crisp hi-res, not bitmap-only),
   typewriter reveal, dialogue box primitives, choice menus. This is what unlocks
   visual novels.
3. **Box2D 2D physics** — dynamic/static/kinematic bodies, sensors (pickups, doors),
   raycasts, queries. Character-friendly.
4. **Save/Load** — the soul of offline play: ECS world snapshot, physics state,
   versioned save slots with migration, corruption detection, AOT-safe binary.
6. **Player UI** — menus/HUD players touch (9-slice panels) built on the nav core.
7. **2D game feel** — camera follow (deadzone + smoothing), screen shake, tweens,
   flipbook sprite animation, y-sorting for top-down, simple particles.
8. **Content iteration** — sprite/tilemap hot-reload from `AmoyFeels.Packs`, data-driven
   prefabs (hand-rolled binary, no reflection).
9. **Ship kit** — per-platform packaging, settings save, crash log, notarization.

## Open questions (for the user)

- Vertical slice for M4: dual-art-style proof (a hi-res VN dialogue scene + a
  pixel-art top-down sandbox) to demonstrate "every art style" with evidence?
- Where the narrative toolkit (dialogue graphs, branching) lives: engine package
  (AmoyFeels.Story) vs game-side.

## Milestone history

- M1: Core, Ecs, Render (Vulkan), Assets, Physics (Jolt), DemoGame — 5 packages, NativeAOT clean
- M2: ImGui overlay + console, Audio, SetGravity — AOT-verified console
- M3: Resize, vsync, textures, AmoyFeels.Packs, AmoyFeels.Net, upstream issues ×3
- M4 (next): the 2D pivot.
