# Brutal.Gltf is not NativeAOT-compatible (reflection-based System.Text.Json) — request: a source-generated JSON path, or prominent documentation

**TL;DR:** `Brutal.Gltf` parses glTF with reflection-based `System.Text.Json`, which NativeAOT disables — the repository's own samples document this and set `#:property PublishAot=false` to opt out. Engines that ship NativeAOT builds therefore have to keep glTF loading out of the shipping binary. Request: a source-generated `JsonSerializerContext` path (preferred), or prominent README/NuGet documentation of the limitation.

## Summary

`Brutal.Gltf` parses glTF with **reflection-based `System.Text.Json`**, which NativeAOT disables. The repository's own samples document this and opt out of AOT to work around it. For game engines that ship NativeAOT builds (for startup, memory and — importantly for us — reverse-engineering resistance), this means glTF loading cannot be part of an AOT build today.

This is a **feature request / documentation request**, not a bug report: the limitation is documented at the sample level, which we appreciate. We'd love a real fix (a source-generated JSON path) and, until then, more visible documentation (README), because the constraint is easy to miss when consuming only the NuGet packages.

## Environment

| Item | Value |
| --- | --- |
| Affected package | `Ahwoo.Brutal.Gltf` **2026.10.3** |
| .NET SDK | 10.0.102 |
| OS | macOS 27.2.1, arm64 (Apple silicon) |
| Publish settings | `-c Release -r osx-arm64 -p:PublishAot=true` |

## Reproduction

1. Note the samples' own opt-out (see the verbatim comments under **Warning evidence** below).

2. To see the limitation itself, remove the opt-out and publish AOT:

   ```sh
   # delete the "#:property PublishAot=false" line from samples/Hello/HelloGltf.cs, then:
   dotnet publish samples/Hello/HelloGltf.cs -c Release -r osx-arm64 -p:PublishAot=true -o out
   ```

3. Run it:

   ```sh
   out/HelloGltf
   ```

## Expected vs Actual

**Expected (with the workaround):** the sample runs, as it does today with `#:property PublishAot=false`.

**Actual (AOT):** glTF deserialization cannot work — NativeAOT disables reflection-based `System.Text.Json`, which is exactly what the comment warns about. Any engine that publishes AOT therefore has to keep glTF parsing out of the AOT binary.

## Warning evidence: what the samples say (verbatim)

Both glTF samples carry the same comment and opt out of NativeAOT:

`samples/Hello/HelloGltf.cs`, lines 7–9:

```csharp
// Brutal.Gltf uses reflection-based System.Text.Json, which Native AOT (the default for
// file-based apps) disables.
#:property PublishAot=false
```

`samples/Demo/DemoGltfViewer.cs`, lines 15–17 (same comment, same property):

```csharp
// Brutal.Gltf uses reflection-based System.Text.Json, which Native AOT (the default for
// file-based apps) disables.
#:property PublishAot=false
```

Both pin `#:package Ahwoo.Brutal.Gltf@2026.10.3`.

## Diagnosis: why this matters for game engines shipping NativeAOT

NativeAOT is increasingly the shipping configuration for .NET games (fast startup, no JIT hitches, and no decompilable IL in the shipped binary — we use it for anti-reverse-engineering). glTF is the natural asset interchange format for such an engine (and `Brutal.Gltf` + `Brutal.MeshOptimizer` are otherwise an excellent pairing — meshoptimizer is AOT-clean). Today our engine has to **feature-gate glTF loading out of AOT builds**, keeping it as a tooling-side (CoreCLR) capability only. A NativeAOT-compatible `Brutal.Gltf` would let asset loading live in the shipping game.

## Suggested fix (any one would do)

1. **Preferred: a source-generated `JsonSerializerContext`** for the glTF DTOs (`System.Text.Json` source generation) alongside the existing reflection-based path. This is the standard .NET answer for AOT and keeps one DTO model.
2. **Alternatively: a reflection-free minimal glTF reader** for the subset engines actually need (meshes, node transforms, buffer views — as `DemoGltfViewer` walks today), with full DTO parsing kept for tooling.
3. **Minimum: document the limitation prominently** — a note in the README (and the package description/NuGet listing) that `Brutal.Gltf` is not NativeAOT-safe, like the samples already say. Right now the only warning lives in sample source that NuGet consumers never see.

## Workaround

- `#:property PublishAot=false` in file-based apps (exactly what `samples/Hello/HelloGltf.cs` and `samples/Demo/DemoGltfViewer.cs` do), or
- exclude `Brutal.Gltf` / glTF loading from AOT-published builds and keep glTF processing on the managed runtime (tooling, asset cookers), or
- stay on CoreCLR entirely.

---

Thank you for BRUTAL — the samples' honesty about this (and about the general AOT posture) made it straightforward for us to plan around it. A source-generated JSON context would remove the last piece of AOT friction we've hit on the asset side (the other being the `VertexInput` trimming issue, filed separately).
