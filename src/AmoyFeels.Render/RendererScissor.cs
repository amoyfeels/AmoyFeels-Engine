using Brutal.VulkanApi;

namespace AmoyFeels;

/// <summary>
/// Scissor clipping (partial part of <see cref="Renderer"/>): a clip rectangle in the
/// CURRENT block's screen pixels, honoured by immediate draws and captured per queued
/// sprite/quad — the 2D batch breaks runs on a scissor change exactly like it does for
/// blend mode, so call order decides the result even though the batch sorts by layer.
///
/// BLOCK SEMANTICS — the rectangle lives in the current block's pixels (the window
/// normally, the render target between BeginTarget/EndTarget) and resets to unclipped at
/// every block boundary, so a clip can never leak across frames or target passes. Stencil
/// masking is deliberately absent: scissor covers the clipping games actually ask for
/// (clipped minimaps, reveal rects, panel cutouts); stencil arrives when a real mask
/// demo demands it.
/// </summary>
public sealed partial class Renderer
{
    /// <summary>A clip rectangle in block pixels. Disabled = the whole block.</summary>
    internal readonly struct ScissorRect : IEquatable<ScissorRect>
    {
        public readonly bool Enabled;
        public readonly int X;
        public readonly int Y;
        public readonly int Width;
        public readonly int Height;

        public ScissorRect(int x, int y, int width, int height)
        {
            Enabled = true;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Equals(ScissorRect other) =>
            Enabled == other.Enabled && X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

        public override bool Equals(object? obj) => obj is ScissorRect other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Enabled, X, Y, Width, Height);
    }

    private ScissorRect _scissor;

    /// <summary>
    /// Clips everything drawn afterwards to the rectangle (block pixels, origin top-left,
    /// Y-down like the screen). Sprites and quads queued after this call carry the clip
    /// individually — each draw run records its own scissor — so the clip applies even
    /// after the batch reorders by layer. Immediate draws (<c>Draw</c>, <c>DrawTextured</c>,
    /// post-FX passes) are clipped from the call onwards. Negative sizes throw; a
    /// rectangle reaching past the block is clipped short by the rasterizer.
    /// </summary>
    public void SetScissor(int x, int y, int width, int height)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (width < 0) throw new ArgumentOutOfRangeException(nameof(width), "Scissor width must not be negative.");
        if (height < 0) throw new ArgumentOutOfRangeException(nameof(height), "Scissor height must not be negative.");

        _scissor = new ScissorRect(x, y, width, height);
        if (_frameOpen && !_frameSkipped && (_mainBlockOpen || _targetOpen is not null))
            RecordScissor(in _scissor);
    }

    /// <summary>Removes the clip — everything drawn afterwards covers the whole block again.</summary>
    public void ResetScissor()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));

        _scissor = default;
        if (_frameOpen && !_frameSkipped && (_mainBlockOpen || _targetOpen is not null))
            RecordScissor(in _scissor);
    }

    /// <summary>Block boundaries start unclipped (BeginFrame/BeginTarget/EndTarget call this).</summary>
    internal void ResetScissorState() => _scissor = default;

    /// <summary>Records the scissor dynamic state for the open block.</summary>
    private void RecordScissor(in ScissorRect scissor)
    {
        if (scissor.Enabled)
        {
            // Vulkan requires VkOffset2D.x >= 0 and y >= 0; clamp negative origins and trim extent.
            var x = scissor.X;
            var y = scissor.Y;
            var w = scissor.Width;
            var h = scissor.Height;
            if (x < 0) { w = Math.Max(0, w + x); x = 0; }
            if (y < 0) { h = Math.Max(0, h + y); y = 0; }
            _commandBuffer.SetScissor(0, [new VkRect2D(w, h) { Offset = new VkOffset2D(x, y) }]);
        }
        else
        {
            _commandBuffer.SetScissor(0, [new VkRect2D(new VkExtent2D(_renderWidth, _renderHeight))]);
        }
    }
}
