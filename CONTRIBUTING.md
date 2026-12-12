# Contributing to AmoyFeels Engine

PRs, issues, and patches are welcome — the engine improves fastest when everyone
drives in the same direction.

## The rules of the road

1. **Contributor grant** — by submitting a contribution you grant the project
   owner a perpetual, irrevocable, worldwide, royalty-free, sublicensable
   license to use, modify, and relicense your contribution for any purpose, and
   confirm you have the right to do so. You keep ownership of your work.
   (This is what keeps the engine coherent and shippable — see `LICENSE.md` §6.)
2. **Reciprocity** — if you maintain a fork with engine Modifications, publish
   them (PR upstream preferred) within 30 days of using or distributing them —
   `LICENSE.md` §5. Every fork must also improve AmoyFeels.
3. **Keep the gates green** — the smoke suites (`smoke/cpu/*.cs` and `smoke/gpu/*.cs`) are the contract:
   run what you touch (`dotnet run smoke/cpu/X.cs`), and `./build/check-pack-list.sh`
   if you add a package. New public API needs XML doc comments (the docs site is
   generated from them) and, where practical, a smoke.
4. **House style** — AOT-safe, zero reflection in `src/` packages, small focused
   commits with clear messages, invariant-culture formatting for any
   user/agent-visible string.
5. **Scope** — one concern per PR; larger designs (new packages, new tools) are
   best opened as an issue first.

## Getting set up

```bash
dotnet build AmoyFeels.slnx      # or per-project
./build/with-natives.sh dotnet run smoke/cpu/CoreEcsSmoke.cs   # the CI's own path
```

`RELEASING.md` documents the full pre-release gate if you're touching
packaging.
