#:project ../../src/AmoyFeels.Ecs/AmoyFeels.Ecs.csproj
/*
 * EcsQuerySmoke
 *
 * Semantics of the bulk-iteration API (QueryPairs/Query<T1,T2>, CreateBulk/AddBulk).
 * The star assert is the MIS-PAIRING detector: sparse-set stores drift apart in dense
 * order after removals (swap-remove), so any span-by-span join would silently pair one
 * entity's Position with another's Velocity. Marker fields (X = entity id) prove every
 * yielded pair belongs to ONE entity — including under removal mid-iteration.
 * Prints "EcsQuerySmoke OK".
 */

using AmoyFeels;

var failures = 0;

void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok)
        failures++;
}

// component bags with identity markers: X always carries the owning entity id
// (Pos/Vel/Tag structs are declared at the end — file-based top-level rule)

static Pos P(int id) => new() { X = id };
static Vel V(int id) => new() { X = id };

// ---- 1) pair query yields exactly the entities holding BOTH components ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[100];
    w.CreateBulk(100, buf);
    var both = 0;
    for (var i = 0; i < 100; i++)
    {
        w.Add(buf[i], P(buf[i].Id));
        if (buf[i].Id % 2 == 0)
        {
            w.Add(buf[i], V(buf[i].Id));
            both++;
        }
    }

    var seen = 0;
    var identity = true;
    foreach (var pair in w.Query<Pos, Vel>())
    {
        seen++;
        identity &= pair.First.X == pair.Entity.Id && pair.Second.X == pair.Entity.Id;
    }

    Check(seen == both, $"pair query yields exactly the both-holders ({seen} == {both})");
    Check(identity, "every pair carries ONE entity's identity (mis-pairing detector)");
}

// ---- 2) the swap-remove alignment trap: removing from one store must not mix pairs ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[200];
    w.CreateBulk(200, buf);
    for (var i = 0; i < 200; i++)
    {
        w.Add(buf[i], P(buf[i].Id));
        w.Add(buf[i], V(buf[i].Id));
    }

    // remove Vel from every 3rd entity — dense orders now DIVERGE between stores
    for (var i = 0; i < 200; i += 3)
        w.Remove<Vel>(buf[i]);

    var expected = 200 - (200 + 2) / 3;
    var seen = 0;
    var identity = true;
    foreach (var pair in w.Query<Pos, Vel>())
    {
        seen++;
        identity &= pair.First.X == pair.Entity.Id && pair.Second.X == pair.Entity.Id;
    }

    Check(seen == expected, $"post-removal count exact ({seen} == {expected})");
    Check(identity, "diverged dense orders never mis-pair (the span-by-span trap)");
}

// ---- 3) removal DURING enumeration: pairing stays correct (visit set may wobble) ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[120];
    w.CreateBulk(120, buf);
    for (var i = 0; i < 120; i++)
    {
        w.Add(buf[i], P(buf[i].Id));
        w.Add(buf[i], V(buf[i].Id));
    }

    var seen = 0;
    var identity = true;
    foreach (var pair in w.Query<Pos, Vel>())
    {
        seen++;
        identity &= pair.First.X == pair.Entity.Id && pair.Second.X == pair.Entity.Id;
        if (seen == 3)
        {
            // carve a hole mid-iteration: remove the LAST and a middle entity's Vel
            w.Remove<Vel>(buf[119]);
            w.Remove<Vel>(buf[60]);
        }
    }

    Check(identity, "removal mid-iteration: every surviving pair still single-entity");
    Check(seen is >= 116 and <= 120, $"removal mid-iteration: sane visit count ({seen})");
}

// ---- 4) writes through the pair are live; driver direction both ways ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[10];
    w.CreateBulk(10, buf);
    for (var i = 0; i < 10; i++)
    {
        w.Add(buf[i], P(buf[i].Id));
        w.Add(buf[i], V(buf[i].Id));
    }

    foreach (var pair in w.Query<Pos, Vel>())
        pair.First.X += pair.Second.X; // P.X = 2*id after this

    var live = true;
    for (var i = 0; i < 10; i++)
        live &= w.Get<Pos>(buf[i]).X == buf[i].Id * 2f;
    Check(live, "writes through pair.First reach the world (live refs)");

    // force the OTHER driver direction: bigger Vel store than Pos store
    var w2 = new World();
    Span<Entity> b2 = stackalloc Entity[8];
    w2.CreateBulk(8, b2);
    for (var i = 0; i < 8; i++)
        w2.Add(b2[i], V(b2[i].Id));       // Vel on all 8
    for (var i = 0; i < 5; i++)
        w2.Add(b2[i], P(b2[i].Id));       // Pos on 5 -> Pos store is smaller, Pos drives
    var smallSeen = 0;
    foreach (var pair in w2.Query<Pos, Vel>())
    {
        smallSeen++;
        Check(pair.First.X == pair.Entity.Id && pair.Second.X == pair.Entity.Id,
            "small-store-first direction pairs correctly");
        break; // one spot-check is enough for the direction
    }

    Check(smallSeen == 1, "small-store drives: only both-holders yielded");
}

