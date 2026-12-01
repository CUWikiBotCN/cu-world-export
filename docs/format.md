# CUWE export format, schema version 1

Created: 2026-11-28.

One export holds one generated layer of Casualties Unknown at one moment. The game has no world seed, so each export is one random sample of that layer.

The export is a single ZIP file named `<UTC time>-L<layer>-<biome title>.cuwe.zip`, with all files at the archive root. With `PackZip = false` the mod writes the same files into a plain directory named `<UTC time>-L<layer>-<biome title>`. Readers must accept both.

The name is informative; readers take layer data from `world.json`. `<UTC time>` is `yyyyMMddTHHmmssZ`. `<layer>` is the 0-based `biomeDepth`. In `<biome title>`, every character that is not an ASCII letter or digit becomes `_`; leading and trailing `_` are removed, the result is cut to 40 characters, and an empty result becomes `layer`.

All text files are UTF-8 JSON or JSON Lines (one JSON object per line). Binary grids are raw little-endian arrays without headers. Floats are written with round-trip precision. Non-finite floats are written as the strings `"NaN"`, `"Infinity"` and `"-Infinity"`. Text is UTF-8 without a byte order mark. Hashes are lowercase hex.

## Conventions

### Coordinates

- 1 block = 1 Unity unit. The y axis points up.
- Block coordinates `(x, y)` run from `0` to `width - 1` and from `0` to `height - 1`.
- World position of the centre of block `(x, y)`: `(x - halfWidth + 0.5, y - halfHeight + 0.5)`. This is `WorldGeneration.BlockToWorldPos`.
- Chunks are `CHUNKSIZE × CHUNKSIZE` blocks (64 in 1.0.2). Chunk `(cx, cy)` covers blocks `cx*64 … cx*64+63`. Inside a chunk Tilemap, the cell for local block `(i, j)` is `(i - 32, j - 32)`.

### Grid layout

Every grid file stores `width × height` cells. The index of cell `(x, y)` is `x * height + y`. In NumPy: `np.frombuffer(data, dtype).reshape(width, height)`, then `grid[x, y]`.

### References

- `sprite`: a string key into `sprites.json`. `null` means no sprite.
- `material`: a string key into `materials.json`.
- Object references inside component field dumps: `{"$ref": <instance id>, "name": "...", "type": "..."}`. A destroyed Unity object is `{"$ref": null, "destroyed": true, "type": "..."}`.
- Sprite, material and tile-asset keys are Unity instance ids written as strings.
- A `$ref` can point to a GameObject, a component, or an asset. Only GameObjects have lines in `objects.jsonl`; component instance ids differ from the ids of their GameObjects.
- Instance IDs are only valid inside one export.

### Colours

`[r, g, b, a]`, floats from 0 to 1, as Unity stores them (sRGB values for sprite tints).

### Sorting

A sorting reference is `{"layer": "<name>", "layer_id": <int>, "layer_value": <int>, "order": <int>}`. Order of drawing: `layer_value` first, then `order`. `world.json` lists all sorting layers.

## Files

| File | Required | Content |
|---|---|---|
| `manifest.json` | yes | Format, exporter, game, plugins, config, file list with hashes |
| `world.json` | yes | Layer, run and world state |
| `blocks.u16le.bin` | yes | Block id grid (`uint16`) |
| `fluid.u8.bin` | yes | Fluid grid (`uint8`) |
| `tile_xform.u8.bin` | yes | World tile orientation grid (`uint8`) |
| `tile_xform_extra.jsonl` | yes | Tile matrices that do not fit `tile_xform.u8.bin` (may be empty) |
| `chunks.json` | yes | Per-chunk state and backgrounds |
| `palette.json` | yes | Block palette and tile assets |
| `liquids.json` | yes | Liquid render information |
| `liquids/<n>.png` | no | Liquid colour swatches |
| `sync.json` | from 0.3.0, client only | Which parts of a multiplayer client's world match the host |
| `mods.json` | from 0.3.0 | Content registered by mods such as CUCoreLib and Custom Structures |
| `materials.json` | yes | Material table |
| `objects.jsonl` | yes | All GameObjects of the active scene |
| `tilemaps.jsonl` | yes | Tilemaps other than the world chunks (may be empty) |
| `placements.jsonl` | yes | Generation-time placement log (may be empty) |
| `overlays/block_damage.json` | yes | Block damage list |
| `overlays/fungal_rain.png` | no | `WorldGeneration.fungalRainMap` |
| `sprites.json` | yes | Sprite table |
| `sprites/<sha1>.png` | no | Sprite pixels, named by SHA-1 of the PNG bytes |
| `textures.json`, `textures/<sha1>.png` | from 0.1.4 | Whole textures: LineRenderer materials; from 0.2.0 also material texture properties and the textures in `world.json` `render` |
| `skipped.json` | yes | Skipped items and caught errors |

### manifest.json

```json
{
  "format": "cuwe",
  "schema_version": 1,
  "exporter": {"name": "CuWorldExport", "version": "0.1.0"},
  "game": {"product": "...", "version": "...", "unity": "2022.3.62f3"},
  "plugins": [{"guid": "...", "name": "...", "version": "...", "active": true}],
  "config": {"force_tile_randomize": true, "include_sprites": true, "...": "..."},
  "created_utc": "2026-11-28T12:00:00Z",
  "duration_ms": 1234,
  "timings_ms": {"force_randomize": 900, "object_walk": 300, "sprites": 200},
  "stats": {"sprites_total": 196, "sprites_cache_hits": 190, "textures_to_read": 6, "readback_async_ok": 6},
  "placements_complete": true,
  "warnings": ["..."],
  "files": [{"path": "blocks.u16le.bin", "bytes": 2097152, "sha256": "...", "count": 1048576}]
}
```

