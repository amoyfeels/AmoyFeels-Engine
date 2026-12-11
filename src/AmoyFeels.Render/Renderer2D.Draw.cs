using System.Runtime.InteropServices;
using Brutal;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Draw side of the 2D sprite path (partial part of <see cref="Renderer"/>): queueing,
/// sorting, batch flush and teardown. See <c>Renderer2D.cs</c> for the API docs.
/// </summary>
public sealed partial class Renderer
{
    /// <summary>
    /// Queues one sprite into the current 2D batch (between <see cref="Begin2D"/> and
    /// <see cref="End2D"/>). Draw order: ascending <see cref="Sprite2D.Layer"/>, then call
    /// order within a layer. Sprites sharing texture + filter + material + blend batch
    /// into one draw call.
    /// </summary>
    public void DrawSprite(Texture2D texture, in Sprite2D sprite)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_spriteActive) throw new InvalidOperationException("DrawSprite must be called between Begin2D and End2D.");
        ArgumentNullException.ThrowIfNull(texture);
        if (_spriteSkip)
            return;

        _sprites.Add(new SpriteQueued { Texture = texture, Texture2 = null, Material = null, Sprite = sprite, Sequence = _spriteSequence++, Scissor = _scissor });
        _stats.SpritesSubmitted++;
    }

    /// <summary>
    /// Queues one sprite drawn through a custom <see cref="Material2D"/> (single texture).
    /// The material's blend mode wins over <see cref="Sprite2D.Blend"/>. Throws when the
    /// material samples a second texture — use the two-texture overload.
    /// </summary>
    public void DrawSprite(Material2D material, Texture2D texture, in Sprite2D sprite)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (material.UsesSecondTexture)
            throw new ArgumentException("This material samples a second texture — use the two-texture DrawSprite overload.", nameof(material));
        QueueSprite(material, texture, null, in sprite);
    }

    /// <summary>
    /// Queues one sprite drawn through a custom <see cref="Material2D"/> with a SECOND
    /// texture at set 1 (e.g. a palette strip sampled by the palette-swap material). The
    /// second texture's own <see cref="TextureFilter"/> picks its sampler. Throws when the
    /// material was not created with <c>usesSecondTexture</c>.
    /// </summary>
    public void DrawSprite(Material2D material, Texture2D texture, Texture2D secondTexture, in Sprite2D sprite)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(secondTexture);
        if (!material.UsesSecondTexture)
            throw new ArgumentException("This material samples one texture only — use the single-texture DrawSprite overload.", nameof(material));
        QueueSprite(material, texture, secondTexture, in sprite);
    }

    private void QueueSprite(Material2D? material, Texture2D texture, Texture2D? secondTexture, in Sprite2D sprite)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_spriteActive) throw new InvalidOperationException("DrawSprite must be called between Begin2D and End2D.");
        ArgumentNullException.ThrowIfNull(texture);
        if (material is { IsDisposed: true })
            throw new ObjectDisposedException(nameof(Material2D));
        if (_spriteSkip)
            return;

        _sprites.Add(new SpriteQueued { Texture = texture, Texture2 = secondTexture, Material = material, Sprite = sprite, Sequence = _spriteSequence++, Scissor = _scissor });
        _stats.SpritesSubmitted++;
    }

    /// <summary>
    /// Queues one arbitrary world-space quad between <see cref="Begin2D"/> and
    /// <see cref="End2D"/>; see <see cref="Quad2D"/> for the corner conventions. Shares the
    /// sprite batch exactly like <see cref="DrawSprite"/>: same layer sorting, same batching
    /// rules, whole texture sampled. Corner positions map continuously (no pixel-perfect
    /// anchor snapping), matching <see cref="OrthoCamera2D.WorldToScreen"/>.
    /// </summary>
    public void DrawQuad(Texture2D texture, in Quad2D quad)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Renderer));
        if (!_spriteActive) throw new InvalidOperationException("DrawQuad must be called between Begin2D and End2D.");
        ArgumentNullException.ThrowIfNull(texture);
        if (_spriteSkip)
            return;

        _sprites.Add(new SpriteQueued
        {
            Texture = texture,
            Texture2 = null,
            Material = null,
            Sprite = new Sprite2D { Color = quad.Color, Layer = quad.Layer, Blend = quad.Blend },
            Sequence = _spriteSequence++,
            Scissor = _scissor,
            IsQuad = true,
            C0 = quad.TopLeft,
            C1 = quad.TopRight,
            C2 = quad.BottomRight,
            C3 = quad.BottomLeft,
        });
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
            var count = _sprites.Count;
            var index = 0;
            while (index < count)
            {
                var chunk = Math.Min(MaxSpritesPerFlush, count - index);
                FlushChunk(index, chunk);
                index += chunk;
            }

            // The run loop left the last run's scissor bound — restore the caller's state.
            RecordScissor(in _scissor);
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

        // Claim this chunk's own region of the batch buffers (the write cursor is
        // per-frame; recorded draws read at submit, so nothing may be overwritten yet).
        EnsureSpriteQuadCapacity(_spriteQuadCursor + chunk);
        var baseQuad = _spriteQuadCursor;

        for (var i = 0; i < chunk; i++)
        {
            ref readonly var q = ref span[start + i];
            BuildCorners(in q, out var tl, out var tr, out var bl, out var br, out var uv0, out var uv1);

            var vi = (baseQuad + i) * 4;
            var effects = new float2(q.Sprite.Flash, q.Sprite.Desaturate);
            _spriteVertexPtr[vi + 0] = new SpriteVertex { Position = tl, Uv = uv0, Color = q.Sprite.Color, Effects = effects };
            _spriteVertexPtr[vi + 1] = new SpriteVertex { Position = tr, Uv = new float2(uv1.X, uv0.Y), Color = q.Sprite.Color, Effects = effects };
            _spriteVertexPtr[vi + 2] = new SpriteVertex { Position = bl, Uv = new float2(uv0.X, uv1.Y), Color = q.Sprite.Color, Effects = effects };
            _spriteVertexPtr[vi + 3] = new SpriteVertex { Position = br, Uv = uv1, Color = q.Sprite.Color, Effects = effects };

            var ii = (baseQuad + i) * 6;
            var b = (uint)(i * 4);   // chunk-local: the region bind below rebases it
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
        _spriteQuadCursor += chunk;
        var vertexOffsetBytes = baseQuad * 4 * SpriteVertexStride;
        var indexOffsetBytes = baseQuad * 6 * sizeof(uint);
        _allocator.FlushAllocation(
            _spriteVertexAllocation,
            new ByteSize64((ulong)vertexOffsetBytes),
            new ByteSize64((ulong)(chunk * 4 * SpriteVertexStride)));
        _allocator.FlushAllocation(
            _spriteIndexAllocation,
            new ByteSize64((ulong)indexOffsetBytes),
            new ByteSize64((ulong)(chunk * 6 * sizeof(uint))));

        _commandBuffer.BindVertexBuffers(0, [_spriteVertexBuffer], [new ByteSize64((ulong)vertexOffsetBytes)]);
        _commandBuffer.BindIndexBuffer(_spriteIndexBuffer, new ByteSize64((ulong)indexOffsetBytes), VkIndexType.UInt32);

        // Draw runs: consecutive sprites sharing texture + filter + material + blend bind
        // once and draw once. Pipeline + push constants are per run (blend mode and
        // material are pipeline state; material params ride the push block).
        var runStart = 0;
        for (var i = 1; i <= chunk; i++)
        {
            if (i < chunk && SameRun(span[start + i], span[start + runStart]))
                continue;

            var run = span[start + runStart];
            RecordScissor(run.Scissor);
            if (run.Material is { } material)
            {
                _commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, material.Pipeline);
                var materialPush = new MaterialPush { Proj = _spriteProj, Params = material.Params };
                _commandBuffer.PushConstants(
                    _materialPipelineLayout,
                    VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
                    0,
                    MemoryMarshal.AsBytes(new ReadOnlySpan<MaterialPush>(ref materialPush))
                );
            }
            else
            {
                _commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, _spritePipelines[(int)run.Sprite.Blend]);
                var push = new SpritePush { Proj = _spriteProj };
                _commandBuffer.PushConstants(
                    _pipelineLayout,
                    VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
                    0,
                    MemoryMarshal.AsBytes(new ReadOnlySpan<SpritePush>(ref push))
                );
            }

            var set0 = GetSet2D(run.Texture);
            if (run.Material is not null && run.Texture2 is { } second)
            {
                var set1 = GetSet2D(second);
                _commandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics, _materialPipelineLayout, 0, [set0, set1], []);
            }
            else if (run.Material is not null)
            {
                _commandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics, _materialPipelineLayout, 0, [set0], []);
            }
            else
            {
                _commandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics, _pipelineLayout, 0, [set0], []);
            }
            _stats.TextureBinds++;
            _commandBuffer.DrawIndexed((i - runStart) * 6, 1, runStart * 6, 0, 0);
            _stats.DrawCalls++;
            runStart = i;
        }
    }

    private static bool SameRun(in SpriteQueued a, in SpriteQueued b) =>
        ReferenceEquals(a.Texture, b.Texture) && a.Texture.Filter == b.Texture.Filter
        && ReferenceEquals(a.Material, b.Material) && ReferenceEquals(a.Texture2, b.Texture2)
        && a.Sprite.Blend == b.Sprite.Blend && a.Scissor.Equals(b.Scissor);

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
        if (q.IsQuad)
        {
            tl = WorldToScreenPx(q.C0);
            tr = WorldToScreenPx(q.C1);
            br = WorldToScreenPx(q.C2);
            bl = WorldToScreenPx(q.C3);
            uv0 = new float2(0, 0);
            uv1 = new float2(1, 1);
            return;
        }

        var sprite = q.Sprite;
        var w = sprite.Size.X * _spriteScaleX;
        var h = sprite.Size.Y * _spriteScaleY;

        var posScreen = WorldToScreenPx(sprite.Position);
        var px = posScreen.X;
        var py = posScreen.Y;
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

        var totalRot = sprite.Rotation + _spriteCamRot;
        if (totalRot != 0)
        {
            var cos = MathF.Cos(totalRot);
            var sin = MathF.Sin(totalRot);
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

    /// <summary>World (Y-up) to screen px (Y-down) through the batch's cached camera scales — the same mapping as OrthoCamera2D.WorldToScreen for the current Begin2D area.</summary>
    private float2 WorldToScreenPx(float2 world)
    {
        var dx = world.X - _spriteCamX;
        var dy = world.Y - _spriteCamY;
        if (_spriteCamRot != 0f)
            (dx, dy) = (dx * _spriteCamCos - dy * _spriteCamSin, dx * _spriteCamSin + dy * _spriteCamCos);
        return new float2(dx * _spriteScaleX + _spriteHalfW, _spriteHalfH - dy * _spriteScaleY);
    }

    /// <summary>
    /// Grows the batch buffers so quads [0, <paramref name="quads"/>) fit in this frame.
    /// Growth RETIRES the current buffers rather than replacing them in place: draws
    /// already recorded this frame still bind the old ones (their regions are intact),
    /// and the retired pair is destroyed at the next BeginFrame, after the frame fence
    /// has proven the GPU finished with them. No copy is needed — past regions of the
    /// new buffers are never read (every bind carries its own offsets).
    /// </summary>
    private unsafe void EnsureSpriteQuadCapacity(int quads)
    {
        if (quads <= _spriteQuadCapacity)
            return;

        var newCapacity = Math.Max(quads, _spriteQuadCapacity * 2);
        var vertexBytes = newCapacity * 4 * SpriteVertexStride;
        _allocator.CreateBuffer(
            new VkBufferCreateInfo { Size = new ByteSize64((ulong)vertexBytes), Usage = VkBufferUsageFlags.VertexBufferBit },
            new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
            },
            out var newVertexBuffer,
            out var newVertexAllocation,
            out var vertexInfo
        );
        var indexBytes = newCapacity * 6 * sizeof(uint);
        _allocator.CreateBuffer(
            new VkBufferCreateInfo { Size = new ByteSize64((ulong)indexBytes), Usage = VkBufferUsageFlags.IndexBufferBit },
            new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
            },
            out var newIndexBuffer,
            out var newIndexAllocation,
            out var indexInfo
        );

        _retiredSpriteBuffers.Add((_spriteVertexBuffer, _spriteVertexAllocation, _spriteIndexBuffer, _spriteIndexAllocation));
        _spriteVertexBuffer = newVertexBuffer;
        _spriteVertexAllocation = newVertexAllocation;
        _spriteVertexPtr = (SpriteVertex*)vertexInfo.PMappedData;
        _spriteIndexBuffer = newIndexBuffer;
        _spriteIndexAllocation = newIndexAllocation;
        _spriteIndexPtr = (uint*)indexInfo.PMappedData;
        _spriteQuadCapacity = newCapacity;
    }

    /// <summary>
    /// Per-frame batch state: rewinds the write cursor and destroys the buffers retired
    /// by mid-frame growth. Called from BeginFrame after the frame fence wait — the
    /// earliest point where the GPU is guaranteed done with the previous frame's
    /// recorded draws.
    /// </summary>
    private void ResetSpriteBatchFrame()
    {
        _spriteQuadCursor = 0;
        foreach (var (vb, va, ib, ia) in _retiredSpriteBuffers)
        {
            _allocator.DestroyBuffer(vb, va);
            _allocator.DestroyBuffer(ib, ia);
        }
        _retiredSpriteBuffers.Clear();
    }

    /// <summary>Destroys the 2D resources (batch buffers, sprite pipeline, 2D samplers). Called from Dispose.</summary>
    private void Dispose2DSupport()
    {
        if (!_sprite2DReady)
            return;
        _sprite2DReady = false;
        _spriteActive = false;
        _sprites.Clear();

        DisposeMaterialSupport();
        ResetSpriteBatchFrame();
        _allocator.DestroyBuffer(_spriteVertexBuffer, _spriteVertexAllocation);
        _allocator.DestroyBuffer(_spriteIndexBuffer, _spriteIndexAllocation);
        foreach (var pipeline in _spritePipelines)
            _device.DestroyPipeline(pipeline, null);
        foreach (var sampler in _texture2DSamplers)
            _device.DestroySampler(sampler, null);
    }
}
