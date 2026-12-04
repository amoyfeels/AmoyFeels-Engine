using System.Runtime.InteropServices;
using Brutal;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;

namespace AmoyFeels.Render;

/// <summary>
/// Draw side of the 2D sprite path (partial part of <see cref="Renderer"/>): queueing,
/// sorting, batch flush and teardown. See <c>Renderer2D.cs</c> for the API docs.
/// </summary>
public sealed partial class Renderer
{
    /// <summary>
    /// Queues one sprite into the current 2D batch (between <see cref="Begin2D"/> and
    /// <see cref="End2D"/>). Draw order: ascending <see cref="Sprite2D.Layer"/>, then call
    /// order within a layer. Same texture + filter runs batch into one draw call.
    /// </summary>
    public void DrawSprite(Texture2D texture, in Sprite2D sprite)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_spriteActive) throw new InvalidOperationException("DrawSprite must be called between Begin2D and End2D.");
        ArgumentNullException.ThrowIfNull(texture);
        if (_spriteSkip)
            return;

        _sprites.Add(new SpriteQueued { Texture = texture, Sprite = sprite, Sequence = _spriteSequence++ });
        _stats.SpritesSubmitted++;
    }

    /// <summary>
    /// Ends the 2D batch: sorts sprites (ascending Layer, call order within a layer),
    /// generates screen-space quad vertices and draws them batched. Safe no-op on a
    /// skipped (minimized) frame. Must pair with <see cref="Begin2D"/>.
    /// </summary>
    public void End2D()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_spriteActive) throw new InvalidOperationException("End2D called without Begin2D.");
        _spriteActive = false;
        if (_spriteSkip || _sprites.Count == 0)
        {
            _sprites.Clear();
            return;
        }

        // Layer first, then call order. The composite (Layer, Sequence) key is unique, so
        // the sort is fully ordered regardless of List.Sort's instability.
        _sprites.Sort((a, b) =>
        {
            var byLayer = a.Sprite.Layer.CompareTo(b.Sprite.Layer);
            return byLayer != 0 ? byLayer : a.Sequence.CompareTo(b.Sequence);
        });

        unsafe
        {
            _commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, _spritePipeline);

            var push = new SpritePush { Proj = _spriteProj };
            _commandBuffer.PushConstants(
                _pipelineLayout,
                VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
                0,
                MemoryMarshal.AsBytes(new ReadOnlySpan<SpritePush>(ref push))
            );

            var count = _sprites.Count;
            var index = 0;
            while (index < count)
            {
                var chunk = Math.Min(MaxSpritesPerFlush, count - index);
                FlushChunk(index, chunk);
                index += chunk;
            }
        }

        // Counter seam: the v1 batcher draws everything it queued, so culled is 0 unless
        // a future batcher-level culling pass drops sprites before the vertex buffer.
        _stats.SpritesCulled = _stats.SpritesSubmitted - _stats.SpritesDrawn;
        _sprites.Clear();
    }

    /// <summary>Writes one chunk of quads to the mapped buffers and records its draw runs.</summary>
    private unsafe void FlushChunk(int start, int chunk)
    {
        var span = CollectionsMarshal.AsSpan(_sprites);
        _stats.Batches++;

        for (var i = 0; i < chunk; i++)
        {
            ref readonly var q = ref span[start + i];
            BuildCorners(in q, out var tl, out var tr, out var bl, out var br, out var uv0, out var uv1);

            var vi = i * 4;
            _spriteVertexPtr[vi + 0] = new SpriteVertex { Position = tl, Uv = uv0, Color = q.Sprite.Color };
            _spriteVertexPtr[vi + 1] = new SpriteVertex { Position = tr, Uv = new float2(uv1.X, uv0.Y), Color = q.Sprite.Color };
            _spriteVertexPtr[vi + 2] = new SpriteVertex { Position = bl, Uv = new float2(uv0.X, uv1.Y), Color = q.Sprite.Color };
            _spriteVertexPtr[vi + 3] = new SpriteVertex { Position = br, Uv = uv1, Color = q.Sprite.Color };

            var ii = i * 6;
            var b = (uint)vi;
            _spriteIndexPtr[ii + 0] = b;
            _spriteIndexPtr[ii + 1] = b + 1;
            _spriteIndexPtr[ii + 2] = b + 2;
            _spriteIndexPtr[ii + 3] = b + 2;
            _spriteIndexPtr[ii + 4] = b + 1;
            _spriteIndexPtr[ii + 5] = b + 3;
        }

        _stats.SpritesDrawn += chunk;
        _stats.Vertices += chunk * 4;
        _stats.Indices += chunk * 6;
        _allocator.FlushAllocation(
            _spriteVertexAllocation,
            ByteSize.Zero,
            new ByteSize64((ulong)(chunk * 4 * SpriteVertexStride)));
        _allocator.FlushAllocation(
            _spriteIndexAllocation,
            ByteSize.Zero,
            new ByteSize64((ulong)(chunk * 6 * sizeof(uint))));

        _commandBuffer.BindVertexBuffers(0, [_spriteVertexBuffer], [new ByteSize64(0)]);
        _commandBuffer.BindIndexBuffer(_spriteIndexBuffer, new ByteSize64(0), VkIndexType.UInt32);

        // Draw runs: consecutive sprites sharing texture + filter bind once and draw once.
        var runStart = 0;
        for (var i = 1; i <= chunk; i++)
        {
            if (i < chunk && SameRun(span[start + i], span[start + runStart]))
                continue;

            var run = span[start + runStart];
            var set = run.Texture.Filter == TextureFilter.Nearest ? run.Texture.Set2DNearest : run.Texture.Set2DLinear;
            _commandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics, _pipelineLayout, 0, [set], []);
            _stats.TextureBinds++;
            _commandBuffer.DrawIndexed((i - runStart) * 6, 1, runStart * 6, 0, 0);
            _stats.DrawCalls++;
            runStart = i;
        }
    }

    private static bool SameRun(in SpriteQueued a, in SpriteQueued b) =>
        ReferenceEquals(a.Texture, b.Texture) && a.Texture.Filter == b.Texture.Filter;

    /// <summary>
    /// Builds the four screen-pixel corners and UV pair for one sprite: world (Y-up) →
    /// screen px (Y-down) via the camera scales, optional origin snapping (pixel-perfect),
    /// then rotation around Origin (clockwise on screen).
    /// </summary>
    private void BuildCorners(
        in SpriteQueued q,
        out float2 tl,
        out float2 tr,
        out float2 bl,
        out float2 br,
        out float2 uv0,
        out float2 uv1)
    {
        var sprite = q.Sprite;
        var w = sprite.Size.X * _spriteScaleX;
        var h = sprite.Size.Y * _spriteScaleY;

        var px = (sprite.Position.X - _spriteCamX) * _spriteScaleX + _spriteHalfW;
        var py = _spriteHalfH - (sprite.Position.Y - _spriteCamY) * _spriteScaleY;
        if (_spritePixelPerfect)
        {
            px = MathF.Round(px);
            py = MathF.Round(py);
        }

        var ox = sprite.Origin.X;
        var oy = sprite.Origin.Y;

        // Corner offsets from the origin point (screen px, y-down).
        var tlo = new float2(-ox * w, -oy * h);
        var tro = new float2((1 - ox) * w, -oy * h);
        var blo = new float2(-ox * w, (1 - oy) * h);
        var bro = new float2((1 - ox) * w, (1 - oy) * h);

        if (sprite.Rotation != 0)
        {
            var cos = MathF.Cos(sprite.Rotation);
            var sin = MathF.Sin(sprite.Rotation);
            tlo = Rotate(tlo, cos, sin);
            tro = Rotate(tro, cos, sin);
            blo = Rotate(blo, cos, sin);
            bro = Rotate(bro, cos, sin);
        }

        tl = new float2(px + tlo.X, py + tlo.Y);
        tr = new float2(px + tro.X, py + tro.Y);
        bl = new float2(px + blo.X, py + blo.Y);
        br = new float2(px + bro.X, py + bro.Y);

        // UVs: degenerate UvMin == UvMax means the whole texture (Sprite2D's zero default).
        float u0, v0, u1, v1;
        if (sprite.UvMin.X == sprite.UvMax.X && sprite.UvMin.Y == sprite.UvMax.Y)
        {
            u0 = 0;
            v0 = 0;
            u1 = 1;
            v1 = 1;
        }
        else
        {
            u0 = sprite.UvMin.X;
            v0 = sprite.UvMin.Y;
            u1 = sprite.UvMax.X;
            v1 = sprite.UvMax.Y;
        }

        if (sprite.FlipX)
            (u0, u1) = (u1, u0);
        if (sprite.FlipY)
            (v0, v1) = (v1, v0);

        uv0 = new float2(u0, v0);
        uv1 = new float2(u1, v1);
    }

    private static float2 Rotate(float2 v, float cos, float sin) =>
        new(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);

    /// <summary>Destroys the 2D resources (batch buffers, sprite pipeline, 2D samplers). Called from Dispose.</summary>
    private void Dispose2DSupport()
    {
        if (!_sprite2DReady)
            return;
        _sprite2DReady = false;
        _spriteActive = false;
        _sprites.Clear();

        _allocator.DestroyBuffer(_spriteVertexBuffer, _spriteVertexAllocation);
        _allocator.DestroyBuffer(_spriteIndexBuffer, _spriteIndexAllocation);
        _device.DestroyPipeline(_spritePipeline, null);
        _device.DestroySampler(_texture2DLinearSampler, null);
        _device.DestroySampler(_texture2DNearestSampler, null);
    }
}
