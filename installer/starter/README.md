# AmoyFeels starter

The minimal game skeleton: one window, one game loop, zero magic.

```bash
dotnet run          # needs the .NET 10 SDK + the amoyfeels-sdk NuGet source registered
                    # (the SDK installer does that; otherwise:
                    #  dotnet nuget add source <SDK>/nupkgs --name amoyfeels-sdk)
```

Add engine packages as you need them: `dotnet add package AmoyFeels.Tilemaps`,
`AmoyFeels.Physics2D`, `AmoyFeels.Audio`, … Full guides: <https://engine.amoyfeels.com>
(or the `docs/` folder next to this one). Shipping hardened builds: see
`docs/customer/INSTALL.md`.
