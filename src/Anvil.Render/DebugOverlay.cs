namespace Anvil.Render;

/// <summary>
/// Dear ImGui debug overlay — COMPILING STUB, no rendering yet.
///
/// Limitation (accepted by the engine contract as a "best-effort" option): a real
/// overlay needs Dear ImGui's Vulkan backend wired into this renderer (descriptor
/// pool, font upload through the frame command buffers, dynamic-rendering init info),
/// and the GLFW/OpenGL backend from samples/Hello/HelloImGui.cs cannot be used here
/// because the render window is created with GLFW_NO_API. The API below is the
/// minimal Begin/End/Text surface the game layer codes against; calls record nothing
/// and are safe to leave in shipping code paths.
/// </summary>
public sealed class DebugOverlay : IDisposable
{
    public void Begin(string windowTitle) { }

    public void Text(string text) { }

    public void End() { }

    public void Dispose() { }
}
