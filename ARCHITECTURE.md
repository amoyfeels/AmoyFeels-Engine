# AmoyFeels Engine — Architecture (code name `Anvil`)

## Layers

    AmoyFeels.DemoGame        integration: loop, wiring, glue conversions (the ONLY place packages meet)
    ┌────────────┬───────────────┬───────────────┐
    AmoyFeels.Core   AmoyFeels.Render    AmoyFeels.Assets    AmoyFeels.Physics
    AmoyFeels.Ecs    (Vulkan)        (glTF/images)   (Jolt)
    └────────────┴───────────────┴───────────────┘
    Ahwoo.Brutal.*  (interop, memory, collections, maths, bindings)

**Hard rule: packages never reference each other** (only `Ahwoo.Brutal.*` NuGets).
Cross-package shapes are duplicated on purpose (`RawMesh` in Assets vs `Mesh` in Render)
and converted in `DemoGame`. This keeps every package independently buildable and
testable, and keeps the seams in one reviewable place.

## The frame (DemoGame)

1. `AppWindow.PollEvents()` — input + close events
2. Fixed-step physics (1/60 accumulator) → `PhysicsWorld.Step`
3. Body transforms → ECS `Transform` components (the physics↔ECS sync)
4. `SystemScheduler.Update` — gameplay systems (e.g. `SpinSystem`)
5. `Renderer.BeginFrame(view, proj)` → `Draw(mesh, model, color)` per `Renderable`
   → `EndFrame()`

## Conventions & decisions (v1)

- **Math**: `Brutal.Numerics` at every boundary (`float2/3/4`, `float4x4`, PascalCase
  fields `X,Y,Z,W`). Quaternion at boundaries = `float4` (x,y,z,w) — decided before
  `floatQuat` was discovered; changing is a mechanical follow-up.
- **Row-vector matrix convention** (v·M, as `Brutal.Numerics`); renderer uploads matrices
  to GLSL as-is (transpose cancels) with a Vulkan clip-space Y-flip baked into projection.
- **AOT-safety is a build invariant**: no reflection (no `GetFields`/`Activator`/STJ
  reflection). `Directory.Build.props` sets `IsAotCompatible=true` so analyzers enforce it.
- **Explicit Vulkan vertex input** (`VkVertexInputBindingDescription` +
  `VkVertexInputAttributeDescription`, stride 48: pos 0 / normal 12 / color 24 / uv 36) because
  the upstream reflection helper breaks under trimming — see `upstream/`.
- **ECS**: sparse-set stores keyed by static generic type ids; `Query<T>(Span<Entity>,
  out int)` is allocation-free and truncates at span length; entity ids are never recycled.
- **Physics**: one `PhysicsWorld` per process (Jolt type registration is process-global).
  `BodyHandle → bodyID` map stays internal; `Body` exposes only `Position/Rotation/IsAwake`.
- **Assets**: glTF scenes are flattened (all triangle primitives, node world transforms
  applied, concatenated) so `RawMesh` is one buffer set; normals are always populated
  (area-weighted smooth normals when the source has none).
- **v1 renderer limits** (accepted per contract): fixed-size window (no swapchain
  rebuild), one pipeline, one frame in flight, lambert shading, `DebugOverlay` is a
  compiling no-op stub (real ImGui needs a Vulkan backend — future work).

## Verification

- Smokes per area (`engine/smoke/`), headless where possible.
- `dotnet publish -p:PublishAot=true` is the AOT gate (DemoGame is the reference target).
- Run-time proven on macOS arm64 (Apple M5, MoltenVK) — see `engine/README.md` for the
  launcher note.

## Future work (ordered)

1. Player UI widgets on the FocusGraph nav core (menus, inventory — gamepad-first)
2. Save/Load: ECS snapshot, versioned slots, corruption-safe (the offline soul)
3. Tilemap layers + autotiling; flipbook animation; camera follow polish; tweens/shake
4. Asset hot-reload from `AmoyFeels.Packs`

Done in milestone 4 (the 2D pivot): style-agnostic sprite renderer (Linear + Nearest
filtering in one frame, layers, pixel-perfect snapping), `AmoyFeels.Input` (gamepads, action
maps + rebinding, FocusGraph UI nav), `AmoyFeels.Text` + `AmoyFeels.Story` (FreeType atlas,
typewriter dialogue), `AmoyFeels.Physics2D` (Box2D: bodies, sensors, raycasts, px→m), and the
two proof scenes (VN dialogue card + pixel sandbox) with an injected-gamepad selftest.
Legacy frozen: 3D mesh path, Jolt, glTF, netcode.

Done in milestone 3: swapchain resize (poll-based rebuild + OutOfDate retry + minimize skip),
vsync control (`vsync on|off`; MAILBOX absent on MoltenVK → honest IMMEDIATE fallback),
textured materials (Texture2D upload + second pipeline, checkerboard ground in DemoGame),
`AmoyFeels.Packs` (ZLib container with CRC + corruption rejection), `AmoyFeels.Net` (RakNet
server/client, localhost echo verified).

Done in milestone 2: real ImGui debug overlay (Vulkan backend via a compatibility
render pass + second dynamic-rendering block), in-game console with `[TerminalAction]`
commands (spawn/gravity/reset/stats/quit, ` toggles, F1 HUD), `PhysicsWorld.SetGravity`,
`AmoyFeels.Audio`. Known quirk: `Brutal.ImGui.Abstractions` terminal float parsing is
culture-sensitive — commands parse numeric tokens with InvariantCulture as a workaround.
