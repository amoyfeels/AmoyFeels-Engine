# Spike: Bootsharp × AmoyFeels.Story — WASM story parser (v2 interop decision)

**Verdict: ✅ GO for v2** — with one toolchain caveat (build Release WASM on CI
linux-x64/win-x64 hosts; see Finding 1). The core question — *can real engine C#
run in the browser and in Node with generated typed bindings?* — is **proven**:
the actual `AmoyFeels.Story.DialogueGraph`/`DialogueRunner` (unmodified) parse and
*talk* in both runtimes via generated TS bindings.

## What was built

- `cs/` — `StoryWasm` (net10.0, `browser-wasm`, Bootsharp + `Bootsharp.Inject`):
  exports `StoryApi.parse/validate/playSmoke` over a tiny dialogue DSL, building the
  REAL engine types (`DialogueGraph`, `DialogueRunner`, `Choice`, `DialogueNode`).
  NOTE: `AmoyFeels.Story` has no script parser — the DSL + parser here is
  spike-owned scaffolding; zero engine sources were modified or copied.
- `web/` — Vite + TS page (`index.html`/`main.ts`: textarea + Parse/Validate/PlaySmoke)
  and `smoke.mjs` — the same ES module in Node.

## Evidence

| Metric | Result |
|---|---|
| Debug publish (Mono, cold incl. emscripten) | 47.7 s |
| Release publish, `-p:BsLlvm=false` (trimmed Mono) | 8.7 s |
| Boot (Node, release) | **90 ms** (debug: 131 ms) |
| Payload: `dotnet.native.wasm` | 2,931 KB raw / **1,159 KB gzip** |
| Payload: `_framework` (runtime + 12 managed assemblies) | 5.7 MB total |
| JS glue (`bin/bootsharp`, incl. `.d.ts`) | 3.4 MB |
| Node smoke | ✅ `StoryWasmSmoke OK` — 4 nodes parsed, choices/links correct, negative case errors clean, `DialogueRunner` typewriter ran in WASM ("Halt! Who goes there" after 0.5 s) |
| Web (`vite build` + `vite preview` + curl) | ✅ 446 ms build, HTTP 200 shell |
| Engine source adaptations | **ZERO** (reflection-free rule paid off — no trimming traps) |
| Binding type mapping | Flawless: DTO classes → TS interfaces, camelCase members, arrays, nullable strings; C# exceptions surface with C# stack traces in JS |

## Findings (the spike's real payload)

1. **NativeAOT-LLVM cannot build on an Apple Silicon host (Bootsharp 0.9.0).**
   Its vendored toolchain maps host tools for `win-x64` and `linux-x64` only
   (`Bootsharp.targets`; `osx-arm64` absent from `runtime.json`), and
   `runtime.osx-arm64.Microsoft.DotNet.ILCompiler.LLVM` is **not published** on
   nuget.org, `dotnet-experimental`, `dotnet10`, `dotnet-eng`, `dotnet-public` or
   `dotnet10-transport`. ⇒ Release/LLVM WASM builds must run on CI **linux-x64/win-x64**
   runners (our ship-kit matrix already builds per-OS). On a Mac: use `Debug`, or
   `Release -p:BsLlvm=false` (trimmed Mono — measured above). This is exactly why
   the verdict is "GO with the CI caveat".
2. **`wasm-tools` workload required** (and needs a writable SDK dir —
   `dotnet workload restore --project …` from a user-local `~/.dotnet` SDK when the
   system SDK is root-owned).
3. **Class-module exports need `Bootsharp.Inject`** + `.AddSingleton<StoryApi>()` +
   `.RunBootsharp()` in `Main`; without it the generated wrapper's static handler is
   null and every call NREs (`Arg_NullReferenceException`).
4. **Module namespaces are reached via the package `"./*"` subpath**, not the root:
   `import { StoryApi } from "story-wasm/amoy-feels/spike/story-wasm"` —
   kebab-cased assembly path, WITHOUT the `.g` suffix (the export map appends
   `.g.mjs`). The generated `modules/index` currently re-exports nothing
   (prerelease quirk worth watching).
5. Binaryen (`wasm-opt` on PATH) is optional; without it Release logs a warning and
   skips one optimization pass.
6. Errors across the boundary are real C# exceptions with C# stacks — good DX.

## Reproduce

```sh
# needs: dotnet SDK 10 + wasm-tools workload, node
dotnet publish cs -c Debug            # or -c Release -p:BsLlvm=false on macOS
cd web && npm install && node smoke.mjs
npm run build && npm run preview      # the textarea page
```

Recommended v2 shape (from the parent's decision): keep the panel host-first
(Svelte ⇄ ASP.NET), and compile pure-logic packages (Story, Settings, Pathfinding
preview) to WASM with Bootsharp **built on CI linux-x64** — the exact Naninovel
editor pattern, now validated on our own code.
