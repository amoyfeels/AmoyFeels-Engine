using AmoyFeels.Numerics;

namespace AmoyFeels.Tilemaps;

/// <summary>
/// A layered grid of tile indices. Coordinate convention (matches
/// <see cref="TileMapDraw"/> and the sprite world): x grows RIGHT, row y = 0 is the
/// TOP row of the map (like a spreadsheet), and the world is Y-UP — so increasing y
/// walks DOWN the map. Tile value -1 = empty; values ≥ 0 are <see cref="TileSet"/>
/// indices (the map stores raw ints and does not validate against any set).
///
/// Storage is one int[] per layer, row-major from the top-left cell.
/// </summary>
public sealed class TileMap
{
    /// <summary>Map width in tiles.</summary>
    public int Width { get; }

    /// <summary>Map height in tiles.</summary>
    public int Height { get; }

    /// <summary>World size of one tile in pixels (square).</summary>
    public int TileSizePx { get; }

    readonly List<int[]> _layers = [];
    readonly List<string> _names = [];

    /// <summary>Number of layers added so far.</summary>
    public int LayerCount => _layers.Count;

    /// <summary>Creates an empty map (no layers — call <see cref="AddLayer"/>).</summary>
    public TileMap(int width, int height, int tileSizePx)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Map dimensions must be positive.");
        if (tileSizePx <= 0)
            throw new ArgumentOutOfRangeException(nameof(tileSizePx), "Tile size must be positive.");

        Width = width;
        Height = height;
        TileSizePx = tileSizePx;
    }

    /// <summary>Adds an empty layer and returns its index (0-based, insertion order).</summary>
    public int AddLayer(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _layers.Add(new int[Width * Height]);
        Array.Fill(_layers[^1], -1);
        _names.Add(name);
        return _layers.Count - 1;
    }

    /// <summary>Name of a layer. Throws for indices outside [0, <see cref="LayerCount"/>).</summary>
    public string LayerName(int layer) => _names[CheckLayer(layer)];

    /// <summary>Tile index at (x, y) on a layer; -1 = empty. Throws for out-of-range arguments.</summary>
    public int GetTile(int layer, int x, int y)
    {
        CheckCell(layer, x, y);
        return _layers[layer][y * Width + x];
    }

    /// <summary>
    /// Sets the tile index at (x, y) on a layer; -1 = empty. Values are stored raw
    /// (validation against a <see cref="TileSet"/> happens at draw time). Throws for
    /// out-of-range arguments or an index below -1.
    /// </summary>
    public void SetTile(int layer, int x, int y, int index)
    {
        CheckCell(layer, x, y);
        if (index < -1)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Tile index must be -1 (empty) or higher.");
        _layers[layer][y * Width + x] = index;
    }

    int CheckLayer(int layer)
    {
        if (layer < 0 || layer >= _layers.Count)
            throw new ArgumentOutOfRangeException(nameof(layer), layer, $"Layer must be in [0, {_layers.Count}).");
        return layer;
    }

    void CheckCell(int layer, int x, int y)
    {
        CheckLayer(layer);
        if (x < 0 || x >= Width)
            throw new ArgumentOutOfRangeException(nameof(x), x, $"x must be in [0, {Width}).");
        if (y < 0 || y >= Height)
            throw new ArgumentOutOfRangeException(nameof(y), y, $"y must be in [0, {Height}).");
    }
}
