# The Settings Screen

The engine ships the player-facing settings frontend — a game does **not** build one.

## The whole integration (one line)

```csharp
public sealed class MyGame : Game
{
    protected override void Update(TimeInfo time)
    {
        if (Input.Pressed(Key.F1)) Settings.Toggle();
    }
}
```

`Game.Settings` is engine-owned: auto-created, auto-updated and auto-drawn as an
overlay **over** the game's `Draw` output whenever it is visible. While it is open
the game's `Update` keeps running — check `Settings.Visible` to pause gameplay.

## What is in it (the settings law)

Basic **platform** facts only:

| Control | Values | Effect on Apply |
|---|---|---|
| Window mode | Windowed / Borderless fullscreen | live (window switch) |
| Resolution | 1280 x 720 · 1600 x 900 · 1920 x 1080 · 2560 x 1440 | live (window size) |
| Vsync | On / Off | live |

Feature settings — text speed, volumes, language and friends — are **feature-owned**:
they arrive with their feature and join the screen (or the game's own menu) then.

## Behaviour (the simplest honest thing)

- **Apply** — applies the pending choices live and writes `game_config.ini`
  (the platform config directory AmoyFeels.Settings already uses).
- **Done** — hides the screen and **discards** unapplied changes; the next open
  re-reads the saved config.
- **Esc / gamepad B** — same as Done.

## Navigation

Keyboard and gamepad, via the focus graph (gamepad-first): up/down moves, accept
(A / Enter / Space) activates, the tab order is deterministic —
`Windowed → Borderless fullscreen → 4 resolutions → Vsync → Apply → Done` and wraps.
A mouse works everywhere too.

## The config file

`game_config.ini` — plain `key=value`, tolerant reads (a corrupt line keeps the
default; a missing file is written from the game's ship defaults on first run).
The game's C# constructor values are the *ship defaults*; the file is the
customer's settings surface, not the source.
