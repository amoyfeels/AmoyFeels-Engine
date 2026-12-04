# AmoyFeels Engine — docs site (DocFX)

Generates the static customer-facing site: **API reference from the `AmoyFeels.*` packages'
XML doc comments** + the guides in `engine/docs/customer/`, with client-side **lunr
full-text search**. The output is pure static files — deploy `engine/_site/` anywhere.

## Build

```sh
cd engine/docfx
dotnet tool restore        # first time / after the pin changes
dotnet tool run docfx      # metadata + build → ../_site
```

Browse locally:

```sh
python3 -m http.server -d ../_site 8080
```

## Layout

| Path | What |
|---|---|
| `dotnet-tools.json` | pinned docfx version (project-local tool manifest) |
| `docfx.json` | metadata (18 public packages → `api/`) + build (customer guides → `articles/`) |
| `index.md` | site home |
| `toc.yml`, `articles/toc.yml` | navigation (`api/toc.yml` is **generated** by `docfx metadata`) |
| `api/` | generated YAML metadata — gitignored, rebuilt every build |
| `../_site/` | build output — gitignored |

## Scope notes

Metadata covers the 18 public packages. Excluded on purpose:

- `AmoyFeels.DemoGame` — sample/integration project, not public API
- `AmoyFeels.Assets`, `AmoyFeels.Physics` — frozen legacy (3D era)
- `AmoyFeels.Net` — frozen (the product is offline-only)

## Troubleshooting

- **Missing-framework error on a newer SDK:** run with
  `DOTNET_ROLL_FORWARD=LatestMajor dotnet tool run docfx`.
- **Thin API pages:** a page without prose means the source member lacks XML doc comments —
  fix it in the package source, not here.
