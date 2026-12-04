# NativeAOT: VertexInput.GetFieldLayout reflection is trimmed away — empty vertex layouts, then SIGSEGV in vkCmdBindPipeline (macOS arm64)

**TL;DR:** Under NativeAOT, `VertexInput.GetFieldLayout`'s reflection over the vertex struct's fields is trimmed away, so vertex input state comes out **empty (0 attributes, zero strides)** and the first draw crashes with `SIGSEGV` inside `vkCmdBindPipeline` (MoltenVK). The identical samples run correctly on the managed runtime. Suggested fix: `[DynamicallyAccessedMembers]` annotations on the reflection chain (or a reflection-free layout); workaround for users: build `VkVertexInput*` state explicitly.

## Summary

`Brutal.Vulkan.Abstractions` builds vertex input state by reflecting over the vertex struct's fields (`VertexInput.GetFieldLayout`, `VertexInput.cs:631`, via `Type.GetFields`). Under NativeAOT the trimmer removes the field metadata, reflection returns nothing, and the vertex layout comes out **empty (0 attributes, 0 strides)**. The graphics pipeline is then created with invalid vertex state and drawing with it crashes: `vkCmdBindPipeline` hands MoltenVK a near-null pipeline and the process dies with `SIGSEGV`.

The identical samples run correctly on the managed (non-AOT) runtime. This is the only AOT blocker we hit: `Brutal.Interop` (source-generated marshallers), `Brutal.Memory` and `Brutal.Vulkan` itself all work cleanly under NativeAOT, as do the bundled native libraries (GLFW, shaderc, VMA).

## Environment

| Item | Value |
| --- | --- |
| Affected package | `Ahwoo.Brutal.Vulkan.Abstractions` **2026.10.3** |
| Also exercised | `Ahwoo.Brutal.*` 2026.10.x — Core, Vulkan, Vma, ShaderC, Glfw |
| .NET SDK | 10.0.102 |
| OS | macOS 27.2.1, arm64 (Apple silicon) |
| GPU / Vulkan implementation | Apple M5 (integrated), MoltenVK 1.4.2 + vulkan-loader 1.4.363 (Homebrew) |
| Publish settings | `-c Release -r osx-arm64 -p:PublishAot=true` |

## Reproduction

From a clone of this repository.

### A — minimal, headless repro (empty vertex layout)

1. Publish the abstractions sample as NativeAOT:

   ```sh
   dotnet publish samples/Hello/HelloVulkanAbstractions.cs -c Release -r osx-arm64 -p:PublishAot=true -o out
   ```

2. Run it:

   ```sh
   out/HelloVulkanAbstractions
   ```

### B — crash repro (SIGSEGV in vkCmdBindPipeline)

1. Publish the Vulkan demo as NativeAOT:

   ```sh
   dotnet publish samples/Demo/DemoVulkan.cs -c Release -r osx-arm64 -p:PublishAot=true -o out
   ```

2. Run it:

   ```sh
   out/DemoVulkan
   ```

## Expected vs Actual

### A — empty vertex layout

**Expected:** the vertex input reflects the vertex struct's fields — bindings with real strides and one attribute per field (this is what the managed run prints).

**Actual (AOT):** the layout is empty — no attributes, zero strides:

```
Vertex input: BindingHasZeroStride
  binding 0: stride 0 B, Vertex
  binding 1: stride 0 B, Instance
VertexInputState: 2 bindings, 0 attributes
```

### B — crash

**Expected:** a coloured triangle on a gradient background — this is exactly what the managed run of the identical sample produces.

**Actual (AOT):** the window opens, then the process dies with `SIGSEGV` (exit 139) at the first draw. Full crash evidence below.

## Crash and warning evidence

Crash report (`~/Library/Logs/DiagnosticReports/DemoVulkan-*.ips`):

```
exception: EXC_BAD_ACCESS / SIGSEGV
subtype:   KERN_INVALID_ADDRESS at 0x00000000000005d7

libMoltenVK.dylib   MVKCmdBindGraphicsPipeline::isTessellationPipeline()+4
libMoltenVK.dylib   MVKCommandBuffer::recordBindPipeline(MVKCmdBindPipeline*)+36
libMoltenVK.dylib   MVKCmdBindPipeline::setContent(MVKCommandBuffer*, VkPipeline_T*)+28
libMoltenVK.dylib   vkCmdBindPipeline+292
DemoVulkan          Program.Main.g__Run|0_0+11044
DemoVulkan          Program.Main+64
```

The trim analysis warning. The individual warning is hidden behind the per-assembly summary by default — build with `-p:TrimmerSingleWarn=false` to surface it (the summary alone reads `IL2104: Assembly 'Brutal.Vulkan.Abstractions' produced trim warnings`):

```
Brutal.Vulkan.Abstractions/VertexInput.cs(631): Trim analysis warning IL2070:
Brutal.VulkanApi.Abstractions.VertexInput.<>c.<GetFieldLayout>b__22_0(Type):
'this' argument does not satisfy 'DynamicallyAccessedMemberTypes.PublicFields',
'DynamicallyAccessedMemberTypes.NonPublicFields' in call to
'System.Type.GetFields(BindingFlags)'. The parameter 't' of method
'...GetFieldLayout>b__22_0(Type)' does not have matching annotations.
The source value must declare at least the same requirements as those
declared on the target location it is assigned to.
```

## Diagnosis

`GetFieldLayout(Type type)` (`VertexInput.cs`, called from `For<TVertex>()` → `AddBindingWithAttributes<TVertex>()`) caches, per vertex type, a layout derived from `t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)` plus `FixedPointConversionAttribute` / `VertexFormatAttribute` lookups. Under NativeAOT:

1. The trimmer removes the vertex type's field metadata (the `Type` parameter is unannotated).
2. `GetFields` returns an empty array → `FieldLayout[]` is empty.
3. The vertex input state is built with zero attributes / zero strides (see Repro A).
4. The graphics pipeline is created with that invalid vertex state.
5. `vkCmdBindPipeline` with the resulting pipeline crashes inside MoltenVK (see Repro B).

## Suggested fix

1. **Annotate the reflection chain** — add `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)]` to `GetFieldLayout`'s `Type` parameter and to the `static t =>` lambda parameter in `LayoutCache.GetOrAdd`, and propagate the requirement to the `TVertex`/`T` type parameters of `For<TVertex>()` / `AddBindingWithAttributes<TVertex>()` so callers satisfy it.
2. **Or make the layout reflection-free** — generate the field layout at compile time (source generator) instead of `GetFields`.
3. **Until fixed:** a documentation note that `VertexInput.For<T>()` / `AddBindingWithAttributes<T>()` are not NativeAOT-safe.

## Workaround

### What works

- **Build `VkVertexInput*` state explicitly** (binding/attribute descriptions written by hand) instead of using the reflection helper. That is what we did in our engine, and it is arguably preferable in engine code anyway — explicit control over formats and strides.
- **Stay on the managed runtime (CoreCLR)**, where the reflection works and the samples run correctly — at the cost of shipping decompilable IL.

### What does not work

```sh
-p:TrimmerRootAssembly=Brutal.Vulkan.Abstractions
```

Publishes without the warning surfacing, but the crash is byte-for-byte identical (same fault address `0x5d7`, same frames). Rooting the assembly apparently does not preserve the reflected field metadata, so this is not a usable mitigation.

---

Tested on macOS arm64 only; the diagnosis is platform-independent (it is trimmer behaviour, not MoltenVK-specific), so Windows/Linux NativeAOT builds should show the same empty layout and likely fail earlier or differently at pipeline creation.
