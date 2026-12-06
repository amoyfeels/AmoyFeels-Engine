/*
 * TilemapSmoke
 *
 * Headless smoke test for AmoyFeels.Tilemaps:
 *   1. TileSet UV maths on a size-only (headless) set
 *   2. TileMap layers/Get/Set incl. empty (-1) and bounds guards
 *   3. Save/Load round-trip (ATIL) and corrupt-file rejection
 *   4. FromCsvLayers Tiled CSV mapping (0/-1 = empty, gid-1)
 *   5. TileMapDraw.VisibleRange culling (off-camera -> none, full view -> all)
 *   6. TileMapCollision run merging (5+gap+2 -> 2 bodies) + box positions
 * then prints "TilemapSmoke OK". Bump this comment to force runfile cache invalidation. (v2)
 */
#:project ../src/AmoyFeels.Tilemaps/AmoyFeels.Tilemaps.csproj

using AmoyFeels.Tilemaps;
using AmoyFeels.Render;
using AmoyFeels.Physics2D;
using AmoyFeels.Numerics;

static void Check(bool condition, string what)
{
    if (!condition)
    {
        Console.WriteLine($"CHECK FAIL: {what}");
        Environment.Exit(1);
    }
    Console.WriteLine($"check ok: {what}");
}

static bool Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
        return false;
    }
    catch (T)
    {
        return true;
    }
}

// ---- 1. TileSet UV maths: 64x32 sheet, 16x16 tiles -> 4 columns x 2 rows, 8 tiles.
var set = new TileSet(textureWidth: 64, textureHeight: 32, tileWidth: 16, tileHeight: 16);
Check(set.Columns == 4 && set.Rows == 2 && set.TileCount == 8, "TileSet grid: 4x2 = 8 tiles");
var (uvMin0, uvMax0) = set.UvFor(0);
var (uvMin5, uvMax5) = set.UvFor(5);
Console.WriteLine($"uv[0] = ({uvMin0.X},{uvMin0.Y})..({uvMax0.X},{uvMax0.Y})   uv[5] = ({uvMin5.X},{uvMin5.Y})..({uvMax5.X},{uvMax5.Y})");
Check(uvMin0 == new float2(0, 0) && uvMax0 == new float2(0.25f, 0.5f), "UvFor(0) top-left cell");
Check(uvMin5 == new float2(0.25f, 0.5f) && uvMax5 == new float2(0.5f, 1f), "UvFor(5) = col 1 row 1");
Check(Throws<ArgumentOutOfRangeException>(() => set.UvFor(8)), "UvFor rejects out-of-range index");

// ---- 2. TileMap layers / Get / Set.
var map = new TileMap(width: 8, height: 6, tileSizePx: 16);
var ground = map.AddLayer("ground");
var props = map.AddLayer("props");
Check(map.LayerCount == 2 && map.LayerName(0) == "ground" && map.LayerName(1) == "props", "layers + names");
map.SetTile(ground, 0, 0, 3);
map.SetTile(ground, 7, 5, -1);
Check(map.GetTile(ground, 0, 0) == 3, "SetTile/GetTile round-trip");
Check(map.GetTile(ground, 7, 5) == -1, "empty tile is -1");
Check(map.GetTile(props, 4, 3) == -1, "fresh layer starts empty");
Check(Throws<ArgumentOutOfRangeException>(() => map.GetTile(ground, 8, 0)), "GetTile rejects out-of-range x");
Check(Throws<ArgumentOutOfRangeException>(() => map.SetTile(ground, 0, 0, -2)), "SetTile rejects index < -1");

// ---- 3. Save/Load round-trip (ATIL).
for (var y = 0; y < map.Height; y++)
    for (var x = 0; x < map.Width; x++)
        map.SetTile(ground, x, y, (x + y) % 5);
map.SetTile(props, 2, 1, 7);

