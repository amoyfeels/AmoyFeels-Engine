/*
 * PathfindingSmoke
 *
 * Headless smoke for AmoyFeels.Pathfinding (no window, no GPU, no devices):
 *   1. empty grid: optimal cost == octile distance; legal moves only (no corner-cut diagonals)
 *   2. wall maze with a known optimal length (Z-corridor, unique route): Found, cost == N
 *   3. sealed-off goal: NoPath with a small expansion count (never hangs)
 *   4. determinism: the maze query 50x -> byte-identical paths (cells, cost, expansions)
 *   5. smoothing: every resulting segment walkable (independent dense-sampling supercover
 *      check), and the smoothed polyline is never longer than the raw path
 *   6. avoidance head-on: two agents swap sides of an open 10x10 grid -> both reach goals,
 *      min centre distance over the run >= 0.9 * (2r), bounded step count
 *   7. obstacle detour: agent routes around a static wall block, min distance to the
 *      obstacle >= its radius, reaches the goal
 *   8. perf sanity: one 128x128 cross-grid query < 50ms, expansions within budget
 *   9. zero-alloc: 1000 Crowd.Update(0.016) with 50 agents < 1KB allocated after warmup
 * then prints "PathfindingSmoke OK". Bump this comment to force runfile cache invalidation. (v3: final)
 */
#:project ../src/AmoyFeels.Pathfinding/AmoyFeels.Pathfinding.csproj

using System.Diagnostics;
using AmoyFeels.Pathfinding;
using AmoyFeels.Tilemaps;
using AmoyFeels.Numerics;
using PfPath = AmoyFeels.Pathfinding.Path;

var failures = 0;

void Check(bool ok, string label)
{
    if (ok)
        Console.WriteLine($"  ok   {label}");
    else
    {
        Console.WriteLine($"  FAIL {label}");
        failures++;
    }
}

static bool Near(float a, float b, float eps = 1e-3f) => MathF.Abs(a - b) <= eps;

// Legal-move audit: every step is cardinal, or a diagonal with BOTH flanking cells
// walkable (no corner cutting).
static bool LegalMoves(NavGrid grid, PfPath path)
{
    for (var i = 1; i < path.Count; i++)
    {
        var a = path.CellAt(i - 1);
        var b = path.CellAt(i);
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || (dx == 0 && dy == 0))
            return false;
        if (dx != 0 && dy != 0 &&
            (!grid.IsWalkable(new int2(a.X + dx, a.Y)) || !grid.IsWalkable(new int2(a.X, a.Y + dy))))
            return false;
    }
    return true;
}

// Independent supercover verification: dense-sample the segment and require every sample's
// cell to be walkable (different algorithm from the library's DDA — cross-check, not echo).
static bool SegmentsWalkable(NavGrid grid, PfPath path)
{
    for (var i = 1; i < path.WaypointCount; i++)
    {
        var a = path.WaypointAt(i - 1);
        var b = path.WaypointAt(i);
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var samples = Math.Max(2, (int)MathF.Ceiling(length / 0.05f));
        for (var s = 0; s <= samples; s++)
        {
            var t = s / (float)samples;
            var p = new float2(a.X + dx * t, a.Y + dy * t);
            if (!grid.IsWalkable(grid.WorldToCell(p)))
                return false;
        }
    }
    return true;
}

static bool SamePath(PfPath a, PfPath b)
{
    if (a.Count != b.Count || a.Cost != b.Cost || a.Expansions != b.Expansions)
        return false;
    for (var i = 0; i < a.Count; i++)
    {
        if (a.CellAt(i).X != b.CellAt(i).X || a.CellAt(i).Y != b.CellAt(i).Y)
            return false;
    }
    return true;
}

// ---- 1. empty grid: optimal == octile, legal moves only --------------------------------