- `files` lists every other file in the export. `count` follows these rules:

  | File | `count` |
  |---|---|
  | `*.bin` grids | cells (`width × height`) |
  | `*.jsonl` | non-empty lines |
  | JSON file whose top level is an array | its length |
  | `chunks.json`, `palette.json`, `liquids.json` | length of `chunks`, `tiles`, `liquids` |
  | `sprites.json`, `materials.json`, `mods.json` | number of keys |
  | other files | no `count` |
- `plugins` lists every plugin BepInEx found. `active` (from 0.3.0) is false when the plugin object no longer exists; Casualties Together destroys itself when the player switches it off in its menu.
- `placements_complete` is true only when the mod was loaded before the current layer started to generate, every placement hook was installed, and the export does not come from a multiplayer client.
- `warnings` holds non-fatal problems, for example tilemap mismatches.
- `stats` (exporter 0.1.6) counts sprite work: sprites in the table, cache hits, textures read from the GPU, async readbacks that succeeded, failed or did not finish, fallbacks to ReadPixels with their time, and frames spent waiting. With `UseSpriteCache`, sprite PNGs are kept in `<OutputDir>/.sprite-cache/<game version>-<plugin set hash>/` and reused by later exports; the cache never changes what an export contains.

### world.json

| Key | Content |
|---|---|
| `layer` | `{"index": biomeDepth, "title": biomeTitles[biomeDepth], "override": "None" \| "Tutorial" \| "Debug", "title_ref"}`; `title_ref` (from 0.3.3) is `{"ns": "other", "key": "layertitle<index + 1>"}` when `title` is the text of that key, otherwise `null` (for example a title replaced by a mod). The tutorial scene announces `layertitletutorial` on screen, but `title` and `title_ref` still describe `biomeTitles` |
| `run` | `isMercRun`, `unchippedMode`, `lineOfSight`, `totalTraveled`, `endlessLoops`, `runSettings` (object) |
| `size` | `width`, `height`, `chunk_width`, `chunk_height`, `chunk_size`, `half_width`, `half_height` |
| `modifiers` | Active layer modifiers: `[{"index", "type", "fields"}]` |
| `environment` | `ambientTemperature`, `temperatureOffset`, `fogAmount`, `forceRain`, `specialLightEnable`, `allowEarthquakes`, `gravity` `[x, y]`, `background_color`, `sky_material` |
| `time` | `timeSinceFinishedGeneration`, `layerTimeSpent`, `earthquakeTime`, `realTimeElapsed`, `radiation_line` `{"active", "y"}` |
| `player` | `{"object": <id>, "char_type": <int>, "position": [x, y]}` or `null` |
| `chip` | `{"object": <id>, "position": [x, y]}` or `null` |
| `camera` | `{"position": [x, y, z], "orthographic_size": <float>}` |
| `sorting_layers` | `[{"id", "name", "value"}]` |
| `world_tilemap` | `renderer` (`sorting`, `sort_order`, `mode`, `material`), `tile_anchor`, `orientation`, `cell_size` of the world chunk Tilemaps |
| `fluid_ids` | `FluidManager.WorldFluidToLiquidID` as an object, keyed by fluid value |
| `liquid_registry` | From exporter 0.1.2: `Liquids.Registry`, liquid id → field dump of its `LiquidType` (includes `color`) |
| `fields` | `{"WorldGeneration": {...}, "FluidManager": {...}}` generic field dumps (see objects) |
| `render` | From exporter 0.2.0: rendering state, see below |
| `multiplayer` | From exporter 0.3.0: multiplayer session state, see below; `null` when Casualties Together is not installed or is switched off |
| `names` | From exporter 0.3.3: the names the game shows for the entities and world liquids in this export, see below; `null` when the game had no language loaded |

#### render

The state a renderer needs to reproduce the picture without the game's assets. Each part is `null` when it could not be read; the error is in `skipped.json`.

| Key | Content |
|---|---|
| `falloff_lookup` | Texture key (`textures.json`) of the URP 2D renderer's light falloff lookup texture |
| `post_processing` | `{"volume", "weight", "profile", "shared_profile", "components"}` of the global post-processing volume (`ProcessVolume`). `profile` is the profile in effect: the biome profile that the game assigns to `volume.profile`, or `sharedProfile` when the volume has no instance profile |
| `view` | `settings`: game settings that change the picture (`pixelate`, `darkerbackground`, `bloom`, `fullscreen`, `filmgrain`, `brightness`, `reswidth`, `resheight`); `screen`: `[width, height]` in pixels; `pixel_perfect`: `{"enabled", "pixel_ratio", "assets_ppu"}` of the camera's PixelPerfectCamera, or `null` |
| `screen_passes` | Full-screen pass materials on `PlayerCamera`: `mainScreenPass`, `blurPass`, `damagePass`, `bonusPass`. Each is `{"material", "shader", "floats": {"_Name": value}}` or `null`. `mainScreenPass` holds `_PosterizeSteps` and `_Brightness` |
| `extra_sprites` | Sprite keys (`sprites.json`) of sprites the game creates at run time: `crystalring` (gravity crystal ring, prefab `Special/crystalring`) and `crystalringmessy` (`Sprites/crystalringmessy`) |

