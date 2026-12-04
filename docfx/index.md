# AmoyFeels Engine

**A 2D game engine for offline single-player games — every art style, gamepad-first.**

Visual novels with hi-res painted art, pixel-art top-downs, platformers and more, on one
renderer. Built on the [BRUTAL](https://github.com/ahwootech/BRUTAL) framework and shipped
as NativeAOT-friendly `AmoyFeels.*` packages.

## Get started in 5 minutes

**0 · Prerequisites** — [.NET 10 SDK](https://dotnet.microsoft.com/download) (the installer checks).
macOS (running games) also needs Vulkan via MoltenVK: `brew install molten-vk`.
Windows/Linux need nothing else. **Players need nothing** — your game ships as a standalone binary.

**1 · Install the SDK** (one package per OS):

```sh
macOS:    AmoyFeelsSDK-1.2.0.pkg   # double-click (signed + notarized)
Windows:  AmoyFeelsSDK-1.2.0.msi   # double-click (per-user, no admin)
Linux:    sudo dpkg -i amoyfeels-sdk-1.2.0.deb   # or .rpm / tarball + install.sh
```

It installs the versioned SDK (`/usr/local/amoyfeels`, `%LOCALAPPDATA%\AmoyFeels`,
`/opt/amoyfeels`), registers the `amoyfeels-local` NuGet source once, and ships the starter
project + offline docs. Versions coexist side by side.

**2 · Verify**:

```sh
dotnet nuget list source      # → amoyfeels-local ✓
ls /usr/local/amoyfeels/sdk/  # → 1.2.0/
```

**3 · Start programming**:

```sh
cp -r /usr/local/amoyfeels/sdk/1.2.0/starter ~/games/MyGame
cd ~/games/MyGame
dotnet run                    # a window opens with your game loop
```

**4 · Dev loop** — `dotnet watch run` in VS Code / Rider: save a `.cs` file → auto rebuild +
relaunch (~1–2 s). Each project pins its engine version in its `.csproj`, so games on
different engine versions coexist.

**5 · Inspect while it runs** — `AmoyFeels.Panel` → <http://127.0.0.1:5177/?token=…> (the token
prints at startup) → attach in one click: Hierarchy / Inspector / play-pause-step / console /
live stats.

**6 · Ship** — `publish-matrix.sh --rid osx-arm64` (also `win-x64`, `win-arm64`, `linux-x64`,
`linux-arm64`) → a hardened NativeAOT binary. Players run it — no install.

*Today's honest edges: "new project" = copy the starter (no `dotnet new` template yet); one
music track at a time; Windows/Linux installer builds are CI-only until the release matrix runs.*

Details: [Install & Ship](../docs/customer/INSTALL.md) · [Getting Started](../docs/customer/GETTING-STARTED.md)


| I want to... | Go to |
|---|---|
| Start my first game | [Getting Started](../docs/customer/GETTING-STARTED.md) |
| Understand my licensing obligations | [Licensing and Attribution](../docs/customer/LICENSING-AND-ATTRIBUTION.md) |
| Check platform / art-style support | [Support Matrix](../docs/customer/SUPPORT-MATRIX.md) |
| Know the API stability rules | [Versioning](../docs/customer/VERSIONING.md) |
| Handle OS permissions (macOS) | [Permissions](../docs/customer/PERMISSIONS.md) |
| Browse the API | [API Reference](api/index.md) |

**Stack:** customer games → AmoyFeels Engine → BRUTAL framework. The engine absorbs the
framework's rough edges; your game ships with clear, documented attribution obligations
(see the licensing guide).
