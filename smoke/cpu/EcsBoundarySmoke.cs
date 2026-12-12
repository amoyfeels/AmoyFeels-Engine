#:project ../../src/AmoyFeels.Ecs/AmoyFeels.Ecs.csproj
/*
 * EcsBoundarySmoke — regression coverage for component-type capacity and
 * world-owned handles. Component ids are process-global, so this file defines
 * 32 distinct component types to cross the old 16-slot boundary.
 */
using AmoyFeels;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok) failures++;
}

// ---- 1) component-type capacity: 32 types through repeated archetype growth ----
{
    var world = new World();
    var entity = world.Create();
    world.Add(entity, new C01 { Value = 1 });
    world.Add(entity, new C02 { Value = 2 });
    world.Add(entity, new C03 { Value = 3 });
    world.Add(entity, new C04 { Value = 4 });
    world.Add(entity, new C05 { Value = 5 });
    world.Add(entity, new C06 { Value = 6 });
    world.Add(entity, new C07 { Value = 7 });
    world.Add(entity, new C08 { Value = 8 });
    world.Add(entity, new C09 { Value = 9 });
    world.Add(entity, new C10 { Value = 10 });
    world.Add(entity, new C11 { Value = 11 });
    world.Add(entity, new C12 { Value = 12 });
    world.Add(entity, new C13 { Value = 13 });
    world.Add(entity, new C14 { Value = 14 });
    world.Add(entity, new C15 { Value = 15 });
    world.Add(entity, new C16 { Value = 16 });
    world.Add(entity, new C17 { Value = 17 });
    world.Add(entity, new C18 { Value = 18 });
    world.Add(entity, new C19 { Value = 19 });
    world.Add(entity, new C20 { Value = 20 });
    world.Add(entity, new C21 { Value = 21 });
    world.Add(entity, new C22 { Value = 22 });
    world.Add(entity, new C23 { Value = 23 });
    world.Add(entity, new C24 { Value = 24 });
    world.Add(entity, new C25 { Value = 25 });
    world.Add(entity, new C26 { Value = 26 });
    world.Add(entity, new C27 { Value = 27 });
    world.Add(entity, new C28 { Value = 28 });
    world.Add(entity, new C29 { Value = 29 });
    world.Add(entity, new C30 { Value = 30 });
    world.Add(entity, new C31 { Value = 31 });
    world.Add(entity, new C32 { Value = 32 });
    Check(world.Has<C32>(entity), "32 distinct component types can coexist");
    Check(world.Get<C32>(entity).Value == 32, "the 32nd component keeps its value");
    Check(world.GetEntity(entity.Id) == entity, "GetEntity returns the world-owned handle");
}

// ---- 2) high-id SoA config + explicit QuerySpans contract ----
{
    var world = new World();
    world.UseSoa<SoaPoint>(p => p.X, p => p.Y, (x, y) => new SoaPoint { X = x, Y = y });
    var entity = world.Create();
    world.Add(entity, new SoaPoint { X = 7, Y = 9 });
    Check(world.TryGet<SoaPoint>(entity, out var value) && value.X == 7 && value.Y == 9,
        "UseSoa works after component ids pass the old 16-slot boundary");

    var rejected = false;
    try
    {
        _ = world.QuerySpans<SoaPoint, SoaPoint>();
    }
    catch (InvalidOperationException ex)
    {
        rejected = ex.Message.Contains("SoA", StringComparison.Ordinal);
    }
    Check(rejected, "QuerySpans refuses SoA storage with the documented error");
}

// ---- 3) world-owned entity handles: same ids in two worlds never alias ----
{
    var a = new World();
    var b = new World();
    var fromA = a.Create();
    var fromB = b.Create();

    Check(fromA.Id == fromB.Id, "both worlds allocate entity id 1");
    Check(fromA != fromB, "equal ids in different worlds are different handles");
    Check(!b.IsAlive(fromA), "world B rejects world A's handle");
    Check(!b.IsAlive(new Entity(fromB.Id)), "detached public handles are rejected");

    b.Add(fromB, new C01 { Value = 11 });
    var rejected = false;
    try
    {
        b.Add(fromA, new C02 { Value = 22 });
    }
    catch (InvalidOperationException)
    {
        rejected = true;
    }
    Check(rejected, "cross-world Add throws instead of mutating world B");
    Check(b.Get<C01>(fromB).Value == 11, "world B's entity is untouched");

    b.Destroy(fromA);
    Check(b.IsAlive(fromB), "cross-world Destroy is a no-op");
    Check(!b.TryGet<C01>(fromA, out _), "cross-world TryGet returns false");
}

if (failures > 0)
{
    Console.WriteLine($"EcsBoundarySmoke FAIL ({failures} checks)");
    Environment.Exit(1);
}
Console.WriteLine("EcsBoundarySmoke OK");

public struct C01 { public int Value; }
public struct C02 { public int Value; }
public struct C03 { public int Value; }
public struct C04 { public int Value; }
public struct C05 { public int Value; }
public struct C06 { public int Value; }
public struct C07 { public int Value; }
public struct C08 { public int Value; }
public struct C09 { public int Value; }
public struct C10 { public int Value; }
public struct C11 { public int Value; }
public struct C12 { public int Value; }
public struct C13 { public int Value; }
public struct C14 { public int Value; }
public struct C15 { public int Value; }
public struct C16 { public int Value; }
public struct C17 { public int Value; }
public struct C18 { public int Value; }
public struct C19 { public int Value; }
public struct C20 { public int Value; }
public struct C21 { public int Value; }
public struct C22 { public int Value; }
public struct C23 { public int Value; }
public struct C24 { public int Value; }
public struct C25 { public int Value; }
public struct C26 { public int Value; }
public struct C27 { public int Value; }
public struct C28 { public int Value; }
public struct C29 { public int Value; }
public struct C30 { public int Value; }
public struct C31 { public int Value; }
public struct C32 { public int Value; }
public struct SoaPoint { public float X; public float Y; }