`components` is keyed by the volume component type name, for example `Bloom`, `ColorAdjustments`, `Tonemapping`. Each is `{"active", "parameters": {"<field>": {"override", "value"}}}`. Values are numbers, booleans, colours and vectors as arrays, enum names as strings, and textures as `{"name", "key"}`. A parameter with `override: false` is not applied; the renderer uses the URP default instead.

#### multiplayer

```json
{
  "mod": "casualties_together", "version": "5.5.6", "role": "host", "anonymized": false,
  "players": [{"index": 1, "name": "...", "local": true, "host": true, "object": 1000, "body": 1002,
               "char_type": 0, "position": [x, y], "alive": true, "body_frozen": false}],
  "chunk_sleep_objects": 1234,
  "inactive_by_counts": {"casualties_together:chunk_sleep": 1234, "casualties_together:wallhole_zones": 98},
  "net_synced_objects": 2345,
  "lookups_missing": []
}
```

- `role` is `offline` (Together active, no session), `host`, `dedicated_server` or `client`; `null` when it could not be read.
- `players` are ordered by Together's network id. `index` starts at 1 and stays the same within one export. `object` is the root object of the player's character in `objects.jsonl`, `body` the object with the `Body` component; both are `null` for a player without a body, for example a spectator.
- `name` is the player name as Together shows it. With the exporter setting `AnonymizePlayers` it is `Player <index>`, and `anonymized` is true; the exporter then also replaces the names in object names, paths, TextMeshPro texts and `skipped.json` (see objects).
- `body_frozen` (from 0.3.1) is true for a remote player whose body Together froze on this client. From Together 5.5.6 a client stops simulating remote players outside its view: their pose stays as it was, physics stops, and their components (lights included) are switched off, so `enabled` is false on them in `objects.jsonl`. In a test the root `position` still followed the player. It is false for the local player and in host exports, and `null` when it could not be read (Together before 5.5.6 does not freeze bodies).
- Player names are personal data, and screenshots of renders get shared. A consumer that shows player names, for example nametags or a player list, should offer to show `Player <index>` instead.
- `chunk_sleep_objects` counts objects that Together's chunk sleep switched off to save time (see `inactive_by` in objects). `inactive_by_counts` (from 0.3.1) counts the objects per `inactive_by` mark.
- `net_synced_objects` counts objects that Together synchronises over the network (see `net_synced`).
- A multiplayer layer is not the vanilla layer for the same run. For example, Together 5.5.6 removes the liquid and several traps (geysers, saw blades, coils, gun mines, stalactites, bear traps, spike stabbers) from the top chunk row after the layer generates. `placements.jsonl` still lists what generation placed.
- Not exported: the random state Together sends to clients before a layer generates, and Together's game rules. The random state does not reproduce a layer (in tests, client and host got the same state and still placed structures differently), and the game has no seed to enter it into. The rules only change play (chat, PvP, revival, nametags and similar), not the layer. Either can be added when a consumer needs it.

### blocks.u16le.bin

`WorldGeneration.worldBlocks`. The value is an index into `palette.json` `tiles`. 0 is air.

### fluid.u8.bin

`FluidManager.fluid`. 0 is empty. A value `v > 0` is drawn by particle system `v - 1`, which is `liquids.json` `liquids[v - 1]`. `world.json` `fluid_ids` is keyed by `v` itself and gives the liquid item id the game uses when the fluid is collected (1 is `groundwater`; 6, magma, is empty).

### tile_xform.u8.bin

Orientation of each world tile, read from the chunk Tilemaps with `GetTransformMatrix`. The linear part of the matrix is `R(q) · diag(f, 1)`, where `R(q)` is a counter-clockwise rotation by `q × 90°` and `f` is −1 when mirrored.

| Bits | Meaning |
|---|---|
| 0–1 | `q`, quarter turns counter-clockwise |
| 2 | mirrored: x is negated before the rotation |
| 3–6 | reserved, always 0 |
| 7 | the matrix is not `R(q) · diag(f, 1)` with zero translation and an identity z/w part; see `tile_xform_extra.jsonl`. Bits 0–6 are 0 when bit 7 is set |

Mirroring both axes is the same as a 180° rotation, so the game's flip X + flip Y is stored as `q + 2` without bit 2.

`tile_xform_extra.jsonl` lines: `{"x": <block x>, "y": <block y>, "m": [16 floats, column-major]}`.

A chunk whose `randomize` is `none` still has identity matrices. See `chunks.json`.

### chunks.json

```json
{
  "chunk_width": 16, "chunk_height": 16,
  "chunks": [{
    "cx": 0, "cy": 0,
    "randomize": "natural",
    "renderer_enabled": false,
    "tilemap_object": 123,
    "tile_mismatches": 0,
    "background": {"object": 456, "sprite": "...", "color": [...], "sorting": {...}, "material": "...", "draw_mode": "Tiled", "size": [64, 64], "position": [x, y, z]}
  }]
}
```

- `randomize`:
  - `natural`: the game randomised the chunk because it was on screen; the codes are read from the Tilemap.
  - `computed` (exporter 0.1.7): the chunk was never on screen; the exporter computed the codes with the same algorithm as `ChunkScript.RandomizeTiles` (own random start value per chunk) and wrote them to the export only. The game will roll its own orientations when the chunk is first shown, so these are a sample of the same distribution, not the tiles the player will later see.
  - `forced` (exporter 0.1.2–0.1.6): the exporter ran the game's `RandomizeTiles` on the live Tilemap before reading. This triggered a long collider rebuild and was replaced by `computed`.
  - `none`: never randomised (randomising disabled); identity matrices.
