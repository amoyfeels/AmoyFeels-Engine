# Audio mixer

One tree under `Master`. Every sound plays into a bus; every bus multiplies its
gain up the chain — `Master` is the base that scales everything.

```csharp
using AmoyFeels;

public class NightShiftish : Game
{
    private Bus _steps = null!, _sfx = null!, _music = null!;

    public NightShiftish() : base("Night Shiftish", 1280, 720) { }

    protected override void Initialize()
    {
        _sfx = Audio.CreateBus("sfx");               // under Master
        _steps = Audio.CreateBus("steps", _sfx);     // under sfx — any depth
        _music = Audio.CreateBus("music");

        var coin = Sound.Load("assets/coin.wav");
        Audio.Play(coin, _steps);                     // plays into the leaf

        Audio.AddDuck(_steps, _music, 0.5f);          // footsteps halve the music

        _music.Gain = 0.4f;                           // live — reaches what is playing
        _sfx.Mute = true;                             // silences the whole subtree
    }

    protected override void Update(TimeInfo time) { }

    protected override void Draw() { }
}
```

## The tree

| Member | Meaning |
|---|---|
| `Audio.Master` | the base — unremovable; every gain multiplies through it |
| `Audio.CreateBus(name, parent?)` | a bus, any depth; parent defaults to `Master` |
| `Audio.FindBus(name)` | look one up by name |
| `bus.Gain` | 0..1, live: playing sounds on the subtree hear it at once |
| `bus.Mute` | zeroes the **subtree** — muting `sfx` silences `steps` too |
| `bus.Solo` | silences everything outside solo'd chains (mute wins over solo) |
| `bus.EffectiveGain` | the chain product × ducking, cached — read-only |
| `Audio.AddDuck(from, to, factor)` | while `from` plays, `to` drops to `factor` |

Effective gain of a play = `gain × bus.EffectiveGain`. The chain is
`clip × leaf × …every parent… × Master`, so one `Master.Gain = 0` silences the
game and one subtree mute silences one corner of it.

## Sound policy — bring whatever you like

The engine decodes what you bring and only *recommends* defaults. Say nothing
and the extension decides; say `SoundLoad.Stream` and you win — always.

| File | Default | Typical use |
|---|---|---|
| `.wav`, `.adpcm` | `SoundLoad.OnLoad` | short sfx — decoded once, played instantly |
| `.opus`, `.ogg`, `.mp3` | `SoundLoad.Stream` | music, ambience, long voice |
| anything else | `SoundLoad.OnLoad` | — |

```csharp
var blip = Sound.Load("blip.wav");                    // on-load (default)
var theme = Sound.Load("theme.opus", SoundLoad.Stream); // your call wins
Sound.DefaultPolicyFor("theme.opus");                   // → SoundLoad.Stream
```

On-load keeps decoded PCM ready (zero decode at play, costs RAM); streaming
feeds the decoder as it plays (constant tiny RAM). Mono files also work — if
you ever add 3D positioning, mono is what spatial wants; stereo is fine for
music. Sample rate is yours to choose; it is a style decision.

## Persistence — `[mixer]`

The mixer is game state, so it rides the game's settings file, not the window
config (see [Settings screen](SETTINGS-SCREEN.md)):

```ini
[mixer]
gain.steps = 0.6
mute.music = 1
```

Bind a whole tree to a settings store with `SettingsAppliers.BindMixer(audio,
store)` — unknown keys are left untouched, and a fresh boot restores the last
mix.

## What lives underneath

Playback is OpenAL (sound voices) with SDL_mixer decoding files. Neither needs
your attention — but one honest note: an FMOD binding exists upstream in the
framework; the engine itself speaks OpenAL/SDL. When per-bus effects arrive
(reverb, lowpass), they come as OpenAL Soft aux sends — the `Bus` shape is
already waiting for them.
