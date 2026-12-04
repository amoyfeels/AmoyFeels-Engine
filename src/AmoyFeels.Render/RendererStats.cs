namespace AmoyFeels.Render;

/// <summary>
/// Renderer counters for tooling: the "stats for nerds" panel, the stress benchmark and
/// self-tests. Pure counters — no timing lives in the renderer (callers measure time).
///
/// Counting window: the per-frame counters cover ONE frame. They reset at
/// <c>Renderer.BeginFrame</c> and accumulate across every draw pass in that frame
/// (several Begin2D/End2D batches and 3D draws), so they are live-but-partial during
/// the frame (the in-frame ImGui overlay sees the scene's numbers; ImGui itself draws
/// outside these counters) and complete after <c>EndFrame</c>, until the next
/// <c>BeginFrame</c> resets them. <see cref="Frames"/> is the one exception: monotonic,
/// never reset.
///
/// Definitions:
/// <list type="bullet">
/// <item><see cref="DrawCalls"/> — recorded draw commands: every 2D batch run
/// (one DrawIndexed per run of sprites sharing texture + filter) plus each 3D
/// <c>Draw</c>/<c>DrawTextured</c>.</item>
/// <item><see cref="Batches"/> — 2D batch flushes: chunks of up to 2048 sprites written
/// to the shared vertex/index buffer. More than one means the frame overflowed a chunk.</item>
/// <item><see cref="SpritesSubmitted"/> — sprites queued via <c>DrawSprite</c>.</item>
/// <item><see cref="SpritesDrawn"/> — sprites that reached the vertex buffer. Equals
/// submitted in v1: the batcher deliberately does not cull (counters only, no behavior
/// change), and camera culling happens scene-side BEFORE submission (e.g.
/// AmoyFeels.Tilemaps' VisibleRange) where it shows up as fewer submissions.</item>
/// <item><see cref="SpritesCulled"/> — submitted minus drawn. The reserved seam where
/// batcher-level culling would hook in; 0 in v1.</item>
/// <item><see cref="TextureBinds"/> — descriptor-set binds in the draw paths: one per 2D
/// run, plus the 3D textured path's bind.</item>
/// <item><see cref="Vertices"/> / <see cref="Indices"/> — 4/6 per drawn sprite, plus the
/// 3D meshes' counts.</item>
/// </list>
/// </summary>
public struct RendererStats
{
    public int DrawCalls;
    public int Batches;
    public int SpritesSubmitted;
    public int SpritesDrawn;
    public int SpritesCulled;
    public int TextureBinds;
    public int Vertices;
    public int Indices;

    /// <summary>Total frames started since the renderer was created (monotonic).</summary>
    public int Frames;
}

public sealed partial class Renderer
{
    private RendererStats _stats;

    /// <summary>
    /// The current frame's counters (see <see cref="RendererStats"/> for the window and
    /// definitions). Live during the frame; complete after <c>EndFrame</c> until the next
    /// <c>BeginFrame</c> resets the per-frame fields.
    /// </summary>
    public RendererStats Stats => _stats;
}
