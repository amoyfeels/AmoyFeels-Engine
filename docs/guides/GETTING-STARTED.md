# Getting Started — AmoyFeels Engine

**AmoyFeels Engine** is a 2D game engine for **offline single-player games**, built for
**every 2D art style**: visual novels (painted high-resolution art, text-heavy), top-down
adventures, pixel art (pixel-perfect), platformers — often mixed in the same game. It runs
on the [BRUTAL](https://github.com/ahwootech/BRUTAL) framework and is delivered as
`AmoyFeels.*` .NET packages.

**Who it's for:** game developers and studios shipping offline 2D games who want
gamepad-first input, crisp pixel art *and* smooth hi-res art in one renderer, and
native compiled game binaries (fast startup, no decompilable IL — see
[SUPPORT-MATRIX.md](SUPPORT-MATRIX.md)).

**What you get:** window + game loop · ECS · style-agnostic sprite renderer (pixel-perfect
and hi-res filtering in one frame) · gamepads/keyboard/mouse with rebinding and UI
navigation · player UI widgets (buttons, sliders, lists — gamepad-navigable) · FreeType
text · dialogue/typewriter primitives · Box2D physics · save/load with versioned slots ·
multi-clock time system (pause, slow-mo, fixed-step physics) · audio · asset containers ·
crash reporting · OS permission seam · tilemaps + flipbook animation · tweening and a
game-feel toolkit (camera follow, screen shake, parallax, particles) · scene transitions
(fade/wipes/slide) · materials & effects (blend modes, palette swap, flash/desaturate,
custom shaders) · audio with volume buses (Master/Music/Sfx/Ui) and looping/fading music
· a tolerant settings store · a job system (schedule, parallel-for, dependencies) · a
developer console and HUD overlay · the **`amoyfeels` CLI** (`new`, `doctor`, `run`, `ship`,
`hub`, `versions`) · and **AmoyFeels Hub** (desktop dockable workspace with Projects, SDK
switcher, live ECS inspector, Game View, Asset Preview, Console, Build & Ship, and AI Agent API).

**Docs site:** guides and the full API reference are published at
<https://engine.amoyfeels.com> — the API reference is generated from the engine's
XML comments (build the site locally per `docfx/README.md`).

## Your first game — one command

After installing the platform SDK package (see [INSTALL](INSTALL.md)):

```bash
amoyfeels doctor                # verify .NET 10, NuGet feed, Vulkan runtime, and AOT toolchain
amoyfeels new MyGame            # scaffold a standalone game — a game is one class, no Program.cs
cd MyGame && amoyfeels run      # build & play (plain `dotnet run` also works)
```

Or open **`/Applications/AmoyFeels Hub.app`** (or run `amoyfeels hub`) and click **+ New Project**
followed by **▶ Play** — no terminal needed.

The generated game is ONE class (`Game` with `Initialize`/`FixedUpdate`/`Update`/`Draw`);
the entry point is generated at compile time by `AmoyFeels.Generator` (see
[NO-PROGRAM-CS.md](NO-PROGRAM-CS.md)), Vulkan self-bootstraps automatically on macOS Apple
Silicon via `AmoyFeels.VulkanMac` + `AmoyFeels.Hosting`, and the built-in settings screen
opens on **F1**. Sample code for plain classes vs ECS: [PLAIN-VS-ECS.md](PLAIN-VS-ECS.md).

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A GPU with Vulkan 1.3 support:
  - **Windows / Linux:** the Vulkan loader ships with GPU drivers.
  - **macOS (Apple silicon):** Vulkan runs through **KosmicKrisp** (Khronos-conformant,
    bundled automatically by the SDK and `AmoyFeels.VulkanMac` — see
    [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md)). No manual Vulkan install is required; the
    [LunarG Vulkan SDK](https://vulkan.lunarg.com/sdk/home) is optional for extra dev tools.
- Windows x64/arm64, Linux x64/arm64, or macOS Apple silicon (see [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md))

## Getting the SDK

Install the platform SDK package — it registers the `amoyfeels-local` NuGet source,
installs the `amoyfeels` CLI, installs **AmoyFeels Hub**, and ships the starter project
and offline docs (see [INSTALL](INSTALL.md) for prefixes, uninstall, and multi-version rules):

```sh
macOS:    AmoyFeelsSDK-<version>.pkg        # double-click or `sudo installer -pkg ... -target /`
Windows:  AmoyFeelsSDK-<version>.msi        # double-click (per-user, no admin)
Linux:    sudo dpkg -i amoyfeels-sdk-<version>.deb   # or .rpm / tarball + install.sh
```

Packages then restore offline (`amoyfeels-local`), and each project pins its engine version
in its `.csproj`. Prefer to work from engine source? The repository's `src/` holds one
`AmoyFeels.*` project per package and supports `<ProjectReference>` consumption.

## Exploring the demo game (engine source checkout)

The fastest way to see the "every 2D art style" promise in action is the built-in demo game
in the engine repository:

```sh
# from the repository root
./build/with-vulkan.sh dotnet run --project src/AmoyFeels.DemoGame
```

- The demo starts at the **main menu** (gamepad/keyboard/mouse navigable)
- Press `1` for the 🎭 **visual novel card** — hi-res art, typewriter text, gamepad-navigable choices
- Press `2` for the 🗺️ **pixel sandbox** — a tilemap world (480 tiles) with pixel-perfect camera, gamepad movement, sensor pickups and coin juice
- `Esc` / gamepad `B` opens the **pause menu** — Resume, **Save Game**, **Load Game** (3 slots), Quit
- `` ` `` console (try `save 0`, `load 0`, `time 0.5`, `panic test`, `volume sfx 0.5`,
  `music calm`, `fx palette 2`, `transition wipeleft`) · `F1` HUD

A minimal low-level loop looks like this (for most games, prefer subclassing `Game` from
`AmoyFeels.Hosting`, which manages window/renderer/audio/input/Vulkan lifecycle for you):

```csharp
using AmoyFeels.Core;
using AmoyFeels.Render;
using Brutal.Numerics;

using var window = new AppWindow("My Game", new int2(1280, 720), resizable: true);
using var renderer = new Renderer(window.Native);

var camera = new OrthoCamera2D { Position = new float2(0, 0), Zoom = 1, ViewSize = new float2(320, 180) };
var background = new Texture2D(renderer, 256, 256, pixels); // your art
renderer.SetFilter(background, TextureFilter.Nearest);      // or Linear for painted art

while (!window.ShouldClose)
{
    window.PollEvents();
    renderer.BeginFrame(float4x4.Identity);
    renderer.Begin2D(camera);
    renderer.DrawSprite(background, new Sprite2D { Position = new float2(0, 0), Size = new float2(320, 180) });
    renderer.End2D();
    renderer.EndFrame();
}
```

## Pathfinding quick taste

Route agents across a tilemap with deterministic A* and let the crowd resolve local
avoidance (zero-alloc per frame):

```csharp
using AmoyFeels.Pathfinding;

var navgrid = NavGrid.FromTilemap(map, layer).Eroded(agentRadius: 6f);
var finder = new Pathfinder(navgrid);

var path = new Path();
finder.FindPath(startCell, goalCell, path);   // deterministic A*, expansion-budgeted
if (path.Status == PathStatus.Found)
    PathSmoother.Smooth(navgrid, path);       // string-pulled waypoints

var crowd = new Crowd(navgrid);
var agent = crowd.AddAgent(position, radius: 5f, maxSpeed: 120f);
// each frame: drive the agent's PreferredVelocity toward the next waypoint…
crowd.Update(delta);   // …and the crowd resolves neighbour/obstacle avoidance
```

## Manage & inspect your game — AmoyFeels Hub

Launch **AmoyFeels Hub** to manage projects, switch SDK versions, hit **▶ Play**, and
inspect a running dev build live (ECS Hierarchy, live editable Inspector, Game View
framebuffer, Profiler/Mixer, Project Files/Preview, unified Console/Output, and Build & Ship):

```sh
amoyfeels hub                                   # opens /Applications/AmoyFeels Hub.app on macOS
amoyfeels hub --browser                         # or open in your default browser
# from a source checkout:
dotnet run --project tools/AmoyFeels.Editor.Panel    # serves http://localhost:5177
```

Dev builds with `AmoyFeels.GameLink` auto-attach when launched (Release builds ship without
the link). Every Hub capability is also exposed as a local authenticated REST/SSE API for
scripts and AI coding agents — click **⚙** inside Hub to copy your session token and inspect
the curl reference (`GET /api/help`).

Installing the engine (SDK packages, hardened builds, installers): [INSTALL](INSTALL.md).

## Health checks

If you are using the installed SDK, run:

```sh
amoyfeels doctor
```

If you are working inside the engine source repository, single-file smoke tests live under
`smoke/cpu/` (fast headless CPU tests) and `smoke/gpu/` (Vulkan/window/audio tests). Every
smoke exits `0` on success:

```sh
dotnet run smoke/cpu/CoreEcsSmoke.cs     # headless CPU smoke
dotnet run smoke/cpu/ArchitectureSmoke.cs
```

## Next steps

- [INSTALL.md](INSTALL.md) — SDK installers, `amoyfeels ship`, hardening, and signing
- [LICENSING-AND-ATTRIBUTION.md](LICENSING-AND-ATTRIBUTION.md) — **read this before you ship**
- [PERMISSIONS.md](PERMISSIONS.md) — macOS TCC: required `Info.plist` keys, signing rules
- [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md) — what is supported, proven where, known limits
- [VERSIONING.md](VERSIONING.md) — API stability and the upstream compatibility promise
- `LICENSE.md` (in the repository root) — terms for the engine itself
