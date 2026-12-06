using System.Text;
using AmoyFeels.Numerics;

namespace AmoyFeels.Tilemaps;

/// <summary>
/// Persistence for <see cref="TileMap"/>: a compact binary container and a Tiled CSV
/// importer. Hand-rolled binary I/O (no reflection, AOT-safe).
///
/// ATIL v1 format (little-endian):
///   "ATIL" magic | byte version=1 | int32 width | int32 height | int32 tileSizePx |
///   int32 layerCount | per layer: int32 nameByteLen + UTF-8 name + width·height int32
///   tiles (row-major, row 0 = TOP, -1 = empty).
/// </summary>
public static class TileMapIO
{
    const uint Magic = 0x4C49_5441; // "ATIL" little-endian
    const byte Version = 1;

    /// <summary>Saves a map (all layers, names and raw tiles) to <paramref name="path"/>.</summary>
    public static void Save(TileMap map, string path)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentException.ThrowIfNullOrEmpty(path);

        using var stream = File.Create(path);
        using var w = new BinaryWriter(stream, Encoding.UTF8);

        w.Write(Magic);
        w.Write(Version);
        w.Write(map.Width);
        w.Write(map.Height);
        w.Write(map.TileSizePx);
        w.Write(map.LayerCount);

        for (var layer = 0; layer < map.LayerCount; layer++)
        {
            var name = Encoding.UTF8.GetBytes(map.LayerName(layer));
            w.Write(name.Length);
            w.Write(name);
            for (var y = 0; y < map.Height; y++)
                for (var x = 0; x < map.Width; x++)
                    w.Write(map.GetTile(layer, x, y));
        }
    }

    /// <summary>
    /// Loads a map saved by <see cref="Save"/>. Throws <see cref="InvalidDataException"/>
    /// for bad magic, an unknown version or truncated data.
    /// </summary>
    public static TileMap Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        using var stream = File.OpenRead(path);
        using var r = new BinaryReader(stream, Encoding.UTF8);

        if (r.ReadUInt32() != Magic)
            throw new InvalidDataException("Not an ATIL tilemap file (bad magic).");
        var version = r.ReadByte();
        if (version != Version)
            throw new InvalidDataException($"Unsupported ATIL version {version} (expected {Version}).");

        var map = ReadGuarded(path, r, out var width, out var height, out var tileSize, out var layerCount);

        for (var layer = 0; layer < layerCount; layer++)
        {
            var nameLen = r.ReadInt32();
            if (nameLen < 0 || nameLen > 4096)
                throw new InvalidDataException("Corrupt layer name length.");
            var name = Encoding.UTF8.GetString(r.ReadBytes(nameLen));
            var index = map.AddLayer(name);
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    map.SetTile(index, x, y, r.ReadInt32());
        }

        return map;
    }

    static TileMap ReadGuarded(string path, BinaryReader r, out int width, out int height, out int tileSize, out int layerCount)
    {
        try
        {
            width = r.ReadInt32();
            height = r.ReadInt32();
            tileSize = r.ReadInt32();
            layerCount = r.ReadInt32();
        }
        catch (EndOfStreamException e)
        {
            throw new InvalidDataException($"Truncated ATIL header in '{path}'.", e);
        }

        if (width <= 0 || height <= 0 || tileSize <= 0 || layerCount < 0 || layerCount > 1024)
            throw new InvalidDataException("Corrupt ATIL header values.");
        return new TileMap(width, height, tileSize);
    }

    /// <summary>
    /// Builds a map from Tiled's "Export as CSV" output — one CSV string per layer
    /// (rows separated by '\n', cells by ','), plus matching layer names and a tile size.
    ///
    /// Index mapping (documented because CSV cannot express both conventions):
    ///   cell ≤ 0  → EMPTY (-1). This accepts BOTH empty markers — Tiled's 0 and our -1.
    ///   cell ≥ 1  → tile index cell−1 (Tiled gids are 1-based; ours are 0-based).
    /// So to import our tile 0 from CSV, write 1. Blank cells are treated as empty.
    /// All layers must share the same dimensions.
    /// </summary>
    public static TileMap FromCsvLayers(string[] layerCsvs, int tileSizePx, string[] layerNames)
    {
        ArgumentNullException.ThrowIfNull(layerCsvs);
        ArgumentNullException.ThrowIfNull(layerNames);
        if (layerCsvs.Length == 0)
            throw new ArgumentException("At least one layer is required.", nameof(layerCsvs));
        if (layerCsvs.Length != layerNames.Length)
            throw new ArgumentException("layerCsvs and layerNames must have the same length.");

        var parsed = new List<int[,]>(layerCsvs.Length);
        var width = -1;
        var height = -1;

        foreach (var csv in layerCsvs)
        {
            var rows = csv.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
            if (width == -1)
            {
                height = rows.Length;
                width = rows[0].Split(',').Length;
                if (width == 0 || height == 0)
                    throw new ArgumentException("CSV layer is empty.", nameof(layerCsvs));
            }

            if (rows.Length != height)
                throw new ArgumentException("All CSV layers must have the same number of rows.");

            var grid = new int[width, height];
            for (var y = 0; y < height; y++)
            {
                var cells = rows[y].Split(',');
                if (cells.Length != width)
                    throw new ArgumentException($"CSV row {y} has {cells.Length} cells, expected {width}.");
                for (var x = 0; x < width; x++)
                {
                    var cell = cells[x].Trim();
                    if (cell.Length == 0)
                    {
                        grid[x, y] = -1;
                        continue;
                    }

                    if (!int.TryParse(cell, out var value))
                        throw new FormatException($"CSV cell ({x},{y}) is not an integer: '{cell}'.");
                    grid[x, y] = value <= 0 ? -1 : value - 1;
                }
            }
            parsed.Add(grid);
        }

        var map = new TileMap(width, height, tileSizePx);
        for (var layer = 0; layer < parsed.Count; layer++)
        {
            var index = map.AddLayer(layerNames[layer]);
            var grid = parsed[layer];
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    map.SetTile(index, x, y, grid[x, y]);
        }
        return map;
    }
}
