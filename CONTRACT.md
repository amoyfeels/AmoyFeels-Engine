# AmoyFeels Engine — Interface Contract (v1)

Product name **AmoyFeels Engine** (code name `Anvil`; renamed 2026-12-04). Built on `Ahwoo.Brutal.*`
NuGet packages. .NET 10, `net10.0`, `AllowUnsafeBlocks=true`, nullable enable.

## Hard rules (every package)

1. **No cross-references between AmoyFeels packages except where stated.** Each package
   references ONLY `Ahwoo.Brutal.*` NuGet packages. All glue lives in `AmoyFeels.DemoGame`.
2. **AOT-safe by construction**: no reflection (`GetFields`, `Activator`,
   reflection serializers). This engine must survive `dotnet publish -p:PublishAot=true`.
   Known upstream trap: `Brutal.Vulkan.Abstractions` `VertexInput.GetFieldLayout` reflection
   helper breaks under trimming — do NOT use it; build vertex input state explicitly.
3. Math types come from `Brutal.Numerics`: `float2`, `float3`, `float4`, `float4x4`, `int2`.
   Quaternions = `float4` (x,y,z,w). No other math types at package boundaries.
4. Samples under `samples/` are the reference implementations — read them, don't edit them.
5. Package versions: copy the exact `#:package Ahwoo.Brutal.X@...` pins from the relevant
   sample files' headers.

## Package specs

### AmoyFeels.Core (refs: Brutal.Core, Memory, Collections, Strings, Numerics, Logging, Glfw)
- `static class AmoyFeels.Log { Info/Warn/Error(string) }` — wraps Brutal.Logging categories.
- `struct AmoyFeels.TimeInfo { float Delta; float Total; int Frame; }`
- `sealed class AmoyFeels.AppWindow : IDisposable` — wraps `GlfwWindow`:
  `AppWindow(string title, int2 size)`, `bool ShouldClose`, `void PollEvents()`,
  `event Action<GlfwKey,int,int,int,int>? OnKey`, `int2 Size { get; }`,
  `GlfwWindow Native { get; }` (exposed for the renderer's surface creation).
  GLFW_NO_API client API. (Ref: samples/Hello/HelloGlfw.cs)
- `static class AmoyFeels.Input { bool IsKeyDown(GlfwKey); float2 MousePosition; }`
- `struct AmoyFeels.Transform { float3 Position; float4 Rotation; float3 Scale;
  float4x4 LocalToWorld(); }` (TRS composition; hand-roll matrix math if
  Brutal.Numerics lacks helpers).

### AmoyFeels.Ecs (refs: Brutal.Core/Memory/Collections/Numerics + its own)
- `struct AmoyFeels.Ecs.Entity { int Id; }` (0 = invalid)
- `sealed class AmoyFeels.Ecs.World`:
  `Entity Create()`, `void Destroy(Entity)`, `bool IsAlive(Entity)`,
  `void Add<T>(Entity, T) where T : struct`, `ref T Get<T>(Entity) where T : struct`,
  `bool TryGet<T>(Entity, out T) where T : struct`, `void Set<T>(Entity, T)`,
  `bool Has<T>(Entity)`, `void Remove<T>(Entity)`,
  `void Query<T>(Span<Entity> results, out int count) where T : struct` (or an
  enumerable equivalent; plain managed storage is fine — NativeList optional).
- `interface ISystem { void Update(World world, in TimeInfo time); }`
- `sealed class SystemScheduler { void Add(ISystem); void Update(World, in TimeInfo); }`

### AmoyFeels.Render (refs: Brutal.Glfw, Vulkan, Vulkan.Vma, ShaderC, Numerics, Logging)
- `sealed class Mesh { float3[] Positions; float3[] Normals; float4[] Colors; uint[] Indices; }`
- `sealed class Camera { float3 Position; float3 Target; float4x4 View();
  float4x4 Projection(float aspect); }` (perspective + lookAt, hand-rolled ok)
- `sealed class Renderer : IDisposable`:
  `Renderer(AmoyFeels.AppWindow)` — ctor takes the Core window (dependency direction:
  Render may reference AmoyFeels.Core? NO — see hard rule 1: instead take the
  `GlfwWindow` object from Ahwoo.Brutal.Glfw directly:
  `Renderer(GlfwWindow window)`), `void BeginFrame(float4x4 view, float4x4 proj)`,
  `void Draw(Mesh mesh, float4x4 model, float4 color)`, `void EndFrame()`.
  Internals: Vulkan 1.3, dynamic rendering, depth buffer, VMA buffers, shaders are
  embedded GLSL compiled at runtime with ShaderC. **Vertex input state must be built
  as explicit `VkVertexInputAttributeDescription[]` — never the reflection helper.**
  Fixed-size window is acceptable for v1 (like DemoVulkan).
- `sealed class DebugOverlay : IDisposable` — optional best-effort ImGui overlay
  (ref: samples/Hello/HelloImGui.cs, samples/Demo/DemoImGui.cs). Must compile; wiring
  is the demo's choice.
- Smoke: `engine/smoke/RenderTriangleSmoke.cs` — coloured triangle window (DemoVulkan clone).
  Note in its header: run via `../../with-vulkan.sh dotnet run RenderTriangleSmoke.cs`
  (GLFW/dyld Vulkan-loader quirk on Apple silicon).

### AmoyFeels.Assets (refs: Brutal.Gltf, MeshOptimizer, Texture, Stb, Ktx, Numerics, Logging)
- `struct RawMesh { float3[] Positions; float3[] Normals; float4[] Colors; uint[] Indices; }`
  (kept independent of AmoyFeels.Render.Mesh on purpose — DemoGame copies between them)
- `static class GltfLoader { RawMesh LoadMesh(string path); RawMesh LoadMeshFromText(string gltfJson); }`
  (Brutal.Gltf parse + meshoptimizer vertex-cache optimisation where applicable)
- `struct RawTexture { int Width; int Height; byte[] Rgba; }`
- `static class TextureLoader { RawTexture Load(string path); }` (Brutal.Stb / Texture)

### AmoyFeels.Physics (refs: Brutal.Jolt, Numerics, Logging)
- `struct BodyHandle { int Id; }`
- `struct Body { float3 Position; float4 Rotation; bool IsAwake; }`
- `sealed class PhysicsWorld : IDisposable`:
  `BodyHandle AddStaticBox(float3 pos, float3 halfExtents)`,
  `BodyHandle AddDynamicBox(float3 pos, float3 halfExtents, float mass)`,
  `void Step(float dt)`, `bool TryGetBody(BodyHandle, out Body)`.
  (Ref: samples/Hello/HelloJolt.cs)

### AmoyFeels.DemoGame (parent/integration — refs everything above)
Wires: window + loop + ECS (Transform components) + physics step → transform sync +
renderer draws coloured boxes/ground + camera + optional HUD.

## Layout

    engine/
      CONTRACT.md
      src/AmoyFeels.Core/        src/AmoyFeels.Ecs/       src/AmoyFeels.Render/
      src/AmoyFeels.Assets/      src/AmoyFeels.Physics/   src/AmoyFeels.DemoGame/
      smoke/                 (file-based smoke apps, one per area)
      upstream/              (bug report for BRUTAL)