- `tile_mismatches` counts cells where the Tilemap tile is not `palette.tiles[block]`.
- `background` is the `ChunkBack` SpriteRenderer, or `null`.

### palette.json

```json
{
  "tiles": [{"index": 0, "asset": null, "block_info": {...}}, {"index": 1, "asset": "789", "block_info": {"name": "...", "health": 1.0, "noVariation": false, "...": "..."}}],
  "tile_assets": {"789": {"name": "...", "type": "Tile", "sprite": "...", "color": [...], "flags": "...", "collider_type": "...", "transform": [16 floats]}},
  "biome_titles": ["..."],
  "tile_colors_unused": [[...]],
  "special_null_tile": "790"
}
```

- `tiles[i]` describes block id `i`. `asset` is a key into `tile_assets`.
- `block_info` is the result of `WorldGeneration.GetBlockInfo(i)`, a pure lookup.
- `mod` (from 0.3.0) is present on tiles that a mod library registered, for example `{"source": "cucorelib", "id": "mytile", "owner": "<plugin guid>"}`. CUCoreLib assigns block ids when the game starts, so the same id can mean a different tile in another export; `id` stays the same.
- `tile_assets` holds every tile asset found in the world palette and in `tilemaps.jsonl`.
- `tile_colors_unused` is `WorldGeneration.tileColors`. The game never reads it. Do not use it as a render colour.

### liquids.json

```json
{
  "liquids": [{
    "type": 0, "fluid_value": 1, "id": "groundwater",
    "particle_object": "<prefab name>", "material": "...", "sorting": {...},
    "swatch": "liquids/0.png",
    "start_color": [...], "start_size": 1.25
  }],
  "surface_rule": {"cell_size": 1.25, "surface_height": 0.625, "surface_offset_y": -0.3125}
}
```

`mod` (from 0.3.0) is present on liquids that a mod library registered, for example `{"source": "cucorelib", "id": "mylake"}`. CUCoreLib draws these liquids itself, so their colour in game is `display_color` in `mods.json`, not the swatch.

The game draws liquids as particles, one per filled cell, only near the camera. Each particle is a `cell_size` square centred on the block centre. Cell `(x, y)` is a surface cell when `fluid[x, y+1] == 0 && (fluid[x+1, y] == 0 || fluid[x-1, y] == 0)`; only the fluid grid matters, not blocks. Cells outside the grid count as 0 (the game never draws the outermost cells). A surface cell is `surface_height` tall and its centre moves by `surface_offset_y`. With this rule the inner top cells of a flat pool stay full height; only top cells next to an empty side are halved. `FluidManager.liquidColors` is not a render colour; its alpha is about 0. The swatch is the particle material rendered into a 32×32 texture. Treat it as best effort and compare it with `materials.json`.

### sync.json

Written only by a multiplayer client (`world.json` `multiplayer.role` is `client`). A client generates the layer itself from the host's random state, then receives the host's objects, and the host's blocks and liquids only near the players. Elsewhere the client's world is its own result. In tests the terrain caves matched the host when the client was connected while the layer generated, but structures were placed elsewhere (7% of all blocks differed); on a layer the client joined after it had generated, the whole terrain differed (38% of all blocks).

```json
{
  "role": "client",
  "sync_chunk_tiles": 32,
  "grid": [32, 32],
  "tiles": {
    "log": "installed",
    "region_now": {"x": 4, "y": 10, "w": 8, "h": 8},
    "checked_seconds_ago": [[null, 12.3, ...], ...],
    "map_sync": {"version": "0.1.0", "state": "running", "regions_requested": 40, "chunks_received": 380,
                 "confirmed_seconds_ago": [[null, 30.4, ...], ...], "lookups_missing": []}
  },
  "fluid": {"regions": [{"player": 2, "chunks": {"x": 5, "y": 12, "w": 3, "h": 3}}]}
}
```

- The world is divided into `grid` sync chunks of `sync_chunk_tiles` × `sync_chunk_tiles` blocks. Sync chunk `(cx, cy)` covers blocks `cx * 32` to `cx * 32 + 31` in x, and the same in y. Regions are given in sync chunks.
- Blocks: about once a second the client sends the hashes of the sync chunks in a region around its player, and the host sends back the blocks of each chunk that differs. `checked_seconds_ago[cx][cy]` is the time from the last such check to the export, or `null` when the chunk was not checked on this layer. Changes the host made after the check are not included.
- `map_sync` (from 0.3.2) is present when the helper `CuWorldExport.MapSync` is installed, otherwise `null`. The helper asks the host about regions away from the player in the background. Each region is sent twice, and every request carries one deliberately wrong hash so the host always answers with that chunk, which shows the request arrived. After the second request a chunk counts as confirmed: the host either sent its copy or found it equal. A correction lost in both requests still looks like a match. `confirmed_seconds_ago` uses the same layout as `checked_seconds_ago` and is `null` when the helper is off. `state` is `off`, `waiting`, `running`, `idle` (everything confirmed recently), `stopped: <reason>` or `failed: <error>`. `checked_seconds_ago` includes these confirmations: per chunk it is the more recent of the two.
- `log` is `installed` when the exporter recorded the checks. Otherwise (`missing`: the Together method was not found; `failed: ...`: recording stopped after an error) `checked_seconds_ago` holds only the helper's confirmations, or is `null` without them, and `region_now` is still known.
- `region_now` is the region the client checks at the time of the export. The exporter computes it the way Together does.
- Liquids: the host sends the liquid around every player except the host's own player to all clients, one sync chunk at a time. `fluid.regions` lists these regions at the time of the export; the client simulates liquid everywhere else itself. The host also sends the chunk below a player who stands outside liquid; it is not listed.

