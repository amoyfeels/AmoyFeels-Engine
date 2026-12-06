using AmoyFeels.Numerics;
using AmoyFeels.Render;

namespace AmoyFeels.Tilemaps;

/// <summary>
/// A grid tileset over one tilesheet texture: tile 0 is the TOP-LEFT cell, counting
/// row-major (right, then down) — the same reading order as a spreadsheet. UVs follow
/// the texture's top-left origin (UvMin = tile top-left, UvMax = tile bottom-right).
///
/// v1: no padding/margin/spacing between cells, and the sheet's width/height must be
/// a whole number of tiles for full coverage — Columns = Width / TileWidth (integer
/// division; any leftover edge strip is never sampled).
///
/// The size-only constructor builds a headless set (no GPU texture) for tools and
/// tests: <see cref="Texture"/> is null and <see cref="TileMapDraw.Draw"/> refuses it.
/// </summary>
public sealed class TileSet
{
    /// <summary>The tilesheet this set samples, or null for a headless (size-only) set.</summary>
    public Texture2D? Texture { get; }

    /// <summary>Tile width in texels.</summary>
    public int TileWidth { get; }

    /// <summary>Tile height in texels.</summary>
    public int TileHeight { get; }

    /// <summary>Tiles per row (texture width / tile width, integer division).</summary>
    public int Columns { get; }

    /// <summary>Rows in the sheet (texture height / tile height, integer division).</summary>
    public int Rows { get; }

    /// <summary>Columns × Rows.</summary>
    public int TileCount => Columns * Rows;

    readonly int _textureWidth;
    readonly int _textureHeight;

    /// <summary>Creates a set over a live tilesheet texture.</summary>
    public TileSet(Texture2D texture, int tileWidth, int tileHeight)
        : this(texture, texture.Width, texture.Height, tileWidth, tileHeight)
    {
    }

    /// <summary>
    /// Creates a headless set from sheet dimensions only (no texture): the UV maths is
    /// identical, so tools and tests can validate layouts without a GPU.
    /// </summary>
    public TileSet(int textureWidth, int textureHeight, int tileWidth, int tileHeight)
        : this(null, textureWidth, textureHeight, tileWidth, tileHeight)
    {
    }

    TileSet(Texture2D? texture, int textureWidth, int textureHeight, int tileWidth, int tileHeight)
    {
        if (textureWidth <= 0 || textureHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(textureWidth), "Texture dimensions must be positive.");
        if (tileWidth <= 0 || tileHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(tileWidth), "Tile dimensions must be positive.");

        Texture = texture;
        _textureWidth = textureWidth;
        _textureHeight = textureHeight;
        TileWidth = tileWidth;
        TileHeight = tileHeight;
        Columns = textureWidth / tileWidth;
        Rows = textureHeight / tileHeight;

        if (Columns == 0 || Rows == 0)
            throw new ArgumentException("Tile is larger than the texture sheet.");
    }

    /// <summary>
    /// UV rectangle of one tile. Index is row-major from the TOP-LEFT cell
    /// (0 = top-left, 1 = its right neighbour …). Throws for indices outside
    /// [0, <see cref="TileCount"/>).
    /// </summary>
    public (float2 UvMin, float2 UvMax) UvFor(int index)
    {
        if (index < 0 || index >= TileCount)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"Tile index must be in [0, {TileCount}).");

        var col = index % Columns;
        var row = index / Columns;

        var u0 = col * TileWidth / (float)_textureWidth;
        var v0 = row * TileHeight / (float)_textureHeight;
        var u1 = (col + 1) * TileWidth / (float)_textureWidth;
        var v1 = (row + 1) * TileHeight / (float)_textureHeight;
        return (new float2(u0, v0), new float2(u1, v1));
    }
}
