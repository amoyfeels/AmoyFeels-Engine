# AmoyFeelsGame

A game is a class. No `Program.cs` — the entry point is generated from `AmoyFeelsGame`.

```bash
dotnet run                                 # play
AMOYFEELS_SHOT=/tmp/shot.png dotnet run    # save a screenshot and exit
```

## The three verbs

| Verb | Runs | Put here |
|---|---|---|
| `FixedUpdate(float step)` | 0..n fixed steps per frame (60 Hz) | physics, deterministic sim |
| `Update(TimeInfo time)` | once per frame | game logic |
| `Draw()` | once per frame | all rendering (inside `Begin2D`/`End2D`) |

Order is always: `FixedUpdate → Update → Draw`. The loop is the engine's — you never write it.

## Also here

- `Settings.Toggle()` — the built-in settings screen (F1): window mode, resolution, vsync.
- `GameConfig` basics live in `game_config.ini` (created on first run); code defaults are what the first run writes.
- Fonts must be warmed up in `Initialize` (textures can't be created inside an open frame).

## When the game grows

- Many entities (bullets, particles)? See `docs/guides/PLAIN-VS-ECS.md` — `World` + `QuerySpans` measured 1.5–3.6× faster than plain loops at 50k–500k.
- More docs: `https://engine.amoyfeels.com/guides/`
