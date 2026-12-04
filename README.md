# AmoyFeels Engine

A small 2D game engine foundation for **offline single-player games**, built on the
[BRUTAL](../README.md) framework (`Ahwoo.Brutal.*` NuGet packages) — sprites, tilemaps
and 2D physics, no 3D, no netcode. (Code name: `Anvil`.)
See `ROADMAP.md` for the decided direction and `ARCHITECTURE.md` for the design.

**Design rule: AOT-safe by construction.** No reflection anywhere in engine code, so the
whole engine ships as native binaries (`dotnet publish -p:PublishAot=true`) — fast startup,
no JIT, and no decompilable IL (see `upstream/` for why that rule exists).

## Quick start

```sh
# The full engine demo: boxes falling on a plane (ECS + Jolt + Vulkan + camera)
cd engine/src/AmoyFeels.DemoGame
../../with-vulkan.sh dotnet run          # launcher adds the Vulkan loader path (Apple silicon)

# Headless smokes (CI-friendly, no window)
dotnet run ../../smoke/CoreEcsSmoke.cs       # ECS world + systems
dotnet run ../../smoke/AssetsPhysicsSmoke.cs # glTF + texture + Jolt
```

Keys 1/2 switch between the 🎭 VN dialogue card and the 🗺️ pixel sandbox. Esc quits the demo. Press ` for the in-game console (spawn, gravity, reset, vsync, stats, quit), F1 toggles the HUD. The window is resizable (swapchain rebuilds live). On Linux/Windows `dotnet run` works without the launcher
(the launcher only fixes a dyld search-path quirk on macOS Apple silicon — see its header).

## Packages

| Package | What it is | Built from |
|---|---|---|
| `AmoyFeels.Core` | Game loop, `AppWindow` (GLFW), `InputState`, `TimeInfo`, `Log`, `Transform` | Brutal.Core/Glfw/Logging |
| `AmoyFeels.Ecs` | `World`, `Entity`, struct components, `ISystem`, `SystemScheduler` (sparse sets, allocation-free queries) | Brutal.Collections |
| `AmoyFeels.Render` | Vulkan 1.3 renderer: 2D sprite batch (dual filter modes, layers, pixel-perfect), legacy 3D path, resize, vsync, textures, ImGui overlay | Brutal.Vulkan/Vma/ShaderC |
| `AmoyFeels.Input` | `InputHub` (gamepads + hotplug), `ActionMap` (rebinding, persisted), `FocusGraph` (UI nav) | Brutal.Glfw |
| `AmoyFeels.Text` | `FontAtlas` (FreeType bake), `TextLayout` (wrap, quads) | Brutal.FreeType (natives) |
| `AmoyFeels.Story` | VN dialogue: `DialogueGraph`, `DialogueRunner` (typewriter, choices) | — |
| `AmoyFeels.Assets` | glTF → `RawMesh`, image → `RawTexture` (legacy — 3D era) | Brutal.Gltf/MeshOptimizer/Stb |
| `AmoyFeels.Physics2D` | `PhysicsWorld2D`: boxes/circles, sensors, raycasts, px→m conversion | Brutal.Box2D |
| `AmoyFeels.Physics` | Jolt 3D (legacy — frozen with the 3D era) | Brutal.Jolt |
| `AmoyFeels.Audio` | `AudioPlayer`: tones, WAV, 3D listener | Brutal.OpenAl |
| `AmoyFeels.Packs` | `PackWriter`/`PackReader`: ZLib asset container (CRC + name table) | Brutal.ZLib (natives) |
| `AmoyFeels.Net` | `NetServer`/`NetClient`: reliable messaging, localhost echo-tested | Brutal.RakNet |
| `AmoyFeels.DemoGame` | The 2D proof scenes: 🎭 VN dialogue card + 🗺️ pixel sandbox (keys 1/2) | — |

## NativeAOT (anti-reverse-engineering)

```sh
dotnet publish engine/src/AmoyFeels.DemoGame -c Release -r osx-arm64 -p:PublishAot=true -o out
./with-vulkan.sh out/AmoyFeels.DemoGame
```

Known upstream limitations (details and reports in `upstream/`):

1. **`Brutal.Vulkan.Abstractions` `VertexInput` reflection helper** is trimmed away under
   NativeAOT (empty vertex layouts → SIGSEGV in `vkCmdBindPipeline`). `AmoyFeels.Render`
   therefore builds `VkVertexInput*` state explicitly — never call `VertexInput.For<T>()`
   in AOT builds.
3. **`Ahwoo.Brutal.ZLib` ships natives only** (no managed compression API) — `AmoyFeels.Packs`
   carries a minimal AOT-safe `LibraryImport("zlib")` layer (compress2/uncompress + managed
   CRC-32) to fill the gap.
4. **`Ahwoo.Brutal.FreeType` is also natives-only** — `AmoyFeels.Text` carries its own minimal
   AOT-safe `LibraryImport("freetype")` layer (see FreeTypeNative.cs for the struct-alignment
   ABI notes).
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
      src/AmoyFeels.*/       one package per folder (own .csproj, own NuGet pins)
      smoke/             single-file smoke programs, one per area
      upstream/          ready-to-file issue reports for BRUTAL
