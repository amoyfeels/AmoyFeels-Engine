# native/ — third-party native libraries per RID

```
native/
├── osx-arm64/    linux-x64/    win-x64/      ← usually EMPTY (see below)
├── linux-arm64/  win-arm64/                  ← the gap these dirs exist for
└── licenses/                                  ← license texts for every vendored binary
```

## Why this exists

The engine's game binaries P/Invoke third-party natives (meshoptimizer, Box2D,
FreeType, SDL3_mixer, RakNet, …). Three sources feed them, in precedence order:

1. **`native/<rid>/`** (this tree) — vendored binaries, first-wins.
2. **the NuGet cache** — `*.native` companion packages ship `runtimes/<rid>/native`
   for `osx-arm64`, `linux-x64`, `win-x64` (discovered by `build/with-natives.sh`).
3. **the system loader** — fallback only.

`build/publish-matrix.sh` copies 1+2 **beside the game binary** at publish time
(NativeAOT self-contained output does not embed OS shared libraries). At dev/smoke
time, `build/with-natives.sh` puts the same dirs on the loader path instead.

## The arm64 gap (why the tree isn't empty forever)

Upstream's native packages cover only x64 + osx-arm64. For `linux-arm64` /
`win-arm64` the CI workflow's **`natives` job** builds the permissive C/C++
libraries from pinned upstream release tags and uploads them as artifacts.

**Consume loop** (RELEASING.md §4):
1. download `amoyfeels-natives-<rid>` from the CI run,
2. unpack into `native/<rid>/`,
3. commit it here (binaries + their `licenses/` texts) — or leave it CI-fetched
   per release; both are honest as long as artifacts carry the licenses.

Not yet built for arm64 (their smokes skip-with-note on those runners):
SDL3, SDL3_mixer, RakNet, OpenAL — documented follow-ups.

## Licensing

Every binary placed in this tree MUST ship its license text in `licenses/`.
Current texts (also passed through in THIRD-PARTY.md): meshoptimizer (MIT),
Box2D (MIT), FreeType (FTL/GPL dual — FTL text in `licenses/FTL.txt`). The
NuGet-sourced natives carry upstream notices inside their packages
(`LICENSES/BRUTAL-*-THIRD-PARTY-NOTICES.txt`), copied here for the big three.
