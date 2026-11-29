# CuWorldExport

Created: 2026-11-28.

A BepInEx 5 plugin for **Casualties Unknown** that exports the whole current layer — blocks, liquids, tile orientations, backgrounds, every scene object with its runtime state, and the sprites they use — into one self-describing `.cuwe.zip` file. The goal is complete, reusable data for maps and analysis tools; rendering happens outside the game.

中文简介：这是《Casualties Unknown》的 BepInEx 5 插件，把当前层的全部内容导出为一个 `.cuwe.zip`，供地图渲染和数据分析使用。格式规范见 [docs/format.md](docs/format.md)。

## Use

1. Install BepInEx 5 (x64, Mono) for the game.
2. Download `CuWorldExport-<version>.zip` from [Releases](https://github.com/Werewolf-Wu/cu-world-export/releases) and extract it into the game folder, so that `CuWorldExport.dll` ends up in `BepInEx/plugins/CuWorldExport/`. Or build it yourself (see [Build](#build)).
3. Start a **new** run or change layers after the plugin is loaded. Structure placements are only recorded while a layer generates.
4. When the layer has finished generating, press **F9**. The file appears in `<game folder>/CUWorldExport/`.

Settings are in `BepInEx/config/cu.worldexport.cfg`:

| Setting | Default | Meaning |
|---|---|---|
| `Hotkey` | F9 | Starts an export |
| `OutputDir` | empty | Output folder; empty means `<game folder>/CUWorldExport` |
| `PackZip` | true | One `.cuwe.zip`; false writes a plain folder |
| `ForceTileRandomize` | true | Compute tile orientations for chunks never shown on screen (export only) |
| `ForceLegIk` | true | Spread creature legs and grabber plant tentacles in chunks never shown on screen |
| `UseSpriteCache` | true | Reuse sprite PNGs from `<OutputDir>/.sprite-cache` |
| `IncludeSprites` | true | Write sprite pixels as PNG |
| `IncludeComponentFields` | true | Dump all fields of game components |
| `MaxCollectionItems` | 4096 | Truncation limit for arrays in field dumps |
| `MaxFieldDepth` | 3 | Nesting limit for plain objects in field dumps |

Exports can also be started from [HotRepl](https://github.com/glockyco/HotRepl) or another console with `CuWorldExport.WorldExporter.RequestExport()`. `WorldExporter.LastResult` and `WorldExporter.LastPath` report the outcome.

## What the export does to the game

The exporter reads fields by reflection and does not call property getters or methods of game components, so it does not trigger deferred content such as keypad codes or ePDA notes. The exceptions are:

- With `ForceTileRandomize`, it computes tile orientations for chunks that were never on screen with the game's own algorithm and writes them to the export only; the Tilemaps are not changed. `chunks.json` marks these chunks `computed`.
- With `ForceLegIk`, it runs the game's leg IK for creatures in chunks that were never on screen, so their legs are spread instead of collapsed. For grabber plants it first repeats the plant's own tip walk for 15 simulated seconds, so their tentacles are not folded at the root. Only leg state and the plant tips change.
- It calls the pure lookups `WorldGeneration.GetBlockInfo`, `WorldGeneration.GetBackgroundColor`, and `AverageColor`, `CurrentTotal` and `Capacity` of liquid containers.
- For the `render` section of `world.json` it reads game settings with `Settings.Get`, a dictionary lookup, and loads the crystal ring prefab and sprite with `Resources.Load`, which only returns the assets.

It does not simulate physics or open containers. Objects far from the camera keep their spawn positions; each object records whether its chunk was active.

The game has no world seed, so every export is one random sample of the layer.

## Read an export

`python/` holds `cuwe_reader`, the reference reader and validator. `examples/minimal/` creates a synthetic export without game assets and renders a simple preview. See their READMEs.

To make a render look like the game, see [docs/game-rendering.md](docs/game-rendering.md): camera and resolution, colour space, 2D lights, liquids, post-processing, the full-screen passes and the settings that change the picture.

## Build

Requires the .NET SDK (any version that can build `netstandard2.1`) and a local game install with BepInEx.

```sh
cp Local.props.example Local.props   # then set GameDir
dotnet build src/CuWorldExport/CuWorldExport.csproj -c Release
```

The build references the game's assemblies from `GameDir`; nothing from the game is stored in this repository.

Releases are built this way on a maintainer's machine and published by hand: the build needs the game's assemblies, which cannot be stored in this repository or in public CI. Each release lists the commit it was built from, the game and BepInEx versions it was tested with, and the SHA-256 of the DLL. The build is deterministic and the project maps local paths away, so anyone with the same game version and .NET SDK can rebuild the tag and compare. The DLL embeds the commit id in its informational version (`0.2.0+<commit>`).

## Legal

The code is MIT licensed. Exports contain the game's art (sprites) and data; they belong to their owners. Do not redistribute exports or extracted sprites unless you have the right to do so.