{
    var mask = new bool[10, 10];
    for (var y = 0; y < 10; y++)
        for (var x = 0; x < 10; x++)
            mask[x, y] = true;
    var grid = NavGrid.FromBoolGrid(mask, 1f);

    var finder = new Pathfinder(grid);
    var path = new PfPath();
    finder.FindPath(new int2(0, 0), new int2(5, 3), path);

    var octile = (5 - 3) + 3 * MathF.Sqrt(2f); // dx=5, dy=3 -> 2 + 3√2
    Console.WriteLine($"  evidence: empty-grid cost {path.Cost:F5} vs octile {octile:F5}, expansions {path.Expansions}");
    Check(path.Status == PathStatus.Found, "empty: path found");
    Check(Near(path.Cost, octile), $"empty: optimal cost == octile distance ({path.Cost:F5})");
    Check(LegalMoves(grid, path), "empty: every move legal (no diagonals through corners)");

    // NavGrid seam: FromTilemap maps a walkable layer (painted = walkable, empty = not).
    var map = new TileMap(3, 2, 16);
    var layer = map.AddLayer("walk");
    map.SetTile(layer, 1, 0, 7);
    var fromMap = NavGrid.FromTilemap(map, layer);
    Check(fromMap.IsWalkable(new int2(1, 0)) && !fromMap.IsWalkable(new int2(0, 0)) &&
          fromMap.CellSize == 16f,
        "navgrid: FromTilemap walkable-layer mapping");
}

// ---- 2. wall maze with known optimal length --------------------------------------------

// Z-corridor (unique route, all cardinal): row y=1 (x 0..9), column x=9 (y 1..3),
// row y=3 (x 1..9). Start (0,1) -> goal (1,3): 9 + 2 + 8 = 19 steps of exactly 1 cell.
var mazeMask = new bool[11, 5];
for (var x = 0; x <= 9; x++) mazeMask[x, 1] = true;
for (var y = 1; y <= 3; y++) mazeMask[9, y] = true;
for (var x = 1; x <= 9; x++) mazeMask[x, 3] = true;
var mazeGrid = NavGrid.FromBoolGrid(mazeMask, 1f);
var mazeFinder = new Pathfinder(mazeGrid);

const float MazeOptimal = 19f;
{
    var path = new PfPath();
    mazeFinder.FindPath(new int2(0, 1), new int2(1, 3), path);
    Console.WriteLine($"  evidence: maze cost {path.Cost:F5} (known optimal {MazeOptimal}), expansions {path.Expansions}");
    Check(path.Status == PathStatus.Found, "maze: path found");
    Check(Near(path.Cost, MazeOptimal), $"maze: cost == known optimal {MazeOptimal} ({path.Cost:F5})");
}

// ---- 3. sealed goal: NoPath fast --------------------------------------------------------

{
    var mask = new bool[10, 10];
    for (var y = 0; y <= 5; y++)
        for (var x = 0; x <= 5; x++)
            mask[x, y] = true;      // open room around the start
    mask[9, 9] = true;              // goal pocket sealed by (8,8)/(8,9)/(9,8) walls
    var grid = NavGrid.FromBoolGrid(mask, 1f);
    var finder = new Pathfinder(grid);
    var path = new PfPath();
    finder.FindPath(new int2(0, 0), new int2(9, 9), path);
    Console.WriteLine($"  evidence: sealed-goal expansions {path.Expansions} (room = 36 cells)");
    Check(path.Status == PathStatus.NoPath, "sealed: reports NoPath");
    Check(path.Expansions <= 40, $"sealed: small expansion count ({path.Expansions})");
}

// ---- 4. determinism: 50 identical runs ---------------------------------------------------

{
    var reference = new PfPath();
    mazeFinder.FindPath(new int2(0, 1), new int2(1, 3), reference);
    var identical = true;
    for (var run = 0; run < 50; run++)
    {
        var again = new PfPath();
        mazeFinder.FindPath(new int2(0, 1), new int2(1, 3), again);
        identical &= SamePath(reference, again);
    }
    Console.WriteLine($"  evidence: 50 runs, cells {reference.Count}, cost {reference.Cost:F5}, expansions {reference.Expansions}");
    Check(identical, "determinism: 50 runs give byte-identical paths");
}

// ---- 5. smoothing: walkable segments, never longer ---------------------------------------

{
    var mask = new bool[15, 15];
    for (var y = 0; y < 15; y++)
        for (var x = 0; x < 15; x++)
            mask[x, y] = true;
    for (var y = 5; y <= 9; y++)
        for (var x = 7; x <= 8; x++)
            mask[x, y] = false;     // wall block mid-grid
    var grid = NavGrid.FromBoolGrid(mask, 1f);
    var finder = new Pathfinder(grid);
    var path = new PfPath();
    finder.FindPath(new int2(1, 7), new int2(13, 7), path);
    var rawLength = path.Cost;      // centre-to-centre polyline == A* cost in world units
    PathSmoother.Smooth(path);
    var smoothed = path.WorldLength();
    Console.WriteLine($"  evidence: raw {rawLength:F4} -> smoothed {smoothed:F4}, waypoints {path.WaypointCount} of {path.Count} cells");
    Check(path.Status == PathStatus.Found, "smooth: base path found");
    Check(SegmentsWalkable(grid, path), "smooth: every segment walkable (dense-sampling supercover)");
    Check(smoothed <= rawLength + 1e-3f, $"smooth: never longer than raw ({smoothed:F4} <= {rawLength:F4})");
    Check(path.WaypointCount < path.Count, "smooth: string-pulling reduced the waypoint count");
}

