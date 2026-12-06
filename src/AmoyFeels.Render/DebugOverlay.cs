using System.Diagnostics;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Backends;
using AmoyFeels.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace AmoyFeels.Render;

/// <summary>
/// Dear ImGui debug overlay, drawn inside the renderer's Vulkan frame.
///
/// Integration design (the interesting part):
/// <list type="bullet">
/// <item>The bound ImGui Vulkan backend (<see cref="VulkanBackend"/>) explicitly ignores the
/// dynamic-rendering path and requires a <see cref="VkRenderPass"/>. The renderer, however,
/// draws with dynamic rendering only. Solved by creating a small COLOR-ONLY compatibility
/// render pass for the ImGui pipeline and recording ImGui into a SECOND dynamic-rendering
/// block (color only, LoadOp = Load) in <see cref="Renderer.EndFrame"/> — the block's
/// attachment formats match that render pass exactly, so the pipeline binds in a fully
/// compatible pass and the 3D pixels survive.</item>
/// <item>Input is bridged MANUALLY from the BRUTAL <see cref="GlfwWindow"/> events into
/// ImGuiIO (AddKeyEvent/AddInputCharacter/AddMouse*Event). The alternative — the packaged
/// <c>GlfwBackend</c> — installs its own GLFW callbacks, which would fight the engine's
/// <c>AppWindow.OnKey</c> wiring, and it pulls in reflection (<c>using System.Reflection</c>)
/// that this engine bans for NativeAOT. The manual bridge keeps both problems away.</item>
/// <item>AOT-safe: no reflection anywhere in this package. Fonts upload through the backend's
/// texture catch-up (ImGuiBackendFlags.RendererHasTextures) at draw time.</item>
/// </list>
/// </summary>
public sealed class DebugOverlay : IDisposable
{
    private readonly Renderer _renderer;
    private readonly GlfwWindow _window;
    private readonly ImGuiContextPtr _context;
    private readonly VulkanBackend _backend;
    private readonly VkRenderPass _renderPass;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private double _lastTime;
    private bool _uiFrameActive;
    private bool _windowVisible = true;
    private bool _disposed;

    /// <summary>Creates the overlay: owns the ImGui context and its Vulkan backend.</summary>
    /// <param name="renderer">The renderer whose frame draws the overlay (shares its device/queue).</param>
    /// <param name="window">The window whose events feed ImGui input.</param>
    public DebugOverlay(Renderer renderer, AppWindow window)
        : this(renderer, window.Native)
    {
    }

    internal DebugOverlay(Renderer renderer, GlfwWindow window)
    {
        _renderer = renderer;
        _window = window;
        _context = ImGui.CreateContext();

        var io = ImGui.GetIO();
        io.IniFilename = null; // Don't write imgui.ini.

        // Color-only compatibility render pass for the ImGui pipeline. It matches the
        // overlay's BeginRendering block in Renderer.EndFrame exactly (one color attachment,
        // the swapchain format, no depth), so the backend pipeline binds legally there.
        var attachment = new VkAttachmentDescription
        {
            Format = renderer.ColorFormat,
            Samples = VkSampleCountFlags._1Bit,
            LoadOp = VkAttachmentLoadOp.DontCare,
            StoreOp = VkAttachmentStoreOp.Store,
            StencilLoadOp = VkAttachmentLoadOp.DontCare,
            StencilStoreOp = VkAttachmentStoreOp.DontCare,
            InitialLayout = VkImageLayout.Undefined,
            FinalLayout = VkImageLayout.ColorAttachmentOptimal,
        };
        var colorRef = new VkAttachmentReference { Attachment = 0, Layout = VkImageLayout.ColorAttachmentOptimal };
        unsafe
        {
            var subpass = new VkSubpassDescription
            {
                PipelineBindPoint = VkPipelineBindPoint.Graphics,
                ColorAttachmentCount = 1,
                ColorAttachments = &colorRef,
            };
            _renderPass = renderer.Device.CreateRenderPass(
                new VkRenderPassCreateInfo
                {
                    AttachmentCount = 1,
                    Attachments = &attachment,
                    SubpassCount = 1,
                    Subpasses = &subpass,
                },
                null
            );
        }

        _backend = new VulkanBackend(
            new VulkanBackend.CreateInfo
            {
                Device = renderer.Device,
                GraphicsQueue = renderer.GraphicsQueue,
                RenderPass = _renderPass,
                SubPass = 0,
                MinImageCount = 2,
                ImageCount = renderer.SwapchainImageCount,
                SampleCount = VkSampleCountFlags._1Bit,
                DescriptorPoolSize = 64,
            }
        );

        WireInput(window);
    }

    /// <summary>True while ImGui wants keyboard input (e.g. the console's text field is focused).</summary>
    public bool WantCaptureKeyboard => !ImGui.GetIO().WantCaptureKeyboard.Equals(false);

    /// <summary>True while ImGui wants mouse input.</summary>
    public bool WantCaptureMouse => !ImGui.GetIO().WantCaptureMouse.Equals(false);

    /// <summary>Begins an ImGui window. Follow with <see cref="Text"/> etc., then <see cref="End"/>.</summary>
    public void Begin(string windowTitle)
    {
        if (_uiFrameActive)
            _windowVisible = ImGui.Begin($"{windowTitle}");
    }

    /// <summary>Draws a line of text inside the current window (no-op when collapsed).</summary>
    public void Text(string text)
    {
        if (_uiFrameActive && _windowVisible)
            ImGui.Text($"{text}");
    }

