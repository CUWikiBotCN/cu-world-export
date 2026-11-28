# cuwe-reader

Created: 2026-11-28.

`cuwe_reader` reads and validates Casualties Unknown world exports (CUWE). The CuWorldExport mod writes one generated layer into a `.cuwe.zip` file or into a plain directory. The format is defined in [`docs/format.md`](../docs/format.md) (schema version 1). That document is the source of truth; this package follows it.

Requirements: Python 3.11 or later, NumPy and Pillow.

## Install

With [uv](https://docs.astral.sh/uv/), from this directory:

```sh
uv sync
uv run cuwe validate path/to/export.cuwe.zip
```

From another directory, add `--project path/to/python` to `uv run`. With pip: `pip install ./python`.

## Command line

```sh
cuwe validate <path>   # check the export, print a summary; exit code 1 on problems
cuwe info <path>       # layer, size, counts, top block ids, liquids, object categories
```

`<path>` is a `.cuwe.zip` file or an export directory. Exit code 2 means that the path cannot be opened.

## Python API

```python
from cuwe_reader import open_export, validate, decode_xform, block_to_world

with open_export("export.cuwe.zip") as export:
    print(export.world["layer"]["title"], export.blocks.shape)
    stone = export.blocks == 2  # grids are indexed [x, y]
    for obj in export.objects():
        if obj["category"] == "player":
            print(obj["path"], obj["position"])
    report = validate(export)
    print(report.ok, report.problems)
```

| Name | Result |
|---|---|
| `open_export(path)` | `Export` for a `.cuwe.zip` file or a directory. Files may sit at the archive root or in one top-level folder. Use it as a context manager or call `close()`. |
| `Export.manifest`, `world`, `chunks`, `palette`, `liquids`, `materials`, `sprites`, `skipped` | Parsed JSON of the file with the same name |
| `Export.block_damage` | `overlays/block_damage.json` as a list |
| `Export.blocks` | `np.uint16` array, shape `(width, height)`, indexed `[x, y]` |
| `Export.fluid`, `Export.tile_xform` | `np.uint8` arrays, same shape |
| `Export.tile_xform_extra` | List of `{"x", "y", "m"}` records |
| `Export.objects()`, `tilemaps()`, `placements()` | Iterators over the JSON Lines records |
| `Export.objects_by_id()` | Dict of all objects by instance id (cached) |
| `Export.sprite_image(key)` | `PIL.Image` with the pixels of `png_rect`, or `None` when the key is null, unknown or has no PNG |
| `Export.read_bytes(relpath)`, `exists(relpath)`, `names()` | Raw file access. Paths use `/`. Paths with `..`, `\`, empty parts or a leading `/` are rejected. |
| `validate(export_or_path)` | `Report` with `problems`, `warnings`, `summary` and `ok` |
| `decode_xform(code, extra=None)` | 2x2 matrix for a `tile_xform` code (see below) |
| `block_to_world(x, y, world)` | World position of the block centre. `world` is `export.world`. Works with NumPy arrays. |
| `world_to_block(wx, wy, world)` | Block that contains a world point. The result can be outside the grid. |
| `as_float(value)` | Float from a JSON number or from `"NaN"`, `"Infinity"`, `"-Infinity"` |

JSON and grid properties read their file once and cache the result. Grids are read-only. JSON parsing is strict: a bare `NaN` or `Infinity` token is an error, because the format writes non-finite floats as strings.

### Tile orientation

`decode_xform(code)` returns `R(q) @ diag(f, 1)` as an integer matrix, where `q = code & 3` counts quarter turns counter-clockwise and `f = -1` when bit 2 is set (x is mirrored before the rotation). When bit 7 is set, pass the 16 column-major floats from `tile_xform_extra.jsonl` (or the whole record, or the sixth element of a `tilemaps.jsonl` cell) as `extra`; the result is then a float matrix. The result holds the linear part only, without translation. Reserved bits 3 to 6 are ignored.

## Validation rules

`validate` reports a problem when:

- `manifest.json` is missing or is not a JSON object, `format` is not `"cuwe"`, or `schema_version` is not 1.
- A `files` entry has no path, an unsafe path, a duplicate path, or lists `manifest.json` itself.
- A listed file is missing, or its byte size or SHA-256 differs from the manifest.
- A required file (see the table in the format) is missing.
- A file in the export is not listed in `files`.
- A `count` differs from the count rule below.
- `world.json` `size.width` or `size.height` is not `chunk_width` or `chunk_height` times `chunk_size`.
- A grid file is not `width * height * item size` bytes (2 for `blocks.u16le.bin`, 1 for `fluid.u8.bin` and `tile_xform.u8.bin`).
- A block id is not less than the number of `palette.json` `tiles`, or `tiles[i].index` is not `i`.
- A fluid value is greater than the number of `liquids.json` `liquids`, `liquids[i].type` is not `i`, or a swatch file is missing.
- A `tile_xform` cell has bit 7 but no `tile_xform_extra.jsonl` record, a record has no bit 7 in the grid, or a matrix does not have 16 values.
- `chunks.json` dimensions differ from `world.json`, or the number of chunks is not `chunk_width * chunk_height`.
- A sprite `png` file is missing, its name is not the SHA-1 of its bytes, or its pixel size differs from `png_rect`.
- Two objects have the same id, or a `parent` or `in_container` id does not exist.
- A file cannot be parsed (for example invalid JSON or a bare `NaN`).

It gives a warning, which does not fail validation, when `tile_xform` cells have reserved bits 3 to 6 set, or when the manifest gives a `count` for a file that has no count rule.

### Count rule

The manifest `count` is checked against these values:

| File | Count |
|---|---|
| `*.bin` grids | Cells: bytes divided by the item size from the name (`u8` = 1, `u16le` = 2) |
| `*.jsonl` | Non-empty lines |
| `*.json` with a top-level array (`overlays/block_damage.json`) | Array length |
| `chunks.json`, `palette.json`, `liquids.json` | Length of `chunks`, `tiles` and `liquids` |
| `sprites.json`, `materials.json` | Number of keys |
| Other files (`world.json`, `skipped.json`, PNG files) | No count |

## Synthetic exports

`cuwe_reader.testing` builds a deterministic, synthetic export that fills every field of the format with plausible values. It uses no game data. The tests use it, and [`examples/minimal`](../examples/minimal/) writes it to disk:

```python
from cuwe_reader.testing import build_synthetic

synthetic = build_synthetic()  # files in memory; tests may edit them
synthetic.write("/tmp/x.cuwe.zip")  # or write(path, as_dir=True)
```

`write` computes the manifest file list, sizes, hashes and counts.

## Development

```sh
uv sync
uv run pytest -q
uv run ruff check .
uv run ruff format --check .
```

The tests create exports in temporary directories. They do not need the game.
