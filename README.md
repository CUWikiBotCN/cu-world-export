# CuWorldExport

Created: 2026-11-28.

A BepInEx 5 plugin for **Casualties Unknown** that exports the whole current layer — blocks, liquids, tile orientations, backgrounds, every scene object with its runtime state, and the sprites they use — into one self-describing `.cuwe.zip` file. The goal is complete, reusable data for maps and analysis tools; rendering happens outside the game.

中文简介：这是《Casualties Unknown》的 BepInEx 5 插件，把当前层的全部内容导出为一个 `.cuwe.zip`，供地图渲染和数据分析使用。格式规范见 [docs/format.md](docs/format.md)。

## Use

1. Install BepInEx 5 (x64, Mono) for the game.
2. Download `CuWorldExport-<version>.zip` from [Releases](https://github.com/CUWikiBotCN/cu-world-export/releases) and extract it into the game folder, so that `CuWorldExport.dll` ends up in `BepInEx/plugins/CuWorldExport/`. Or build it yourself (see [Build](#build)).
3. Play as usual. Whenever a layer has finished generating, press **F9**. The file appears in `<game folder>/CUWorldExport/`.

Structure placements (`placements.jsonl`) are only recorded while a layer generates, so the plugin must be loaded before the layer starts. The game saves only between layers, so a run continued from a save also generates its layer. All other data does not depend on this.

## Mods

CuWorldExport needs no other mod. When [CUCoreLib](https://github.com/jimmyking9999999/CUCoreLib) is installed, `mods.json` lists the tiles, liquid tiles, buildings and structures that CUCoreLib mods registered, with their stable ids and owning plugin, and `placements.jsonl` also lists CUCoreLib structures. When [Custom Structures](https://github.com/jimmyking9999999/CU-Custom-Structures) is installed, `mods.json` lists its structure definitions and the world project that replaced the layer, if any, and `placements.jsonl` lists where its structures were placed. CuWorldExport reads both mods by reflection: if an update changes one of the members it reads, that part is left out and the export names it, and the rest of the export still works.

[Casualties Together](https://github.com/creaturefeaturelarry/casualties-together) blocks single player while it is active. Switched off in its menu, it does not affect exports. As host, an export also lists the players in `world.json` (`multiplayer`), marks every player's character, and marks the objects that Together switched off to save time although the game would keep them on (`inactive_by`). Player names are kept unless `AnonymizePlayers` is set; please do not share exports or renders with other players' names without asking them. As a client, the export marks which parts match the host (`sync.json`): the blocks around the player, which the client checks against the host about once a second, the liquid around the players, and the objects the host synchronises (`net_synced`). It also marks remote players whose body Together stopped simulating because they are out of view (`body_frozen`). The rest of a client's layer is its own generation and can differ from the host's, so export as host for a complete map.

The release also contains `CuWorldExport.MapSync.dll`, an optional helper for clients that is off by default (`Enabled` in `BepInEx/config/cu.worldexport.mapsync.cfg`, read at start). While the game runs, it asks the host about the rest of the map one region of 256 by 256 blocks at a time, using the same message Together uses for the region around the player, so over a few minutes the client's blocks match the host's and `sync.json` marks them as checked. It favours the area ahead of the player (below, or above on the ascent layer), waits while frames are slow, and stops with one warning if the host stops answering. It does not sync liquid or objects, needs nothing on the host, and does nothing as host or without Together. Delete the DLL if you do not want it.

Settings are in `BepInEx/config/cu.worldexport.cfg`:

| Setting | Default | Meaning |
|---|---|---|
| `Hotkey` | F9 | Starts an export |
| `OutputDir` | empty | Output folder; empty means `<game folder>/CUWorldExport` |
| `PackZip` | true | One `.cuwe.zip`; false writes a plain folder |
| `ForceTileRandomize` | true | Compute tile orientations for chunks never shown on screen (export only) |
| `ForceLegIk` | true | Spread creature legs and grabber plant tentacles in chunks never shown on screen |
| `UseSpriteCache` | true | Reuse sprite PNGs from `<OutputDir>/.sprite-cache` |
| `AnonymizePlayers` | false | In multiplayer, write `Player 1`, `Player 2`, … instead of player names |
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
- For the names in `world.json` (`names`) it calls the game's language lookups `Locale.GetItem`, `GetBuilding` and `GetOther` once per key, and `FluidManager.LiquidName` once per liquid present in the layer. These read the loaded language; mods that patch them run as usual. A prefix on `BuildingEntity.Start` notes the id each building has when it looks up its name, because mods can change the id later.
- With CUCoreLib installed, it calls CUCoreLib's registry lookups (`TryGetDefinition`, `TryGetOwnerModGuid`, `TryGetTileId`, `TryGetDisplayColor`, `TryGetDisplayName`, `TryGet`, `GetRegisteredIds`, `GetRegisteredIndices`), which only read dictionaries. From Custom Structures it only reads fields. From Casualties Together it reads the session flags `Net.IsRunning`, `IsClient` and `IsHost`, the player list (`playerName`, `playerId`, `IsLocal`, `IsHost`, `body`), the state of its chunk sleep and the keys of `NetObjectRegistry.SyncRegistry`; these are fields and simple property getters. On a client it records when `WorldChunkSync.TilemapSyncUpdate` runs, with a postfix that only notes the time, and reads the state fields of `CuWorldExport.MapSync` when that helper is installed.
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
dotnet build src/CuWorldExport.MapSync/CuWorldExport.MapSync.csproj -c Release   # optional client helper
```

The build references the game's assemblies from `GameDir`; nothing from the game is stored in this repository.

Releases are built this way on a maintainer's machine and published by hand: the build needs the game's assemblies, which cannot be stored in this repository or in public CI. Each release lists the commit it was built from, the game and BepInEx versions it was tested with, and the SHA-256 of each DLL. The build is deterministic, maps local paths away and writes no PDB in Release, so anyone with the same game version and .NET SDK can rebuild the tag and compare. Each DLL embeds the commit id in its informational version (`0.2.0+<commit>`).

## Legal

The code is MIT licensed. Exports contain the game's art (sprites) and data; they belong to their owners. Do not redistribute exports or extracted sprites unless you have the right to do so.
