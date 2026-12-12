# No Brutal — the boundary law

Your game's code never names **Brutal** (the low-level framework under the engine).
The vocabulary is AmoyFeels's alone:

```csharp
using AmoyFeels;
using AmoyFeels.Numerics;   // float2, float3, float4, float4x4, int2
using AmoyFeels.Render;
// ... and never `using Brutal...` — it fails to compile.
```

Architecture: **Your game ↔ AmoyFeels ← Brutal.** Brutal is engine plumbing —
the engine compiles against it; games speak AmoyFeels types (and `Key`,
`MouseButton`, `PixelFormat`, `PresentMode`-class enums where the raw framework
types used to leak).

## Three enforcement levels

| Level | Mechanism | Catches |
|---|---|---|
| **1. Source** | every engine file speaks `AmoyFeels.Numerics`; Brutal appears only at engine seams (Glfw/Vulkan/Jolt/OpenAL call sites), never in a public signature | reviewable by eye |
| **2. API smoke** | `smoke/cpu/ApiBoundarySmoke.cs` reflects the **public surface of every `AmoyFeels.*` assembly** and fails on any parameter/return/field/property whose type lives in a `Brutal.*` assembly | enforced on every gauntlet + CI run |
| **3. Packaging** | every engine csproj marks its `Ahwoo.Brutal.*` dependencies `PrivateAssets="compile"` — COMPILE assets never flow to package consumers (runtime assets still flow, so the native dylibs ship) | a NuGet consumer literally cannot `using Brutal...` |

## The plumbing exception (documented, counted)

`AmoyFeels.Numerics` carries implicit/explicit **conversion operators** that
bridge to the Brutal math types (identical layout; field-copy conversions). They
are engine plumbing: consumers cannot invoke them (naming the Brutal side needs
an assembly that never reaches them — level 3). `ApiBoundarySmoke` exempts and
*counts* these `op_*` members; everything ordinary is audited.

## Notes for engine developers

- The GLFW seam (`AppWindow.Native`) is `internal`; engine assemblies unwrap it
  via `InternalsVisibleTo`. Games use `RequestClose()`, `SetVisible()`,
  `FramebufferSize`.
- `KeyMap` (Core, internal) converts `Key` ↔ `GlfwKey` at the seam.
- Raw byte casts of math types remain valid: `AmoyFeels.Numerics` layouts mirror
  the Brutal ones exactly (GPU uploads rely on this).
