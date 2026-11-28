# Minimal example

Created: 2026-11-28.

This example writes a synthetic CUWE export, validates it and renders a preview image. It needs no game files. Run the commands from this directory; `uv` uses the reader project in [`../../python`](../../python/).

## 1. Generate

```sh
uv run --project ../../python python make_synthetic.py /tmp/synthetic.cuwe.zip
uv run --project ../../python python make_synthetic.py /tmp/synthetic.cuwe --dir
```

Without a path, the script writes `20261128T120000Z-L2-Hollows.cuwe.zip` (or the same name without `.zip` for `--dir`) into the current directory. `--dir` writes a plain directory, like the mod does with `PackZip = false`. A directory target must be empty or not exist.

The export follows [`docs/format.md`](../../docs/format.md) and is deterministic, so it can serve as a reference fixture, for example for a web frontend. It contains:

- 2 x 2 chunks of 64 blocks (128 x 128 blocks) with dirt, stone, crystal ore, a brick room and a metal platform. Sprites are 8 x 8 pixels, drawn with Pillow.
- Water and acid in two caves, with liquid swatches.
- Varied `tile_xform` codes, and two tiles with a bit 7 matrix in `tile_xform_extra.jsonl`.
- A `ChunkBack` background for each chunk (category `terrain`). Two chunks use `natural` and two use `forced` randomisation.
- Objects: a crate with a `SpriteRenderer`, a container and an inactive bandage inside; an inactive lantern; the player with two child sprites (one flipped and rotated); the chip; camera, line of sight, radiation line, UI text, dust particles and scene managers. Field dumps show every documented form, including non-finite floats, a missing script and a failed component.
- One structure background tilemap in `tilemaps.jsonl`, three placements, materials, `skipped.json` and `overlays/fungal_rain.png`.
- Sprites named by the SHA-1 of the PNG bytes. Two keys share one PNG; one sprite has no PNG; one is trimmed with a fractional `texture_rect`; one is tightly packed (`texture_rect` is null).

## 2. Validate

```sh
uv run --project ../../python cuwe validate /tmp/synthetic.cuwe.zip
uv run --project ../../python cuwe validate /tmp/synthetic.cuwe
uv run --project ../../python cuwe info /tmp/synthetic.cuwe.zip
```

`validate` prints a summary and `OK`, or the list of problems with exit code 1. The rules are in the [reader README](../../python/README.md#validation-rules).

## 3. Preview

```sh
uv run --project ../../python python preview.py /tmp/synthetic.cuwe.zip /tmp/preview.png
uv run --project ../../python python preview.py /tmp/synthetic.cuwe /tmp/preview-small.png --scale 2
```

`--scale` sets the pixels per block (default 8). The renderer draws, in this order:

1. Chunk backgrounds from `chunks.json`, tinted, in their draw mode (`Tiled` repeats the sprite).
2. Liquids, one rectangle per filled cell in the average colour of the swatch. Surface cells use the height and offset of `surface_rule`.
3. Blocks with their tile sprites, rotated and mirrored by `tile_xform` (and `tile_xform_extra.jsonl` for bit 7).
4. `SpriteRenderer` components of active objects in the `world`, `player` and `scene` categories, sorted by sorting layer value, then order. Position, pivot, pixels per unit, rotation, scale, flip and colour tint apply.

The y axis points up in the world, so the image is flipped when it is written.

This is a demonstration, not the full renderer. It ignores lights, materials, non-world tilemaps, line renderers and particles. For a 1024 x 1024 block world, use `--scale 1` or `--scale 2`: the canvas holds float pixels, and the block loop runs in Python.
