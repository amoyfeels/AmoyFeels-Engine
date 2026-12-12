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
developer console and HUD overlay · the **AmoyFeels.Editor.Panel** browser control panel
(live inspector, console remote, build/ship view).

**Docs site:** guides and the full API reference are published at
<https://engine.amoyfeels.com> — the API reference is generated from the engine's
XML comments (build the site locally per `docfx/README.md`).

## Your first game — one command

```bash
dotnet new install amoyfeels            # the template (from the SDK feed / nuget.org)
dotnet new amoyfeels -n MyGame          # a game is a class — no Program.cs
cd MyGame && dotnet run                 # play
```

The generated game is ONE class (`Game` with `Update`/`FixedUpdate`/`Draw`); the entry
point is generated at compile time (see [NO-PROGRAM-CS.md](NO-PROGRAM-CS.md)) and the
built-in settings screen opens on **F1**. Sample code for plain classes vs ECS:
[PLAIN-VS-ECS.md](PLAIN-VS-ECS.md).

> **macOS note (until the runtime self-bootstrap lands):** `dotnet run` needs the Vulkan
> runtime on the loader path — run once per shell:
> `export DYLD_FALLBACK_LIBRARY_PATH=<sdk>/vulkan-runtime:$DYLD_FALLBACK_LIBRARY_PATH`
> (the SDK's `feed/` + `vulkan-runtime/` install together; Windows/Linux need nothing).

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A GPU with Vulkan 1.3 support:
  - **Windows / Linux:** the Vulkan loader ships with GPU drivers.
  - **macOS (Apple silicon):** Vulkan runs through **KosmicKrisp** (Khronos-conformant,
    bundled by the engine — see [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md)). No manual install
    for game runs; the [LunarG Vulkan SDK](https://vulkan.lunarg.com/sdk/home) is the
    dev-tools option.
    One macOS quirk (GLFW cannot find Homebrew's loader via the default library search
    path) is handled by the engine's launcher helper — see
    [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md) for the exact note.
- Windows x64, Linux x64, or macOS Apple silicon (see [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md))

## Getting the SDK

Install the platform SDK package — it registers the `amoyfeels-local` NuGet source and ships
the starter project (see [INSTALL](INSTALL.md) for prefixes, uninstall and multi-version rules):

```sh
macOS:    AmoyFeelsSDK-1.2.0.pkg   # double-click (signed + notarized)
Windows:  AmoyFeelsSDK-1.2.0.msi   # double-click (per-user, no admin)
Linux:    sudo dpkg -i amoyfeels-sdk-1.2.0.deb   # or .rpm / tarball + install.sh
```

Packages then restore offline (`dotnet add package AmoyFeels.Core --version 1.2.0`), and each
project pins its engine version in its `.csproj`. Prefer to work from source? The repository's
`src/` holds one `AmoyFeels.*` project per package and supports `<ProjectReference>`
consumption.

## Your first game

Copy the starter and run it — a window opens with your game loop:

```sh
cp -r /usr/local/amoyfeels/sdk/1.2.0/starter ~/games/MyGame
cd ~/games/MyGame
dotnet run
```

The fastest orientation after that is the two built-in demo scenes (source checkout), which
together prove the "every art style" promise:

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

A minimal game skeleton looks like this (illustrative — the demo scenes are the
complete, working reference):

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

## Inspect your game — the AmoyFeels Panel

Run the engine's browser control panel alongside a running dev build to watch live
stats (FPS, draw calls, entities), stream logs, and drive the console verbs remotely:

```sh
AmoyFeels.Editor.Panel                          # SDK install — prints the panel URL + token
# or, from the source checkout:
dotnet run --project tools/AmoyFeels.Editor.Panel
# open http://127.0.0.1:5177  (append ?token=<panel-token> to seed it in the browser)
```

The game appears under **Detected games** → one-click **[Attach]**. Everything the
panel does is also a plain HTTP API (`GET /api/help` lists every endpoint with its
curl form — the same verbs the in-game console accepts: `volume`, `music`, `fx`,
`transition`, `stress`). Dev-build only: a Release build ships without the link.

Installing the engine (SDK packages, hardened builds, installers): [INSTALL](INSTALL.md).

## Health checks

Every subsystem ships a small smoke program under `smoke/cpu/` (headless) and `smoke/gpu/` (Vulkan/windowed) (one per area:
core/ECS, rendering + materials, input, UI, text/story, physics, assets, audio + music,
packs, save, time, crash log, permissions, settings, jobs, tilemaps, animation,
tweening, game feel/transitions, pathfinding, panel (GameLink + server)). They are headless
where possible and exit 0 on success — run them after any environment change to confirm
your machine is healthy:

```sh
dotnet run smoke/cpu/CoreEcsSmoke.cs     # …and the rest of the suite
```

## Next steps

- [LICENSING-AND-ATTRIBUTION.md](LICENSING-AND-ATTRIBUTION.md) — **read this before you ship**
- [PERMISSIONS.md](PERMISSIONS.md) — macOS TCC: required `Info.plist` keys, signing rules
- [SUPPORT-MATRIX.md](SUPPORT-MATRIX.md) — what is supported, proven where, known limits
- [VERSIONING.md](VERSIONING.md) — API stability and the upstream compatibility promise
- `ENGINE_LICENSE.md` (in the engine root of the repository) — terms for the engine itself