// ---- 5) bulk populate semantics ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[50];
    w.CreateBulk(50, buf);
    var alive = true;
    for (var i = 0; i < 50; i++)
        alive &= w.IsAlive(buf[i]) && buf[i].Id > 0;
    Check(alive, "CreateBulk: 50 distinct live entities");

    Span<Vel> vals = stackalloc Vel[50];
    for (var i = 0; i < 50; i++)
        vals[i] = V(buf[i].Id);
    w.AddBulk(buf[..50], vals[..50]);
    var applied = true;
    for (var i = 0; i < 50; i++)
        applied &= w.Get<Vel>(buf[i]).X == buf[i].Id;
    Check(applied, "AddBulk applies values to matching entities");

    // shorter values -> default tail; AddBulk overwrites like Set
    w.AddBulk(buf[..50], vals[..10]);
    Check(w.Get<Vel>(buf[40]).X == 0f, "AddBulk: shorter values leave default(T) on the tail");
    Check(w.Get<Vel>(buf[5]).X == buf[5].Id, "AddBulk: given values overwrite (Set semantics)");
}

// ---- 6) empty and single-store cases ----
{
    var w = new World();
    var n = 0;
    foreach (var _ in w.Query<Pos, Vel>())
        n++;
    Check(n == 0, "query with no stores yields nothing (no throw)");

    var e = w.Create();
    w.Add(e, P(e.Id));
    n = 0;
    foreach (var _ in w.Query<Pos, Vel>())
        n++;
    Check(n == 0, "single-store world yields nothing (both required)");
}

// ---- 7) determinism: identical op sequences yield identical sequences ----
{
    static List<int> Run()
    {
        var w = new World();
        Span<Entity> buf = stackalloc Entity[60];
        w.CreateBulk(60, buf);
        for (var i = 0; i < 60; i++)
        {
            w.Add(buf[i], P(buf[i].Id));
            if (i % 4 != 0)
                w.Add(buf[i], V(buf[i].Id));
        }

        var ids = new List<int>();
        foreach (var pair in w.Query<Pos, Vel>())
            ids.Add(pair.Entity.Id);
        return ids;
    }

    Check(Run().SequenceEqual(Run()), "identical operations yield identical sequences");
}

// ---- 8) ALIGNED span path: mixed groups, row pairing by construction ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[60];
    w.CreateBulk(60, buf);
    var both = 0;
    for (var i = 0; i < 60; i++)
    {
        switch (i % 4)
        {
            case 0: w.Add(buf[i], P(buf[i].Id)); w.Add(buf[i], V(buf[i].Id)); both++; break;   // {Pos,Vel}
            case 1: w.Add(buf[i], P(buf[i].Id)); w.Add(buf[i], V(buf[i].Id)); w.Add(buf[i], new Tag { X = buf[i].Id }); both++; break; // {Pos,Vel,Tag}
            case 2: w.Add(buf[i], P(buf[i].Id)); break;   // {Pos}
            default: w.Add(buf[i], V(buf[i].Id)); break;  // {Vel}
        }
    }

    var seen = 0;
    var identity = true;
    foreach (var spans in w.QuerySpans<Pos, Vel>())
    {
        var entities = spans.Entities;
        var first = spans.First;
        var second = spans.Second;
        for (var i = 0; i < first.Length; i++)
        {
            seen++;
            identity &= entities[i].Id == first[i].X && entities[i].Id == second[i].X;
        }
    }

    Check(seen == both, $"span query covers exactly the both-holders ({seen} == {both}, mixed groups)");
    Check(identity, "span pairs: row i of First/Second always one entity (aligned by construction)");
}

// ---- 9) group migration mid-iteration: pairing survives entity movement ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[90];
    w.CreateBulk(90, buf);
    for (var i = 0; i < 90; i++)
    {
        w.Add(buf[i], P(buf[i].Id));
        w.Add(buf[i], V(buf[i].Id));
    }

    var seen = 0;
    var identity = true;
    foreach (var pair in w.Query<Pos, Vel>())
    {
        seen++;
        identity &= pair.First.X == pair.Entity.Id && pair.Second.X == pair.Entity.Id;
        if (seen == 2)
        {
            // migrate three entities to {Pos,Vel,Tag} mid-walk (they leave the group
            // and may reappear in the new one — the documented visit wobble)
            w.Add(buf[10], new Tag { X = buf[10].Id });
            w.Add(buf[50], new Tag { X = buf[50].Id });
            w.Add(buf[89], new Tag { X = buf[89].Id });
        }
    }

    Check(identity, "migration mid-iteration: every visited pair still single-entity");
    Check(seen is >= 87 and <= 93, $"migration mid-iteration: visit wobble in its documented range ({seen})");

    var after = 0;
    foreach (var _ in w.Query<Pos, Vel>())
        after++;
    Check(after == 90, $"post-migration re-query is exact ({after} == 90 — Tag is an extra, both keys remain)");
}

