# Plain classes or ECS?

Both ride the same loop — the only question is how you store your things. A game
is a `Game` class either way ([no `Program.cs`](NO-PROGRAM-CS.md)); plain classes
are lists of structs, ECS is the same structs in shared columns you sweep.

**One rule of thumb — measured, not guessed** (scorecard: `smoke/cpu/LoopEcsStressSmoke.cs`):

| Things updated per frame | Use | Why (entity-updates/second, same machine, same math) |
|---|---|---|
| up to ~10,000 | **plain classes** | plain wins outright at small scale (606M vs 342M) |
| tens of thousands | either | plain stays fine; ECS becomes competitive |
| 50,000+ | **ECS** | `QuerySoa` + SIMD is **1.5–1.8× faster** at 50k–250k, **3.6× faster** at 500k |
| growing / composed things | **ECS** | speed is free and composition scales |

Run the scorecard yourself: `dotnet run smoke/cpu/LoopEcsStressSmoke.cs`. It is a test,
not a marketing page.

## Sample A — plain classes (start here)

```csharp
using AmoyFeels;

public class EnemiesPlain : Game
{
    public EnemiesPlain() : base("Plain", 1280, 720) { }

    private struct Enemy { public float X, Y, Vx, Vy; }
    private Enemy[] _enemies = [];

    protected override void Initialize()
    {
        _enemies = new Enemy[10_000];
        for (int i = 0; i < _enemies.Length; i++)
            _enemies[i] = new Enemy { X = i % 1000, Y = i % 500, Vx = 1f, Vy = 0.5f };
    }

    protected override void Update(TimeInfo time)
    {
        for (int i = 0; i < _enemies.Length; i++)
        {
            _enemies[i].X += _enemies[i].Vx * time.Delta;
            _enemies[i].Y += _enemies[i].Vy * time.Delta;
        }
    }

    protected override void Draw() { }
}
```

That is the whole game. Clear, fast, nothing to register. Night Shift — a whole
laundromat sim — runs on exactly this.

## Sample B — the same game as ECS

```csharp
using AmoyFeels;

public class EnemiesEcs : Game
{
    public EnemiesEcs() : base("ECS", 1280, 720) { }

    private struct Position { public float X, Y; }
    private struct Velocity { public float X, Y; }

    private readonly World _world = new();
    private readonly SystemScheduler _scheduler = new();

    protected override void Initialize()
    {
        // one line per component: split X/Y into their own columns (SIMD-ready)
        _world.UseSoa<Position>(p => p.X, p => p.Y, (x, y) => new Position { X = x, Y = y });
        _world.UseSoa<Velocity>(v => v.X, v => v.Y, (x, y) => new Velocity { X = x, Y = y });

        for (int i = 0; i < 10_000; i++)
        {
            var e = _world.Create();
            _world.Add(e, new Position { X = i % 1000, Y = i % 500 });
            _world.Add(e, new Velocity { X = 1f, Y = 0.5f });
        }

        _scheduler.Add(new MoveSystem());
    }

    protected override void Update(TimeInfo time)
        => _scheduler.Update(_world, time);   // ECS rides the game loop — it has no loop of its own

    protected override void Draw() { }

    private sealed class MoveSystem : ISystem
    {
        public void Update(World world, in TimeInfo time)
        {
            foreach (var group in world.QuerySoa<Position, Velocity>())
            {
                var pos = group.First;   // SoaSpans: .Entities, .X, .Y  (Span<float>)
                var vel = group.Second;
                for (int i = 0; i < pos.X.Length; i++)
                {
                    pos.X[i] += vel.X[i] * time.Delta;
                    pos.Y[i] += vel.Y[i] * time.Delta;
                }
            }
        }
    }
}
```

Deterministic fixed-step simulation? Tick the scheduler from `FixedUpdate(float step)`
instead — same line, different verb.

### The three query shapes

| You want | Write | Yields |
|---|---|---|
| the simplest thing | `world.Query<A, B>()` | one pair per entity — `pair.First` / `pair.Second` are live refs |
| fast, no splitting | `world.QuerySpans<A, B>()` | per group: `Span<A> First`, `Span<B> Second` |
| the fastest (SIMD-ready) | `world.QuerySoa<A, B>()` | per group: `SoaSpans` — `Span<float> X, Y` columns |

`UseSoa` is what makes the third shape possible. The SIMD flavor, for the
hot loop that must fly (`System.Numerics`):

```csharp
foreach (var group in world.QuerySoa<Position, Velocity>())
{
    var (px, py, vx, vy) = (group.First.X, group.First.Y, group.Second.X, group.Second.Y);
    int w = Vector<float>.Count, n = px.Length, i = 0;
    var dt = new Vector<float>(time.Delta);
    for (; i + w <= n; i += w)
        (new Vector<float>(vx.Slice(i, w)) * dt + new Vector<float>(px.Slice(i, w)))
            .CopyTo(px.Slice(i, w));
    for (; i < n; i++) px[i] += vx[i] * time.Delta;   // tail
}
```

### Bulk creation

Spawning thousands at once: `world.CreateBulk(count, entities)` +
`world.AddBulk(entities, values)` — one call each, no per-entity overhead.

## More cores — parallel sweeps and batches

Row-independent math can fan across CPU cores. Two shapes:

```csharp
// 1) one sweep, many cores — rows are independent (each writes only its own)
world.QuerySpans<Pos, Vel>().Parallel(jobs, (pos, vel) =>
{
    for (int i = 0; i < pos.Length; i++) { pos[i].X += vel[i].X * time.Delta; pos[i].Y += vel[i].Y * time.Delta; }
});

// 2) independent systems in one batch — they run together, the frame waits for all
var scheduler = new SystemScheduler();
scheduler.Add(new AiSystem(), parallel: true);
scheduler.Add(new ParticleSystem(), parallel: true);   // these two share a batch
scheduler.Add(new SaveSystem());                       // sequential — order preserved
```

The contract is one line: **a parallel kernel writes only its own rows** — then
results are bit-identical to sequential, whatever the chunking (the scorecard
asserts exactly that). Parallel *systems* must likewise not touch each other's
data; the default stays sequential and deterministic.

Honest numbers (same scorecard): parallel batches win at every size tested
(1.4–2.6×). One parallel *sweep* pays a handoff cost — below roughly 75k rows it
loses to sequential; at 100k+ it is around 3×, and the gains grow with the work
per row. Small scenes stay single-threaded and never notice.

## The rules worth knowing

- **`Get<T>` refuses SoA types** — a `ref` needs the value's contiguous bytes, and
  split columns have none. It throws with guidance instead of silently losing your
  writes. Use `TryGet`/`Set`, or the spans.
- **Iteration order is unspecified** — don't rely on it. Per-entity math lands on
  identical results in any order (the scorecard asserts bit-identical positions).
- **Structural changes during iteration** — adding/removing components migrates
  entities between groups; the visit set may wobble, pairing stays correct.
  Re-run your query after the change. Never store the query results: they borrow
  world memory (`ref struct`).
- **The vocabulary is small on purpose** — `World`, `Entity`, `Query`, `UseSoa`.
  No "archetype", no "system groups": whatever the storage does internally, your
  code says what it means. ECS is not required — it is the big-numbers toolkit,
  and now it earns that name on the scoreboard.