// ---- 6. avoidance head-on: two agents swap sides ------------------------------------------

float minDist = float.PositiveInfinity;
{
    var grid = NavGrid.FromBoolGrid(Filled(10, 10), 1f);
    var crowd = new Crowd(grid);
    var a = crowd.AddAgent(new float2(2, 5), 0.5f, 2f);
    var b = crowd.AddAgent(new float2(8, 5), 0.5f, 2f);
    var goalA = new float2(8, 5);
    var goalB = new float2(2, 5);

    const float dt = 0.016f;
    var steps = 0;
    for (; steps < 1000; steps++)
    {
        Drive(a, goalA);
        Drive(b, goalB);
        crowd.Update(dt);
        if (steps == 0)
            Console.WriteLine($"  evidence: first-step velocities a=({a.Velocity.X:F2},{a.Velocity.Y:F2}) b=({b.Velocity.X:F2},{b.Velocity.Y:F2}) — dodge expects nonzero Y");
        var dx = a.Position.X - b.Position.X;
        var dy = a.Position.Y - b.Position.Y;
        minDist = MathF.Min(minDist, MathF.Sqrt(dx * dx + dy * dy));
        if (Dist(a.Position, goalA) <= 0.4f && Dist(b.Position, goalB) <= 0.4f)
        {
            steps++;
            break;
        }
    }

    static void Drive(CrowdAgent agent, float2 goal)
    {
        var dx = goal.X - agent.Position.X;
        var dy = goal.Y - agent.Position.Y;
        var d = MathF.Sqrt(dx * dx + dy * dy);
        agent.PreferredVelocity = d > 0.2f
            ? new float2(dx / d * agent.MaxSpeed, dy / d * agent.MaxSpeed)
            : default;
    }

    var doneA = Dist(a.Position, goalA) <= 0.4f;
    var doneB = Dist(b.Position, goalB) <= 0.4f;
    Console.WriteLine($"  evidence: head-on min centre distance {minDist:F4} (bound 0.9), steps {steps}, final dists {Dist(a.Position, goalA):F3}/{Dist(b.Position, goalB):F3}");
    Check(doneA && doneB, "head-on: both agents reached their goals");
    Check(minDist >= 0.9f, $"head-on: min distance >= 0.9*2r ({minDist:F4})");
    Check(steps < 1000, $"head-on: bounded step count ({steps})");
}

// ---- 7. obstacle detour -------------------------------------------------------------------

{
    var mask = Filled(15, 9);
    for (var y = 3; y <= 5; y++)
        for (var x = 6; x <= 8; x++)
            mask[x, y] = false;     // static wall block
    var grid = NavGrid.FromBoolGrid(mask, 1f);
    var eroded = grid.Eroded(0.5f); // agent-radius erosion: paths respect the agent size
    var finder = new Pathfinder(eroded);
    var path = new PfPath();
    finder.FindPath(new int2(1, 4), new int2(13, 4), path);
    PathSmoother.Smooth(path);

    var crowd = new Crowd(grid);    // crowd erodes internally by max radius (cached)
    var agent = crowd.AddAgent(grid.CellToWorld(new int2(1, 4)), 0.5f, 2f);
    var goal = grid.CellToWorld(new int2(13, 4));

    // Wall block world rectangle: cells x 6..8 -> x [6,9], cells y 3..5 -> y [3,6] (H=9).
    var rectMin = new float2(6, 3);
    var rectMax = new float2(9, 6);
    var minClearance = float.PositiveInfinity;
    var wi = 1;
    const float dt = 0.016f;
    var steps = 0;
    for (; steps < 2000 && wi < path.WaypointCount; steps++)
    {
        var wp = path.WaypointAt(Math.Min(wi, path.WaypointCount - 1));
        var dx = wp.X - agent.Position.X;
        var dy = wp.Y - agent.Position.Y;
        var d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 0.35f && wi < path.WaypointCount)
        {
            wi++;
            continue;
        }
        agent.PreferredVelocity = new float2(dx / d * agent.MaxSpeed, dy / d * agent.MaxSpeed);
        crowd.Update(dt);
        minClearance = MathF.Min(minClearance, RectDistance(agent.Position, rectMin, rectMax));
    }
    minClearance = MathF.Min(minClearance, RectDistance(agent.Position, rectMin, rectMax));

    Console.WriteLine($"  evidence: detour waypoints {path.WaypointCount}, min wall clearance {minClearance:F4} (radius 0.5), steps {steps}, final dist {Dist(agent.Position, goal):F3}");
    Check(path.Status == PathStatus.Found, "detour: path around the wall found");
    Check(minClearance >= 0.5f - 1e-3f, $"detour: never closer than radius to the obstacle ({minClearance:F4})");
    Check(Dist(agent.Position, goal) <= 0.6f, $"detour: agent reached the goal ({Dist(agent.Position, goal):F3})");
}