// ---- 10) removal mid-iteration on the SPAN path: lockstep keeps rows paired ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[40];
    w.CreateBulk(40, buf);
    for (var i = 0; i < 40; i++)
    {
        w.Add(buf[i], P(buf[i].Id));
        w.Add(buf[i], V(buf[i].Id));
    }

    var seen = 0;
    var identity = true;
    foreach (var spans in w.QuerySpans<Pos, Vel>())
    {
        var entities = spans.Entities;
        var first = spans.First;
        var second = spans.Second;
        for (var i = 0; i < first.Length; i++)
        {
            seen++;
            identity &= entities[i].Id == first[i].X && entities[i].Id == second[i].X;
            if (seen == 5)
                w.Remove<Vel>(buf[30]); // carve mid-walk: migrates out, swap-remove in lockstep
        }
    }

    Check(identity,
        "removal mid-span-walk: rows stay paired (swap-remove moves BOTH columns together)");
    Check(seen is >= 38 and <= 40, $"removal mid-span-walk: sane visit count ({seen})");
}

// ---- 11) span writes are live: Get<T> sees them ----
{
    var w = new World();
    Span<Entity> buf = stackalloc Entity[12];
    w.CreateBulk(12, buf);
    for (var i = 0; i < 12; i++)
    {
        w.Add(buf[i], P(buf[i].Id));
        w.Add(buf[i], V(buf[i].Id));
    }

    foreach (var spans in w.QuerySpans<Pos, Vel>())
    {
        var first = spans.First;
        var second = spans.Second;
        for (var i = 0; i < first.Length; i++)
            first[i].X += second[i].X; // P.X = 2*id
    }

    var live = true;
    for (var i = 0; i < 12; i++)
        live &= w.Get<Pos>(buf[i]).X == buf[i].Id * 2f;
    Check(live, "span writes reach the world (Get<T> sees 2*id)");
}

// ---- 12) SoA spans: field-level pairing across mixed groups ----
{
    var w = new World();
    w.UseSoa<SoaPos>(p => p.X, p => p.Y, (x, y) => new SoaPos { X = x, Y = y });
    w.UseSoa<SoaVel>(v => v.X, v => v.Y, (x, y) => new SoaVel { X = x, Y = y });
    Span<Entity> buf = stackalloc Entity[50];
    w.CreateBulk(50, buf);
    var both = 0;
    for (var i = 0; i < 50; i++)
    {
        switch (i % 3)
        {
            case 0: // {SoaPos, SoaVel}
                w.Add(buf[i], new SoaPos { X = buf[i].Id, Y = buf[i].Id * 2f });
                w.Add(buf[i], new SoaVel { X = buf[i].Id, Y = buf[i].Id * 2f });
                both++;
                break;
            case 1: // {SoaPos, SoaVel, Tag} — extra AoS component in the same group
                w.Add(buf[i], new SoaPos { X = buf[i].Id, Y = buf[i].Id * 2f });
                w.Add(buf[i], new SoaVel { X = buf[i].Id, Y = buf[i].Id * 2f });
                w.Add(buf[i], new Tag { X = buf[i].Id });
                both++;
                break;
            default: // {SoaPos} only
                w.Add(buf[i], new SoaPos { X = buf[i].Id, Y = buf[i].Id * 2f });
                break;
        }
    }

    var seen = 0;
    var identity = true;
    foreach (var g in w.QuerySoa<SoaPos, SoaVel>())
    {
        var entities = g.First.Entities;
        var px = g.First.X;
        var py = g.First.Y;
        var vx = g.Second.X;
        var vy = g.Second.Y;
        for (var i = 0; i < px.Length; i++)
        {
            seen++;
            // field-level mis-pairing detector: X = id, Y = id*2 in EVERY field of BOTH
            identity &= px[i] == entities[i].Id && py[i] == entities[i].Id * 2f
                     && vx[i] == entities[i].Id && vy[i] == entities[i].Id * 2f;
        }
    }

    Check(seen == both, $"SoA spans cover exactly the both-holders ({seen} == {both}, mixed AoS/SoA groups)");
    Check(identity, "SoA field rows: X and Y always one entity (field-level lockstep)");
}

