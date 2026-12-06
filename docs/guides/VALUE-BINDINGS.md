# Value bindings

`Value<T>` is one type: a value that tells you when it changes. Widgets bound
to it update themselves — no hand-written refresh code anywhere.

```csharp
using AmoyFeels;

public class Scoreboard : Game
{
    private readonly Value<int> _score = new(0);

    public Scoreboard() : base("Scoreboard", 640, 360) { }

    protected override void Initialize()
    {
        var label = new UiLabel();
        label.BindText(_score);                      // label follows the value
        // (naming aside: the accessor is Current — a member can't share its
        //  type's name in C#, so v.Score reads as v.Current)
    }

    protected override void Update(TimeInfo time)
    {
        if (Input.Pressed(Key.Space))
            _score.Current++;                        // label redraws itself
    }

    protected override void Draw() { }
}
```

## The one law

**Setting a value fires nothing when the value did not change.** Same value →
no event. That is the whole trick behind "change when value changed" — listeners
run on real changes only, and cheap equality checks keep hot loops quiet.

## The surface

| Member | Meaning |
|---|---|
| `Value<T>(T initial)` | start with a value |
| `.Current` | read or write; a *new* value notifies listeners |
| `.Changed(Action<T>)` | subscribe — returns `IDisposable`; dispose it and that listener never fires again |
| `.BindTo(other)` | two-way bind: both stay equal from either side |

```csharp
var volume = new Value<float>(1f);
using var sub = volume.Changed(v => Console.WriteLine($"now {v}"));
volume.Current = 0.5f;      // prints "now 0,5"
volume.Current = 0.5f;      // silent — the value did not change

var settingsVsync = new Value<bool>(false);
var toggle = new UiButton();
toggle.BindToggle(settingsVsync);   // button shows AND writes the value
```

Equality is `EqualityComparer<T>.Default` — values and strings just work;
reference types compare by reference (pass a comparer if you need otherwise).
Listeners run synchronously on the setting thread (the game loop is
single-threaded — nothing to guard against there), and a listener that sets
other values cascades until the chain ends. A circular cascade throws loudly at
depth 32 rather than spinning forever.

## Widgets that bind

| Binding | Direction |
|---|---|
| `UiLabel.BindText(Value<string>)` | value → widget |
| `UiButton.BindText(Value<string>)` | value → widget |
| `UiButton.BindToggle(Value<bool>)` | both |
| `UiSlider.BindValue(Value<float>)` | both — drag the slider, the value moves; set the value, the slider follows |

At bind time the widget adopts the value's current state; afterwards every real
change flows. The [settings screen](SETTINGS-SCREEN.md) runs its vsync control
this way — three manual refresh sites became zero.

## When to reach for it

Labels that follow state, sliders bound to settings, toggles that write config —
anything that used to be "set the text again every frame". If a value never
needs to announce itself, a plain field is still the right tool.