// ---- 8. perf sanity: 128x128 cross-grid ----------------------------------------------------

{
    var grid = NavGrid.FromBoolGrid(Filled(128, 128), 1f);
    var finder = new Pathfinder(grid);
    var path = new PfPath();
    var watch = Stopwatch.StartNew();
    finder.FindPath(new int2(0, 0), new int2(127, 127), path);
    watch.Stop();
    Console.WriteLine($"  evidence: 128x128 cross-grid {watch.Elapsed.TotalMilliseconds:F2} ms, expansions {path.Expansions} (budget {finder.MaxExpansions})");
    Check(path.Status == PathStatus.Found, "perf: 128x128 cross-grid path found");
    Check(watch.Elapsed.TotalMilliseconds < 50, $"perf: query under 50 ms ({watch.Elapsed.TotalMilliseconds:F2} ms)");
    Check(path.Expansions <= finder.MaxExpansions, $"perf: expansions within budget ({path.Expansions})");
}

// ---- 9. zero-alloc: Crowd.Update after warmup ----------------------------------------------

{
    var grid = NavGrid.FromBoolGrid(Filled(50, 50), 1f);
    var crowd = new Crowd(grid);
    for (var i = 0; i < 50; i++)
    {
        var row = i / 10;
        var col = i % 10;
        var agent = crowd.AddAgent(new float2(4 + col * 4f, 6 + row * 8f), 0.5f, 2f);
        agent.PreferredVelocity = new float2(row % 2 == 0 ? 2f : -2f, 0f); // opposing rows
    }

    for (var i = 0; i < 100; i++)
        crowd.Update(0.016f); // warmup: grow buffers, tier the JIT

    var before = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < 1000; i++)
        crowd.Update(0.016f);
    var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Console.WriteLine($"  evidence: 1000 Crowd.Update(50 agents) allocated {allocated} bytes after warmup");
    Check(allocated < 1024, $"zero-alloc: crowd steady state ({allocated} bytes < 1024)");

    // Pathfinding query buffers: same contract, measured over 100 re-queries.
    var finder = new Pathfinder(grid);
    var path = new PfPath();
    finder.FindPath(new int2(0, 0), new int2(49, 49), path); // warmup (grows Path buffers)
    before = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < 100; i++)
        finder.FindPath(new int2(0, 0), new int2(49, 49), path);
    allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Console.WriteLine($"  evidence: 100 FindPath queries allocated {allocated} bytes after warmup");
    Check(allocated < 1024, $"zero-alloc: pathfinder steady state ({allocated} bytes < 1024)");
}

Console.WriteLine(failures == 0 ? "PathfindingSmoke OK" : $"PathfindingSmoke FAILED ({failures} checks)");
if (failures != 0)
    Environment.ExitCode = 1;

static bool[,] Filled(int width, int height)
{
    var mask = new bool[width, height];
    for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            mask[x, y] = true;
    return mask;
}

static float Dist(float2 a, float2 b)
{
    var dx = a.X - b.X;
    var dy = a.Y - b.Y;
    return MathF.Sqrt(dx * dx + dy * dy);
}

static float RectDistance(float2 p, float2 min, float2 max)
{
    var dx = MathF.Max(MathF.Max(min.X - p.X, 0), p.X - max.X);
    var dy = MathF.Max(MathF.Max(min.Y - p.Y, 0), p.Y - max.Y);
    return MathF.Sqrt(dx * dx + dy * dy);
}
