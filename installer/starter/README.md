# AmoyFeels starter

A game is a class. No `Program.cs` — the entry point is generated from `AmoyFeelsStarterGame`.

```bash
dotnet run                                 # play
AMOYFEELS_SHOT=/tmp/shot.png dotnet run    # save a screenshot and exit
```

Needs the .NET 10 SDK + the engine NuGet feed registered (the SDK installer does
that once, as source **`amoyfeels-local`**; otherwise:
`dotnet nuget add source <SDK>/feed --name amoyfeels-local`).

## The three verbs

| Verb | Runs | Put here |
|---|---|---|
| `FixedUpdate(float step)` | 0..n fixed steps per frame (60 Hz) | physics, deterministic sim |
| `Update(TimeInfo time)` | once per frame | game logic |
| `Draw()` | once per frame | all rendering (inside `Begin2D`/`End2D`) |

Order is always: `FixedUpdate → Update → Draw`. The loop is the engine's — you never write it.

## Also here

- `Settings.Toggle()` — the built-in settings screen (F1): window mode, resolution, vsync, audio buses.
- `GameConfig` basics live in `game_config.ini` (created on first run); code defaults are what the first run writes.
- Fonts must be warmed up in `Initialize` (textures can't be created inside an open frame).
- Add engine packages as you need them: `dotnet add package AmoyFeels.Tilemaps`, `AmoyFeels.Physics2D`, `AmoyFeels.Audio`, …

## When the game grows

- Many entities (bullets, particles)? See `docs/guides/PLAIN-VS-ECS.md` — `World` + `QuerySpans` measured 1.5–3.6× faster than plain loops at 50k–500k.
- Shipping hardened builds: `docs/guides/INSTALL.md`.
- Full guides: <https://engine.amoyfeels.com/guides/>