    /// <summary>Draws a button; returns true when clicked.</summary>
    public bool Button(string label) => _uiFrameActive && _windowVisible && ImGui.Button($"{label}");

    /// <summary>Draws a checkbox bound to <paramref name="value"/>.</summary>
    public bool Checkbox(string label, ref bool value) => _uiFrameActive && _windowVisible && ImGui.Checkbox($"{label}", ref value);

    /// <summary>Draws a slider bound to <paramref name="value"/>.</summary>
    public bool SliderFloat(string label, ref float value, float min, float max) =>
        _uiFrameActive && _windowVisible && ImGui.SliderFloat($"{label}", ref value, min, max);

    /// <summary>Ends the window opened by <see cref="Begin"/> (always call after Begin).</summary>
    public void End()
    {
        if (_uiFrameActive)
            ImGui.End();
    }

    /// <summary>
    /// Starts the ImGui frame. Called by <see cref="Renderer.BeginFrame"/> after the 3D pass
    /// is open, so game code can build UI (Begin/Text/End, console Draw) during the frame.
    /// </summary>
    internal void BeginUiFrame()
    {
        _uiFrameActive = true;
        var now = _clock.Elapsed.TotalSeconds;
        var io = ImGui.GetIO();
        io.DeltaTime = (float)Math.Clamp(now - _lastTime, 1.0 / 1000.0, 0.25);
        _lastTime = now;

        var size = _window.Size;
        io.DisplaySize = new float2(size.X, size.Y);
        var framebuffer = _window.FramebufferSize;
        io.DisplayFramebufferScale = new float2(
            size.X > 0 ? framebuffer.X / (float)size.X : 1f,
            size.Y > 0 ? framebuffer.Y / (float)size.Y : 1f);

        _backend.NewFrame();
        ImGui.NewFrame();
        // Recycle the scratch memory that interpolated ImGui strings ($"...") use, once per
        // frame (the shared storage grows without bound otherwise — see samples/Hello/HelloImGui.cs).
        ImString.SharedStorage.Reset();
    }

    /// <summary>
    /// Renders the ImGui draw data into the command buffer. Called by
    /// <see cref="Renderer.EndFrame"/> inside the color-only overlay pass.
    /// </summary>
    internal void Record(CommandBuffer commandBuffer)
    {
        ImGui.Render();
        _backend.RenderDrawData(ImGui.GetDrawData(), commandBuffer);
        _uiFrameActive = false;
    }

    /// <summary>Feeds GLFW window events into ImGuiIO (keyboard, text, mouse).</summary>
    private void WireInput(GlfwWindow window)
    {
        window.OnChar += (_, codepoint) =>
        {
            if (!_disposed)
                ImGui.GetIO().AddInputCharacter(codepoint);
        };

        window.OnCursorPos += (_, pos) =>
        {
            if (!_disposed)
                ImGui.GetIO().AddMousePosEvent((float)pos.X, (float)pos.Y);
        };

        window.OnMouseButton += (_, button, action, _) =>
        {
            if (!_disposed)
                ImGui.GetIO().AddMouseButtonEvent((int)button, action == GlfwButtonAction.Press);
        };

        window.OnScroll += (_, offset) =>
        {
            if (!_disposed)
                ImGui.GetIO().AddMouseWheelEvent((float)offset.X, (float)offset.Y);
        };

        window.OnKey += (_, key, _, action, mods) =>
        {
            if (_disposed)
                return;

            var io = ImGui.GetIO();
            io.AddKeyEvent(ImGuiKey.Mod_Ctrl, (mods & GlfwModifier.Control) != 0);
            io.AddKeyEvent(ImGuiKey.Mod_Shift, (mods & GlfwModifier.Shift) != 0);
            io.AddKeyEvent(ImGuiKey.Mod_Alt, (mods & GlfwModifier.Alt) != 0);
            io.AddKeyEvent(ImGuiKey.Mod_Super, (mods & GlfwModifier.Super) != 0);

            if (MapKey(KeyMap.FromGlfw(key)) is { } imguiKey)
                io.AddKeyEvent(imguiKey, action != GlfwKeyAction.Release);
        };
    }

    /// <summary>Maps the editing/navigation keys (plus letters) the console needs.</summary>
    private static ImGuiKey? MapKey(Key key) => key switch
    {
        Key.Escape => ImGuiKey.Escape,
        Key.Enter => ImGuiKey.Enter,
        Key.Tab => ImGuiKey.Tab,
        Key.Backspace => ImGuiKey.Backspace,
        Key.Insert => ImGuiKey.Insert,
        Key.Delete => ImGuiKey.Delete,
        Key.Right => ImGuiKey.RightArrow,
        Key.Left => ImGuiKey.LeftArrow,
        Key.Down => ImGuiKey.DownArrow,
        Key.Up => ImGuiKey.UpArrow,
        Key.PageUp => ImGuiKey.PageUp,
        Key.PageDown => ImGuiKey.PageDown,
        Key.Home => ImGuiKey.Home,
        Key.End => ImGuiKey.End,
        Key.Space => ImGuiKey.Space,
        Key.GraveAccent => ImGuiKey.GraveAccent,
        >= Key.A and <= Key.Z => (ImGuiKey)((int)ImGuiKey.A + (key - Key.A)),
        _ => null,
    };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        // The backend holds device objects and a GCHandle into the context: dispose it
        // first, then the context, then the compatibility render pass.
        _backend.Dispose();
        ImGui.DestroyContext(_context);
        _renderer.Device.DestroyRenderPass(_renderPass, null);
    }
}
