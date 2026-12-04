// AmoyFeels starter — the minimal game skeleton: a window and the game loop.
//
// Run it:        dotnet run
// Grow it:       add AmoyFeels.* packages (dotnet add package AmoyFeels.Tilemaps …),
//                then see the full demo game shipped in the SDK's starter folder and
//                the guides at https://engine.amoyfeels.com
// Ship it:       see INSTALL.md — hardened NativeAOT builds per platform.

using AmoyFeels;
using Brutal.Numerics;

using var window = new AppWindow("My AmoyFeels Game", new int2(1280, 720), resizable: true);
Log.Info("starter: window open — add systems, then draw with AmoyFeels.Render");

while (!window.ShouldClose)
{
    window.PollEvents();

    // ── your game update goes here ──
}
