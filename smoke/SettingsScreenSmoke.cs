/*
 * SettingsScreenSmoke
 *
 * Headless, CI-safe: drives the engine's SettingsScreen through a FAKE IUiDraw
 * backend and injected input (no window, no GPU). Verifies the settings-screen
 * contract: config reflection, live-apply + INI persistence, Done/cancel hiding,
 * corrupt-config tolerance, and deterministic focus order. Prints
 * "SettingsScreenSmoke OK".
 */
#:project ../src/AmoyFeels.Hosting/AmoyFeels.Hosting.csproj

using AmoyFeels;
using AmoyFeels.Input;
using AmoyFeels.Numerics;
using AmoyFeels.Render;
using AmoyFeels.UI;

var failures = 0;
var checks = 0;

void Require(bool ok, string what)
{
    checks++;
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok) failures++;
}

static void Tap(InputHub hub, Key key, Action frame)
{
    hub.InjectKey(key, true);   frame();   // press frame: edge fires
    hub.InjectKey(key, false);  frame();   // release frame
}

var dir = Path.Combine(Path.GetTempPath(), "settings-screen-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
var appName = "SettingsScreenSmoke";

var viewport = new int2(1280, 720);
var camera = new OrthoCamera2D { Position = new float2(640f, 360f), ViewSize = new float2(1280f, 720f), Zoom = 1f };

// ---- (a) the screen reflects the GameConfig values ----
var config = new GameConfig { WindowMode = WindowMode.Windowed, Width = 1600, Height = 900, Vsync = false };
var draw = new FakeDraw();
var applied = new List<GameConfig>();
var screen = new SettingsScreen(new UiContext(draw), appName, config,
    c => applied.Add(new GameConfig { WindowMode = c.WindowMode, Width = c.Width, Height = c.Height, Vsync = c.Vsync }),
    dir);
var hub = new InputHub();

void Frame() => screen.Frame(camera, hub, viewport);

screen.Show();
Frame();
Require(draw.Texts.Any(t => t.Contains("windowed - 1600 x 900 - vsync off")),
    "screen reflects GameConfig values (summary line)");

// ---- (e) focus order is deterministic: 9 slots, visited in order ----
var order = new List<int> { screen.FocusedSlot };
for (var i = 0; i < 8; i++)
{
    Tap(hub, Key.Down, Frame);
    order.Add(screen.FocusedSlot);
}
Require(order.SequenceEqual(Enumerable.Range(0, SettingsScreen.FocusableSlots)),
    "focus walks every control in order: " + string.Join(",", order));
Tap(hub, Key.Down, Frame);
Require(screen.FocusedSlot == 0, "focus wraps to the first control");

// ---- (b) change choices, Apply: live callback + INI written ----
screen.Show();
Frame();
Tap(hub, Key.Down, Frame);            // slot 1 = mode row "Borderless fullscreen"
Tap(hub, Key.Enter, Frame);           // choose it
for (var i = 0; i < 4; i++) Tap(hub, Key.Down, Frame);   // slot 5 = resolution row 3 (2560x1440)
Tap(hub, Key.Enter, Frame);           // choose it
Tap(hub, Key.Down, Frame);            // slot 6 = vsync
Tap(hub, Key.Enter, Frame);           // toggle (false -> true)
Tap(hub, Key.Down, Frame);            // slot 7 = Apply
Tap(hub, Key.Enter, Frame);           // apply

Require(screen.Pending == (WindowMode.BorderlessFullscreen, 2560, 1440, true),
    "pending choices updated from the lists/button");
Require(applied.Count == 1 && applied[0].WindowMode == WindowMode.BorderlessFullscreen
    && applied[0].Width == 2560 && applied[0].Height == 1440 && applied[0].Vsync,
    "Apply fires the live-apply callback with the chosen values");
var reloaded = GameConfigStore.Load(appName, new GameConfig(), dir);
Require(reloaded.WindowMode == WindowMode.BorderlessFullscreen && reloaded.Width == 2560
    && reloaded.Height == 1440 && reloaded.Vsync,
    "Apply persists to the INI (read back: " + reloaded.WindowMode + " " + reloaded.Width + "x" + reloaded.Height + ")");
Require(File.Exists(GameConfigStore.FilePath(appName, dir)), "settings file exists at the documented path");

// ---- (c) Done hides; unapplied changes are discarded on the next Show ----
Tap(hub, Key.Down, Frame);            // slot 8 = Done
Tap(hub, Key.Enter, Frame);
Require(!screen.Visible, "Done hides the screen");
screen.Show();
Frame();
Require(screen.Pending == (WindowMode.BorderlessFullscreen, 2560, 1440, true),
    "Show re-reads the saved config (applied choices survive)");
Tap(hub, Key.Enter, Frame);           // slot 0 = "Windowed" (pending flips, unapplied)
Require(screen.Pending.Mode == WindowMode.Windowed, "unapplied edit tracked as pending");
Tap(hub, Key.Escape, Frame);          // cancel edge closes
Require(!screen.Visible, "cancel edge (Esc) hides the screen");
screen.Show();
Frame();
Require(screen.Pending.Mode == WindowMode.BorderlessFullscreen,
    "Done/cancel DISCARDS unapplied changes (next Show re-reads the file)");

// ---- (d) corrupt and missing configs are tolerated ----
File.WriteAllText(GameConfigStore.FilePath(appName, dir), "window_mode=banana\nwidth=zero\nnot-an-ini-line\nvsync=maybe\n");
var tolerant = GameConfigStore.Load(appName, new GameConfig { Width = 800, Height = 600 }, dir);
var screen2 = new SettingsScreen(new UiContext(new FakeDraw()), appName, tolerant, directory: dir);
screen2.Show();
Require(tolerant.Width == 800 && tolerant.Height == 600, "corrupt INI keeps the defaults for broken lines");
Require(screen2.Pending == (WindowMode.Windowed, 800, 600, true),
    "screen shows the tolerant config (defaults where the file was corrupt)");

// a missing file round-trips through first-run write
var freshDir = Path.Combine(Path.GetTempPath(), "settings-screen-smoke-" + Guid.NewGuid().ToString("N"));
var fresh = GameConfigStore.Load(appName, new GameConfig(), freshDir);
Require(File.Exists(GameConfigStore.FilePath(appName, freshDir)), "missing INI is written on first load");

hub.Dispose();
try { Directory.Delete(dir, true); Directory.Delete(freshDir, true); } catch (Exception e) { Console.WriteLine("  cleanup note: " + e.Message); }

if (failures > 0)
{
    Console.WriteLine($"SettingsScreenSmoke FAIL ({failures} of {checks} checks)");
    Environment.Exit(1);
}

Console.WriteLine($"SettingsScreenSmoke OK ({checks} checks)");

// ---- the fake UI backend: records texts, counts draws (UISmoke's pattern) ----
sealed class FakeDraw : IUiDraw
{
    public readonly List<string> Texts = [];
    public void Quad(float2 position, float2 size, float4 color) { }
    public void Text(string text, float2 topLeft, float maxWidth, float4 color) => Texts.Add(text);
    public void Textured(Texture2D texture, float2 position, float2 size, float4 color, float2 uvMin, float2 uvMax) { }
    public float2 MeasureText(string text, float maxWidth) => new(text.Length * 8f, 16f);
}