var path = Path.Combine(Path.GetTempPath(), $"tilemap-smoke-{Environment.ProcessId}.atil");
try
{
    TileMapIO.Save(map, path);
    var loaded = TileMapIO.Load(path);
    Check(loaded.Width == 8 && loaded.Height == 6 && loaded.TileSizePx == 16, "Save/Load dims + tile size");
    Check(loaded.LayerCount == 2 && loaded.LayerName(1) == "props", "Save/Load layer names");
    var same = true;
    for (var l = 0; l < 2 && same; l++)
        for (var y = 0; y < 6 && same; y++)
            for (var x = 0; x < 8 && same; x++)
                same = loaded.GetTile(l, x, y) == map.GetTile(l, x, y);
    Check(same, "Save/Load tiles identical");

    File.WriteAllBytes(path, [1, 2, 3, 4, 5, 6, 7, 8]);
    Check(Throws<InvalidDataException>(() => TileMapIO.Load(path)), "corrupt file rejected (bad magic)");
}
finally
{
    File.Delete(path);
}

// ---- 4. FromCsvLayers: Tiled CSV mapping (0 and -1 empty, gid-1).
var csvMap = TileMapIO.FromCsvLayers(["0,1,2\n-1,-1,3"], tileSizePx: 16, ["tiles"]);
Check(csvMap.Width == 3 && csvMap.Height == 2, "CSV dims");
Check(csvMap.GetTile(0, 0, 0) == -1 && csvMap.GetTile(0, 1, 0) == 0 && csvMap.GetTile(0, 2, 0) == 1, "CSV row 0: 0->empty, 1->0, 2->1");
Check(csvMap.GetTile(0, 0, 1) == -1 && csvMap.GetTile(0, 1, 1) == -1 && csvMap.GetTile(0, 2, 1) == 2, "CSV row 1: -1->empty, 3->2");

// ---- 5. VisibleRange culling (map 8x6 x 16px = world 128x96, Y-UP).
var fullView = new OrthoCamera2D { Position = new float2(64, 48), ViewSize = new float2(128, 96) };
var visible = TileMapDraw.VisibleRange(fullView, map, out var fx0, out var fy0, out var fx1, out var fy1);
Check(visible && fx0 == 0 && fy0 == 0 && fx1 == 7 && fy1 == 5, $"full view covers all tiles ({fx0},{fy0})..({fx1},{fy1})");

var farAway = new OrthoCamera2D { Position = new float2(1000, 1000), ViewSize = new float2(128, 96) };
Check(!TileMapDraw.VisibleRange(farAway, map, out _, out _, out _, out _), "off-camera -> nothing visible");

var corner = new OrthoCamera2D { Position = new float2(8, 88), ViewSize = new float2(32, 32) };
var cornerVisible = TileMapDraw.VisibleRange(corner, map, out var cx0, out var cy0, out var cx1, out var cy1);
Check(cornerVisible && cx0 == 0 && cy0 == 0 && cx1 <= 3 && cy1 <= 3, $"corner view culls to top-left ({cx0},{cy0})..({cx1},{cy1})");

// ---- 6. TileMapCollision run merging: bottom row 5 solids, gap, 2 solids -> 2 bodies.
var solidMap = new TileMap(width: 8, height: 1, tileSizePx: 16);
var solidLayer = solidMap.AddLayer("solid");
for (var x = 0; x <= 4; x++)
    solidMap.SetTile(solidLayer, x, 0, 0);
solidMap.SetTile(solidLayer, 5, 0, -1);
for (var x = 6; x <= 7; x++)
    solidMap.SetTile(solidLayer, x, 0, 0);

using var physics = new PhysicsWorld2D(new float2(0, -9.81f));
var collision = new TileMapCollision(physics, solidMap, index => index == 0);
var bodies = collision.BuildStatic(solidLayer);
Check(bodies == 2 && collision.BodyCount == 2, "run merge: 5+gap+2 -> 2 static bodies");

Check(physics.TryGetBody(collision.Bodies[0], out var run1), "body 1 readable");
Console.WriteLine($"run1: pos ({run1.Position.X},{run1.Position.Y})");
Check(MathF.Abs(run1.Position.X - 40) < 0.01f && MathF.Abs(run1.Position.Y - 8) < 0.01f, "run1 centre = (40, 8) px (5-tile run, bottom row)");
Check(physics.TryGetBody(collision.Bodies[1], out var run2), "body 2 readable");
Console.WriteLine($"run2: pos ({run2.Position.X},{run2.Position.Y})");
Check(MathF.Abs(run2.Position.X - 112) < 0.01f && MathF.Abs(run2.Position.Y - 8) < 0.01f, "run2 centre = (112, 8) px (2-tile run)");
collision.Clear();
Check(collision.BodyCount == 0, "Clear drops bookkeeping");

Console.WriteLine("TilemapSmoke OK");