### mods.json

Content that mods registered, keyed by mod. The file is an empty object when no supported mod is loaded.

```json
{"cucorelib": {
  "version": "1.2",
  "tiles": [{"index": 43, "id": "mytile", "owner": "<plugin guid>"}],
  "liquid_tiles": [{"fluid_value": 8, "id": "mylake", "display_color": [...], "display_name": "...",
                    "display_description": "...", "visual_sprite": "<sprite key>", "visual_material": "<material key>",
                    "info": {...}}],
  "buildings": [{"id": "mycrate", "owner": "<plugin guid>"}],
  "structures": ["myhut"],
  "lookups_missing": []
}}
```

- The exporter reads CUCoreLib through its public registry lookups by reflection. A lookup that the installed version lacks is named in `lookups_missing`, and the data it provides is left out as an empty list or `null` values. A section that failed while reading is `null`, and the error is in `skipped.json`.
- `owner` is the GUID of the plugin that registered the entry, or `null` when CUCoreLib does not know it.
- `info` is a field dump of CUCoreLib's `CustomLiquidTileInfo`.

[Custom Structures](https://github.com/jimmyking9999999/CU-Custom-Structures) (`com.Jimmyking.morestructures`):

```json
{"custom_structures": {
  "version": "1.4.0",
  "structures": [{"id": "BrickFactory", "width": 40, "height": 22, "spawn_counts": [0, 1, 1, ...]}],
  "world_layer": {"title": "...", "source_file": "MyLayer.ms2.json"},
  "lookups_missing": []
}}
```

- `structures` lists every loaded structure definition. `width` and `height` are in blocks, `null` when the structure has no compiled shape. `spawn_counts[i]` is the number of placements on layer `i` as the structure file defines it; the player's Custom Structures settings can change the actual number.
- `world_layer` is set when a Custom Structures world project replaced the terrain of this layer, otherwise `null`. Such a layer has no vanilla structures or liquids.
- Where each structure was placed is in `placements.jsonl`.
- The exporter reads the static fields `StructureLocations`, `StructureDefinitions` and `WorldLayerSelectionCache` of `Custom_Structures.WorldGenerationPatcher` by reflection. A missing field is named in `lookups_missing`.

### materials.json

`{"<key>": {"name", "shader", "shader_info", "render_queue", "keywords": [...], "properties": {"_Name": {"type": "Color" | "Float" | "Range" | "Vector" | "Texture" | "Int", "value": ...}}}}`

`shader_info` (exporter 0.1.1 and later) describes the first subshader: `light_modes` lists the `LightMode` tag of each pass, `light_keywords` lists shader keywords that contain `LIGHT`, and `lit_2d` is true when the shader has `USE_SHAPE_LIGHT_TYPE_*` keywords, that is, when URP 2D lights affect it.

A Texture value is `{"name", "width", "height"}` or `null`. From exporter 0.2.0 it also has `key`, the texture key in `textures.json`, so shader textures such as liquid noise and WallHole ground can be read from the export.

### objects.jsonl

One line per GameObject. The exporter walks all root objects of the active scene and their children, including inactive ones. Objects of the `DontDestroyOnLoad` scene and assets are not included.

```json
{
  "id": 1000, "parent": null, "path": "Experiment(Clone)/Body/Head",
  "name": "Head", "base_name": "Head",
  "active_self": true, "active_in_hierarchy": true,
  "tag": "Untagged", "layer": 0,
  "position": [x, y, z], "rotation": [x, y, z, w], "euler_z": 0.0, "lossy_scale": [x, y, z],
  "local": {"position": [...], "rotation": [...], "scale": [...]},
  "category": "player",
  "chunk": [cx, cy], "chunk_active": true,
  "in_container": null,
  "components": [{"type": "UnityEngine.SpriteRenderer", "...": "..."}]
}
```

- `base_name` removes `(Clone)` suffixes. `tag` can be `null` when Unity cannot read it. `euler_z` is in degrees from 0 to 360.
- `category` is a hint. Renderers may override it.

  | Category | Meaning |
  |---|---|
  | `terrain` | World chunk Tilemaps and their `ChunkBack` backgrounds. Their content is already in the grid files and `chunks.json` |
  | `world` | Generated content: entities, items, structure parts |
  | `player` | The player character and everything under it; from 0.3.0 every player's character in a multiplayer session |
  | `camera` | Objects under the main camera |
  | `ui` | Objects under a Canvas |
  | `overlay` | Line of sight, radiation line and similar full-screen helpers |
  | `fx` | Short-lived effects (hit flash, damage numbers, dust, explosions, block cracks) |
  | `scene` | Objects that come from the scene file: backdrop, border walls, managers |
- `chunk` is the chunk under the object position, or `null` outside the world; `chunk_active` is then `null` too. `chunk_active` is true when that chunk's renderer was enabled. Only active chunks run physics, AI and IK, so positions in inactive chunks can be unsettled.
- `in_container` is the object id of the nearest ancestor with a `Container` component.
- `player` (from 0.3.0, multiplayer only) is set on the root object of each player's character: `{"index": <world.json multiplayer index>, "local": <bool>}`.
- `name_ref` (from 0.3.3) is set on objects with an `Item` or `BuildingEntity` component: `{"ns", "key"}` pointing into `world.json` `names.entries`, with the language key the game used for the name: the item id, or the building id the building had when it started. The key is not the object name; for example the object `HeatButton` has `{"ns": "buildings", "key": "lifepodbuttonheat"}`, and Casualties Together renames network copies to `SyncInfo(...)` without changing the key. The building key can differ from the building's current `id`: Casualties Together changes some ids after the name was looked up, for example every trader starts as `trader` (shown as "Survivor") and becomes `trader1`, `trader2` or `trader3`. Then `name_ref` also has `id` with the current id; consumers that group by type should use `id` when present, not the key. `text` is added when this instance shows other text than the entry: a label the player wrote on an item, or a building name a mod changed. It applies to this instance only. Objects with an empty id have no `name_ref`.
- `net_synced: true` (from 0.3.0, multiplayer only) marks objects that Together synchronises over the network. In a client export these are copies of the host's objects; world objects without it are left over from the client's own generation.
- `inactive_by` (from 0.3.0) names a mod that switched the object off although the game would keep it active. A consumer that draws the layer as the game holds it should treat these objects as active; their children keep their own `active_self`. New values can appear; treat an unknown value the same way. Casualties Together uses several mechanisms, and the area each keeps awake depends on the Together version and its settings:
  - `casualties_together:chunk_sleep`: items and buildings far from the players. Up to Together 5.5.5 that is outside the 3×3 chunks around each player; from 5.5.6, with its `CpuAdv` setting on (the default), outside the camera view of each player plus 8 units, 60 units for enemies and hazards.
  - `casualties_together:cull_world` (from 0.3.1, Together 5.5.6 and later): items, buildings, creatures and wall holes near the edge of the view that Together's view culling switched off.
  - `casualties_together:wallhole_zones` (from 0.3.1): wall holes (`wallholes` objects in the chunk tilemaps) outside the 3×3 chunks around this machine's own player. 0.3.0 exports leave these unmarked.
- Together puts player names into object names as `<prefix><name>` or `<prefix><name>_<suffix>`, with the prefixes `Character_`, `Body_`, `CharacterNametag_`, `GenCharacter_`, `PlayerObject_`, `fingerpointercircle_` and `fingerpointerarrow_`, and the nametag text is the name. With `AnonymizePlayers` the exporter replaces the name in such path segments, and strings that equal a player name, with `Player <index>`. Other text that contains a name is not changed.
- Components from mods are listed with their type only; their fields are not dumped.

#### Components

The Transform is not listed; its data is in the object keys. Every component has `type` (full type name) and `enabled` when it has one. A missing script is `{"type": "<missing script>"}`. A component that failed to serialise has `$error`. Known Unity types add the keys below. Assembly-CSharp types add `fields`. Other types only have `type`.

| Type | Extra keys |
|---|---|
| `SpriteRenderer` | `sprite`, `color`, `flip_x`, `flip_y`, `draw_mode`, `size`, `tile_mode`, `mask_interaction`, `sorting`, `material`, `bounds` `{"min", "max"}` |
| `LineRenderer` | `use_world_space`, `positions`, `loop`, `start_width`, `end_width`, `width_multiplier`, `start_color`, `end_color`, `material`, `sorting`; `ik_forced: true` when the exporter ran the leg IK (exporter 0.1.2, see below); from 0.1.4 `texture_mode` (`Stretch`, `Tile`, …) and `main_texture`, a key into `textures.json` |
| `TrailRenderer`, `MeshRenderer` | `material`, `sorting`, `bounds` |
| `ParticleSystem` | `particle_count`, `max_particles`, `is_playing`, `start_color`, `start_size`, `material`, `sorting`, `render_mode` |
| `Light2D` | `light_type`, `color`, `intensity`, `inner_radius`, `outer_radius`, `inner_angle`, `outer_angle`, `falloff_intensity`, `sorting_layers` (sorting layer ids, or `null`); from exporter 0.1.1: `overlap_operation`, `light_order`, `blend_style`, `volume_intensity`, `volume_enabled`, `cookie_sprite`, `shadows_enabled`, `shadow_intensity` |
| `TMP_Text` (TextMeshPro) | `text`, `color`, `font_size` |
| `Rigidbody2D` | `body_type`, `simulated`, `velocity`, `angular_velocity`, `sleeping`, `mass`, `gravity_scale` |
| `Collider2D` | `is_trigger`, `bounds` |
| `Tilemap` | `tilemap`: id of the record in `tilemaps.jsonl` (`null` for world chunks) |
| `TilemapRenderer`, `ParticleSystemRenderer` | nothing extra; written with their Tilemap or ParticleSystem |
| `Animator` | `controller` (name or `null`), `speed` |
| `Camera` | `orthographic_size` |

`WaterContainerItem` components also get `derived` (exporter 0.1.2): `average_color`, `current_total`, `capacity`, `fill_amount`. The game sets the colour and fill of the `LiquidFill` child only when the object is first drawn, so far containers keep a white fill and `_FillAmount` 0 in their own fields. `derived` holds the values the game would set.

With `ForceLegIk` (exporter 0.1.2, on by default), the exporter runs the game's IK step (`IKHandle.UpdateIK`) for 60 frames on handles in inactive chunks and then writes the LineRenderer as `IKHandle.Update` would. From 0.3.1 this includes handles under objects that a mod switched off (`inactive_by`), which Casualties Together does with creatures far from the players. Only leg state (and from 0.1.9 the `GrabberPlant.tipPos`) changes. Those LineRenderers have `ik_forced: true`, and their pose is an approximation. Up to 0.3.0 the exporter called `IKHandle.Update` itself; with Casualties Together 5.5.5, which skips that method outside the local player's chunks, every forced line in those exports has all its points in one place.

- `SpiderHandler` legs: a creature that never moved keeps its leg targets at the leg roots and its segments at prefab positions near the world origin, so the plain IK folds every leg towards the origin. From 0.1.5 each leg is first laid out straight from the body centre through its root and aimed at 85% of its length in that direction, which gives the spread pose the legs take once the creature walks. 0.1.2–0.1.4 exports have the folded pose.
- `GrabberPlant`: a plant that never ran `Update` keeps its tip at `tipPos = (0, 1)`, so the plain IK folds the whole tentacle next to the root (0.1.2–0.1.8 exports). From 0.1.9 the exporter repeats the tip walk of `GrabberPlant.Update` (holding nothing, time scale 1) for 30 simulated seconds in 1/60 s steps, from 0.1.11 for 15 s in 0.05 s steps, with the plant's own noise and random offset, using read-only `Physics2D` ground queries, and runs the IK every frame. The tentacle gets the curled pose it has in game; the exact pose is one sample of the walk.

#### Field dumps

`fields` is a generic dump of all instance fields of an Assembly-CSharp component, public and private, read by reflection. Property getters and game methods are never called, so the dump has no side effects.

- Primitives and strings are written as they are. Enums are written as their name.
- `Vector2/3/4`, `Vector2Int/3Int`, `Quaternion` and `Color` become arrays. `Rect` becomes `{"x", "y", "w", "h"}`. `Bounds` becomes `{"center", "size"}`.
- Unity objects become references (see Conventions).
- Arrays, lists and other `IList` collections become arrays. Collections longer than the configured limit become `{"$truncated": <length>, "items": [first items]}`. Multi-dimensional arrays become `{"$multidim": [lengths]}` without content.
- Dictionaries become `[[key, value], ...]`.
- Other plain C# objects become `{"$type": "...", "fields": {...}}` up to the configured depth. Deeper objects become `{"$type": "..."}`.
- Delegates, events, coroutines and pointers become `{"$type": "..."}`.
- A field that throws becomes `{"$error": "..."}`.

### tilemaps.jsonl

One line per Tilemap that is not a world chunk, for example structure background tilemaps.

```json
{
  "id": 1, "object": 555, "path": "...",
  "cell_bounds": {"min": [x, y, z], "size": [x, y, z]},
  "tile_anchor": [...], "orientation": "XY", "color": [...],
  "position": [...], "lossy_scale": [...], "rotation": [...],
  "renderer": {"enabled": true, "sorting": {...}, "material": "...", "mode": "Chunk", "sort_order": "BottomLeft"},
  "cells": [[x, y, "<tile asset>", <xform>, [r, g, b, a] | null]]
}
```

Cells hold only non-empty cells. `<xform>` uses the same code as `tile_xform.u8.bin`. When bit 7 is set, a sixth element holds the 16 matrix floats.

### placements.jsonl

The mod patches generation methods with Harmony postfixes and logs each call:

```json
{"seq": 0, "method": "GenerateObjectAtPos", "space": "block", "pos": [x, y],
 "tilemap": {"name": "...", "root": "...", "cell_bounds": {...}}, "prefab": null,
 "args": {"blockChance": 0.75, "genMode": true}, "during_generation": true, "biome_depth": 3}
```

| Method | `space` | Meaning of `pos` |
|---|---|---|
| `GenerateObjectAtPos`, `GenerateObjectAtPosFast` | `block` | Block that receives tilemap cell (0, 0) |
| `GenerateEntityAtPos` | `world` | World position given to the method (the method subtracts 0.5 before placing children); `prefab` is the name of the prefab GameObject |
| `GenerateTree`, `GenerateBigMushroom` | `block` | Root block |
| `cucorelib:StructureRegistry.PlaceStructure` | `world` | Centre of a CUCoreLib structure; `prefab` is the structure id, `args` holds `width` and `height` in blocks |
| `custom_structures:StructureLocations` | `world` | Centre of a Custom Structures structure; `prefab` is the structure id, `args` holds `width` and `height` in blocks |

Entries of `custom_structures:StructureLocations` are not logged by a hook. They are copied from the list that Custom Structures keeps for the current layer when the export runs, so they are present even when `placements_complete` is false, and their `during_generation` is `null`. They follow the logged entries.

`tilemap.cell_bounds` has the same shape as in `tilemaps.jsonl`. The log restarts when the game starts to generate a new world. If the mod was loaded later, the file is empty and `placements_complete` is false. Treat placements as optional data.

### overlays

- `block_damage.json`: `[{"pos": [x, y], "damage": <float>}]` from `WorldGeneration.blockDamages`.
- `fungal_rain.png`: `fungalRainMap` as PNG at the texture's own size, when present. As with all PNGs here, the top image row is the highest texture row (largest y).

### sprites.json

```json
{"<key>": {"name": "...", "texture": "...", "texture_size": [w, h],
           "rect": [x, y, w, h], "texture_rect": [x, y, w, h], "texture_rect_offset": [x, y],
           "pivot": [px, py], "pixels_per_unit": 8.0, "border": [l, b, r, t],
           "packed": false, "png_rect": [x, y, w, h], "png": "sprites/<sha1>.png",
           "texture_runtime": false}}
```

- `rect` and `pivot` are in pixels; `pivot` is measured from the bottom-left of `rect`. All rects are `[x, y, w, h]` with y measured upwards from the bottom of the texture.
- `png` holds the texture pixels inside `png_rect`: `texture_rect` (or `rect` when `texture_rect` is `null`, which happens for tightly packed sprites), rounded outwards to whole pixels and clipped to the texture. It is `null` when sprites are not included or reading failed.
- Placing the PNG: its bottom-left corner sits at `texture_rect_offset + png_rect.xy − texture_rect.xy` pixels from the bottom-left of `rect`. When `texture_rect` is `null`, use `png_rect.xy − rect.xy`, or for packed sprites treat the PNG as covering the whole `rect`.
- Packed atlas sprites have `packed: true`. When `texture_rect` cannot be read, `uv_rect` is the bounding box of the sprite UVs in the atlas, and `png_rect` is taken from it. The 1.0.2 game uses no sprite atlases.
- An entry that failed is `{"png": null, "$error": "..."}`.
- Several keys can share one PNG.
- `texture_runtime` (from 0.3.0) is true when the texture was created while the game ran, for example by a mod or a multiplayer skin, instead of loaded from the game files. Such textures never go through the sprite cache.

### textures.json

From exporter 0.1.4: `{"<key>": {"name", "size": [w, h], "wrap_mode", "filter_mode", "png": "textures/<sha1>.png" | null}}`. Keys are texture instance ids. The PNG holds the whole texture, top row = top of the texture.

From exporter 0.2.0 each entry also has `wrap_u`, `wrap_v` (the wrap mode per axis), `srgb` (the texture is sampled with sRGB decoding) and `graphics_format`. The PNG keeps the stored values in both cases: an sRGB texture holds sRGB-encoded colours, and a linear texture (`srgb: false`, for example a noise or lookup texture) holds its raw values. Exporters before 0.2.0 encoded linear textures to sRGB.

### skipped.json

`{"counts": {"<reason>": <int>}, "samples": {"<reason>": ["<path>", ...]}, "errors": [{"path", "component", "message"}], "error_count": <int>}`

Reasons have the form `component-type-only:<type>` for components that are listed by type name only. `errors` keeps the first 500 errors; `error_count` is the total.

#### names

```json
{
  "language": "zh-CN", "language_name": "简体中文", "language_version": "1.0.2",
  "entries": {
    "main": {"bandage": {"text": "绷带"}, "mymoditem": {"text": "My mod item", "from": "mod"}},
    "buildings": {"lifepodbuttonheat": {"text": "温度开关"}, "KMPSR_Lifepod": {"text": "KMPSR_Lifepod", "missing": true}},
    "other": {"redsludge": {"text": "猩红垢泥"}, "layertitle1": {"text": "砾石荒原"}}
  },
  "fluids": {
    "7": {"ns": "other", "key": "redsludge"},
    "8": {"ns": null, "key": null, "text": "Glowing goo", "mod": "mylake"}
  }
}
```

The game looks every name up with `Locale.GetString(key, type)`; its sections are the namespaces `main` (items), `buildings` (buildings and creatures), `moodles` and `other`. `name_ref` in `objects.jsonl`, `layer.title_ref` and `fluids` point into `entries` with a namespace and a key. Match both exactly; keys keep their case and can contain `/`. The same key can exist in several namespaces with different text.

- `language` is `Locale.currentLangName`: the file name of the language in the game's `Lang` folder, for example `EN` or `zh-CN`. `language_name` and `language_version` come from that file. The game does not fall back to another language: a key that the language lacks shows as the key itself.
- `entries` holds only keys this export refers to. `text` is what the game shows for the key, line breaks and rich text tags included. For items it is `ItemInfo.fullName`, which mods such as CUCoreLib may have set; otherwise the result of `Locale.GetString`, with any mod patches on it.
- `from: "mod"`: the language has no text for the key, or other text than shown, and a mod supplied the text. Its language is unknown. Mods that merge their own language files into the game's (CUCoreLib can) are not told apart from the game's text.
- `missing: true`: nothing supplied text, so the game shows the key itself and `text` equals the key. Only this flag means missing; text such as `???` is real text.
- `fluids` is keyed by the fluid value in `fluid.u8.bin` and lists the values present in this layer. For each value the exporter asks the game for the name at one cell holding it (`FluidManager.LiquidName`). The game's own liquids 1 to 7 get the key from the exporter, because the game has them only inside that method: 1 `water`, 2 `lumalgae`, 3 `oil`, 4 `sap`, 5 `dirtywater`, 6 `magma`, 7 `redsludge`, all in `other`. Any other value, or a vanilla value whose shown name differs from its key's text, has `ns` and `key` `null`, `text`, and, for CUCoreLib liquids, `mod` with the id from `mods.json` `liquid_tiles`. These are the names of liquids in the world; `fluid_ids` gives the ids of the liquids collected from them, which have their own names.
- The orange layer prefix that some layer modifiers add to the title on arrival is cleared by the game after it is shown and is not exported.
- Names of collected liquids, whether the player recognised an item (unrecognised items show a generic name such as `unknownmedical`), block names and descriptions are not exported yet.

## Versioning

Additions that old readers can ignore keep `schema_version` 1. Changes that break readers increase it.
