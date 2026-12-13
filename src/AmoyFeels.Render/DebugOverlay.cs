using System.Diagnostics;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Backends;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Dear ImGui overlay and editor UI host, drawn inside the renderer's Vulkan frame.
///
/// Integration design:
/// <list type="bullet">
/// <item>The bound ImGui Vulkan backend (<see cref="VulkanBackend"/>) requires a
/// <see cref="VkRenderPass"/>. The renderer draws with dynamic rendering only, so we
/// create a small color-only compatibility render pass and record ImGui into a second
/// dynamic-rendering block (LoadOp = Load) in <see cref="Renderer.EndFrame"/>.</item>
/// <item>Input is bridged manually from <see cref="GlfwWindow"/> events into ImGuiIO
/// (AOT-safe, zero reflection, never collides with <see cref="AppWindow.OnKey"/>).</item>
/// <item>Supports Dear ImGui Docking (<paramref name="enableDocking"/>) and zero-copy
/// GPU texture display via <see cref="RegisterTexture"/> / <see cref="Image"/> while
/// keeping all public signatures free of <c>Brutal.*</c> types.</item>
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
    private readonly Dictionary<ulong, ImTextureRef> _registeredTextures = [];
    private ulong _nextTextureId = 1;

    private double _lastTime;
    private bool _uiFrameActive;
    private bool _windowVisible = true;
    private bool _disposed;

    /// <summary>Creates the overlay: owns the ImGui context and its Vulkan backend.</summary>
    /// <param name="renderer">The renderer whose frame draws the overlay (shares its device/queue).</param>
    /// <param name="window">The window whose events feed ImGui input.</param>
    /// <param name="enableDocking">True to enable Dear ImGui Docking and keyboard navigation (used by AmoyFeels Editor).</param>
    public DebugOverlay(Renderer renderer, AppWindow window, bool enableDocking = false)
        : this(renderer, window.Native, enableDocking)
    {
    }

    internal DebugOverlay(Renderer renderer, GlfwWindow window, bool enableDocking = false)
    {
        _renderer = renderer;
        _window = window;
        _context = ImGui.CreateContext();

        var io = ImGui.GetIO();
        io.IniFilename = null; // Layout persistence is managed explicitly by callers when desired.
        if (enableDocking)
            io.ConfigFlags |= ImGuiConfigFlags.DockingEnable | ImGuiConfigFlags.NavEnableKeyboard;

        // Color-only compatibility render pass for the ImGui pipeline.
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
                DescriptorPoolSize = enableDocking ? 256 : 64,
            }
        );

        WireInput(window);
    }

    /// <summary>True while ImGui wants keyboard input (e.g. a text field is focused).</summary>
    public bool WantCaptureKeyboard => !ImGui.GetIO().WantCaptureKeyboard.Equals(false);

    /// <summary>True while ImGui wants mouse input.</summary>
    public bool WantCaptureMouse => !ImGui.GetIO().WantCaptureMouse.Equals(false);

    /// <summary>
    /// Registers a GPU <see cref="Texture2D"/> (or <see cref="RenderTarget2D"/>) with the ImGui
    /// Vulkan backend for zero-copy display via <see cref="Image"/> or <c>ImGui.Image</c>.
    /// Call <see cref="UnregisterTexture"/> before destroying the underlying texture.
    /// </summary>
    public ulong RegisterTexture(Texture2D texture, bool nearest = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(texture);
        var sampler = nearest ? _renderer.ImGuiNearestSampler : _renderer.ImGuiLinearSampler;
        var texRef = _backend.AddTexture(sampler, texture.View, VkImageLayout.ShaderReadOnlyOptimal);
        var id = _nextTextureId++;
        _registeredTextures[id] = texRef;
        return id;
    }

    /// <summary>Unregisters a texture handle previously returned by <see cref="RegisterTexture"/>.</summary>
    public void UnregisterTexture(ulong textureId)
    {
        if (_disposed || textureId == 0 || !_registeredTextures.Remove(textureId, out var texRef))
            return;
        _renderer.Device.WaitIdle();
        _backend.RemoveTexture(texRef);
    }

    /// <summary>Draws a registered GPU texture inside the current ImGui window.</summary>
    public void Image(ulong textureId, float2 size)
    {
        if (_uiFrameActive && textureId != 0 && _registeredTextures.TryGetValue(textureId, out var texRef))
            ImGui.Image(texRef, size);
    }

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
    /// is open, so game/editor code can build UI during the frame.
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

    /// <summary>Maps all AmoyFeels keys (letters, digits, nav, punctuation, F-keys) into ImGuiKey.</summary>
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
        Key.Minus => ImGuiKey.Minus,
        Key.Equal => ImGuiKey.Equal,
        Key.LeftBracket => ImGuiKey.LeftBracket,
        Key.RightBracket => ImGuiKey.RightBracket,
        Key.GraveAccent => ImGuiKey.GraveAccent,
        Key.LeftShift => ImGuiKey.LeftShift,
        Key.RightShift => ImGuiKey.RightShift,
        >= Key.A and <= Key.Z => (ImGuiKey)((int)ImGuiKey.A + (key - Key.A)),
        >= Key.Number0 and <= Key.Number9 => (ImGuiKey)((int)ImGuiKey._0 + (key - Key.Number0)),
        >= Key.F1 and <= Key.F12 => (ImGuiKey)((int)ImGuiKey.F1 + (key - Key.F1)),
        _ => null,
    };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _renderer.Device.WaitIdle();
        foreach (var texRef in _registeredTextures.Values)
            _backend.RemoveTexture(texRef);
        _registeredTextures.Clear();

        _backend.Dispose();
        ImGui.DestroyContext(_context);
        _renderer.Device.DestroyRenderPass(_renderPass, null);
    }
}
