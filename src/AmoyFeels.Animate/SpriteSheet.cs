using AmoyFeels.Numerics;

namespace AmoyFeels.Animate;

/// <summary>
/// Slices one sprite-sheet texture into equally sized frames laid out row-major,
/// frame 0 at the TOP-LEFT of the sheet, filling rows left to right, top to bottom.
///
/// UV convention (row-0-is-TOP) matches the renderer: frame row 0 maps to
/// v near 0 (the top of the texture image), consistent with Sprite2D.UvMin being
/// the top-left corner of the sampled region. Frames come back with
/// <see cref="AnimationFrame.Duration"/> = 0 — an <see cref="AnimationClip"/> fills
/// that with its default frame duration, or you set durations yourself.
///
/// <c>paddingPx</c> is the gap in pixels BETWEEN adjacent frames (columns and rows).
/// Frames start flush at (0,0); the effective cell step is frameSize + padding. The
/// sheet must be large enough to hold all <c>frameCount</c> cells.
/// </summary>
public sealed class SpriteSheet
{
    private readonly AnimationFrame[] _frames;

    /// <summary>
    /// Slices a sheet. Throws on non-positive sizes or a <paramref name="frameCount"/>
    /// larger than the sheet can hold at the given frame size and padding.
    /// </summary>
    public SpriteSheet(
        int sheetWidthPx,
        int sheetHeightPx,
        int frameWidthPx,
        int frameHeightPx,
        int frameCount,
        int paddingPx = 0)
    {
        if (sheetWidthPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(sheetWidthPx), sheetWidthPx, "Sheet width must be positive.");
        if (sheetHeightPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(sheetHeightPx), sheetHeightPx, "Sheet height must be positive.");
        if (frameWidthPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameWidthPx), frameWidthPx, "Frame width must be positive.");
        if (frameHeightPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameHeightPx), frameHeightPx, "Frame height must be positive.");
        if (frameCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, "Frame count must be positive.");
        if (paddingPx < 0)
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Padding must be >= 0.");

        var stepX = frameWidthPx + paddingPx;
        var stepY = frameHeightPx + paddingPx;
        var columns = (sheetWidthPx + paddingPx) / stepX;
        var rows = (sheetHeightPx + paddingPx) / stepY;

        if (frameCount > columns * rows)
            throw new ArgumentException(
                $"A {sheetWidthPx}x{sheetHeightPx} sheet holds at most {columns * rows} frames of " +
                $"{frameWidthPx}x{frameHeightPx} with {paddingPx}px padding, but {frameCount} were requested.",
                nameof(frameCount));

        _frames = new AnimationFrame[frameCount];
        for (var i = 0; i < frameCount; i++)
        {
            var col = i % columns;
            var row = i / columns;
            var x0 = col * stepX;
            var y0 = row * stepY;

            _frames[i] = new AnimationFrame
            {
                UvMin = new float2((float)x0 / sheetWidthPx, (float)y0 / sheetHeightPx),
                UvMax = new float2((float)(x0 + frameWidthPx) / sheetWidthPx, (float)(y0 + frameHeightPx) / sheetHeightPx),
                Duration = 0f,
            };
        }
    }

    /// <summary>Number of frames sliced from the sheet.</summary>
    public int FrameCount => _frames.Length;

    /// <summary>
    /// The frame at <paramref name="index"/> (0-based, row-major from the top-left).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">index is outside 0..FrameCount-1.</exception>
    public AnimationFrame Frame(int index)
    {
        if ((uint)index >= (uint)_frames.Length)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"Sheet has {FrameCount} frames.");
        return _frames[index];
    }

    /// <summary>
    /// All frames in row-major order. The array is owned by the sheet — treat it as
    /// read-only (per-frame Duration customisation belongs to clip construction).
    /// </summary>
    public AnimationFrame[] AllFrames() => _frames;
}
