# Anvil Engine

A small 2D game engine foundation for **offline single-player games**, built on the
[BRUTAL](../README.md) framework (`Ahwoo.Brutal.*` NuGet packages) — sprites, tilemaps
and 2D physics, no 3D, no netcode. Working name — rename is a find/replace on `Anvil`.
See `ROADMAP.md` for the decided direction and `ARCHITECTURE.md` for the design.

**Design rule: AOT-safe by construction.** No reflection anywhere in engine code, so the
whole engine ships as native binaries (`dotnet publish -p:PublishAot=true`) — fast startup,
no JIT, and no decompilable IL (see `upstream/` for why that rule exists).

## Quick start

```sh
# The full engine demo: boxes falling on a plane (ECS + Jolt + Vulkan + camera)
cd engine/src/Anvil.DemoGame
../../with-vulkan.sh dotnet run          # launcher adds the Vulkan loader path (Apple silicon)

# Headless smokes (CI-friendly, no window)
dotnet run ../../smoke/CoreEcsSmoke.cs       # ECS world + systems
dotnet run ../../smoke/AssetsPhysicsSmoke.cs # glTF + texture + Jolt
```

Esc quits the demo. Press ` for the in-game console (spawn, gravity, reset, vsync, stats, quit), F1 toggles the HUD. The window is resizable (swapchain rebuilds live). On Linux/Windows `dotnet run` works without the launcher
(the launcher only fixes a dyld search-path quirk on macOS Apple silicon — see its header).

## Packages

| Package | What it is | Built from |
|---|---|---|
| `Anvil.Core` | Game loop, `AppWindow` (GLFW), `Input`, `TimeInfo`, `Log`, `Transform` | Brutal.Core/Glfw/Logging |
| `Anvil.Ecs` | `World`, `Entity`, struct components, `ISystem`, `SystemScheduler` (sparse sets, allocation-free queries) | Brutal.Collections |
| `Anvil.Render` | Vulkan 1.3 renderer: dynamic rendering, depth, VMA buffers, runtime GLSL→SPIR-V, `Camera`, `Mesh`, lambert | Brutal.Vulkan/Vma/ShaderC |
| `Anvil.Assets` | glTF → `RawMesh`, image → `RawTexture` | Brutal.Gltf/MeshOptimizer/Stb |
| `Anvil.Physics` | `PhysicsWorld`: static/dynamic boxes, step, gravity, body transforms | Brutal.Jolt |
| `Anvil.Audio` | `AudioPlayer`: tones, WAV, 3D listener | Brutal.OpenAl |
| `Anvil.Packs` | `PackWriter`/`PackReader`: ZLib asset container (CRC + name table) | Brutal.ZLib (natives) |
| `Anvil.Net` | `NetServer`/`NetClient`: reliable messaging, localhost echo-tested | Brutal.RakNet |
| `Anvil.DemoGame` | The integration layer — all of the above wired into a playable loop | — |

## NativeAOT (anti-reverse-engineering)

```sh
dotnet publish engine/src/Anvil.DemoGame -c Release -r osx-arm64 -p:PublishAot=true -o out
./with-vulkan.sh out/Anvil.DemoGame
```

Known upstream limitations (details and reports in `upstream/`):

1. **`Brutal.Vulkan.Abstractions` `VertexInput` reflection helper** is trimmed away under
   NativeAOT (empty vertex layouts → SIGSEGV in `vkCmdBindPipeline`). `Anvil.Render`
   therefore builds `VkVertexInput*` state explicitly — never call `VertexInput.For<T>()`
   in AOT builds.
3. **`Ahwoo.Brutal.ZLib` ships natives only** (no managed compression API) — `Anvil.Packs`
   carries a minimal AOT-safe `LibraryImport("zlib")` layer (compress2/uncompress + managed
   CRC-32) to fill the gap.
2. **`Brutal.Gltf` uses reflection-based `System.Text.Json`** — samples disable AOT for it
   (`#:property PublishAot=false`). Keep glTF loading tooling-side or feature-gate it out
   of AOT builds. Everything else (Stb, MeshOptimizer, Jolt, Vulkan, GLFW) is AOT-clean.

## Shipping a game on this stack

BRUTAL's licence (MIT-based + attribution) applies to your shipped game: credits notice,
BRUTAL logo before gameplay, ship `NOTICE.txt` (waivers available). See the root
`LICENSE.txt` / `CONTRIBUTING.md`.

## Layout

    engine/
      CONTRACT.md        the interface contract packages were built against
      src/Anvil.*/       one package per folder (own .csproj, own NuGet pins)
      smoke/             single-file smoke programs, one per area
      upstream/          ready-to-file issue reports for BRUTAL