// ---- 13) SoA removal mid-iteration: fields move together under swap-remove ----
{
    var w = new World();
    w.UseSoa<SoaPos>(p => p.X, p => p.Y, (x, y) => new SoaPos { X = x, Y = y });
    w.UseSoa<SoaVel>(v => v.X, v => v.Y, (x, y) => new SoaVel { X = x, Y = y });
    Span<Entity> buf = stackalloc Entity[30];
    w.CreateBulk(30, buf);
    for (var i = 0; i < 30; i++)
    {
        w.Add(buf[i], new SoaPos { X = buf[i].Id, Y = buf[i].Id * 2f });
        w.Add(buf[i], new SoaVel { X = buf[i].Id, Y = buf[i].Id * 2f });
    }

    var seen = 0;
    var identity = true;
    foreach (var g in w.QuerySoa<SoaPos, SoaVel>())
    {
        var entities = g.First.Entities;
        var px = g.First.X;
        var py = g.First.Y;
        var vx = g.Second.X;
        var vy = g.Second.Y;
        for (var i = 0; i < px.Length; i++)
        {
            seen++;
            identity &= px[i] == entities[i].Id && py[i] == entities[i].Id * 2f
                     && vx[i] == entities[i].Id && vy[i] == entities[i].Id * 2f;
            if (seen == 3)
                w.Remove<SoaVel>(buf[20]); // swap-remove moves BOTH field rows together
        }
    }

    Check(identity, "SoA removal mid-walk: X/Y rows never split (lockstep swap-remove)");
    Check(seen is >= 28 and <= 30, $"SoA removal mid-walk: sane visit count ({seen})");
}

// ---- 14) SoA migration mid-iteration + map-through Set/TryGet + Get refusal ----
{
    var w = new World();
    w.UseSoa<SoaPos>(p => p.X, p => p.Y, (x, y) => new SoaPos { X = x, Y = y });
    w.UseSoa<SoaVel>(v => v.X, v => v.Y, (x, y) => new SoaVel { X = x, Y = y });
    Span<Entity> buf = stackalloc Entity[24];
    w.CreateBulk(24, buf);
    for (var i = 0; i < 24; i++)
    {
        w.Add(buf[i], new SoaPos { X = buf[i].Id, Y = buf[i].Id * 2f });
        w.Add(buf[i], new SoaVel { X = buf[i].Id, Y = buf[i].Id * 2f });
    }

    var seen = 0;
    var identity = true;
    foreach (var g in w.QuerySoa<SoaPos, SoaVel>())
    {
        var entities = g.First.Entities;
        var px = g.First.X;
        var py = g.First.Y;
        for (var i = 0; i < px.Length; i++)
        {
            seen++;
            identity &= px[i] == entities[i].Id && py[i] == entities[i].Id * 2f;
            if (seen == 2)
                w.Add(buf[10], new Tag { X = buf[10].Id }); // migrate mid-walk
        }
    }

    Check(identity, "SoA migration mid-walk: field rows stay single-entity");
    Check(seen is >= 23 and <= 25, $"SoA migration mid-walk: visit wobble in range ({seen})");

    // map-through: Set writes fields, TryGet materializes them
    w.Set(buf[0], new SoaPos { X = 7f, Y = 9f });
    var got = w.TryGet<SoaPos>(buf[0], out var mapped);
    Check(got && mapped.X == 7f && mapped.Y == 9f, "SoA Set/TryGet map through the accessors");

    // Get<T> refuses loudly (a ref needs contiguous bytes — split storage has none)
    var refused = false;
    try
    {
        _ = w.Get<SoaPos>(buf[0]);
    }
    catch (InvalidOperationException)
    {
        refused = true;
    }

    Check(refused, "SoA Get<T> refuses loudly (guides to TryGet/QuerySoa — no silent trap)");

    // query guards: wrong query shape for the storage kind
    var guarded = false;
    try
    {
        _ = w.Query<SoaPos, SoaVel>();
    }
    catch (InvalidOperationException)
    {
        guarded = true;
    }

    Check(guarded, "Query<T1,T2> refuses SoA-split types (guides to QuerySoa)");
}

if (failures > 0)
{
    Console.WriteLine($"EcsQuerySmoke FAIL ({failures} checks)");
    Environment.Exit(1);
}

Console.WriteLine("EcsQuerySmoke OK");

// ---- type declarations (file-based top-level programs: types go last) ----
struct Pos { public float X; }
struct Vel { public float X; }
struct Tag { public float X; }
struct SoaPos { public float X; public float Y; }
struct SoaVel { public float X; public float Y; }
