"""Check an export against docs/format.md (schema version 1)."""

from __future__ import annotations

import hashlib
import io
import re
import zipfile
from collections.abc import Callable
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, TypeVar

import numpy as np
from PIL import Image

from .export import MANIFEST, Export, check_relpath, loads, open_export
from .geometry import XFORM_EXTRA, XFORM_RESERVED

SUPPORTED_SCHEMA_VERSIONS = frozenset({1})

REQUIRED_FILES = (
    "manifest.json",
    "world.json",
    "blocks.u16le.bin",
    "fluid.u8.bin",
    "tile_xform.u8.bin",
    "tile_xform_extra.jsonl",
    "chunks.json",
    "palette.json",
    "liquids.json",
    "materials.json",
    "objects.jsonl",
    "tilemaps.jsonl",
    "placements.jsonl",
    "overlays/block_damage.json",
    "sprites.json",
    "skipped.json",
)

GRIDS = {"blocks.u16le.bin": 2, "fluid.u8.bin": 1, "tile_xform.u8.bin": 1}

# JSON files whose count is the length of one top-level list.
COUNT_MAIN_LIST = {"chunks.json": "chunks", "palette.json": "tiles", "liquids.json": "liquids"}
# JSON files whose count is the number of top-level keys.
COUNT_KEYED_TABLE = frozenset({"sprites.json", "materials.json", "mods.json"})

SUMMARY_KEYS = (
    "layer",
    "layer_title",
    "width",
    "height",
    "files",
    "palette_tiles",
    "solid_cells",
    "liquids",
    "fluid_cells",
    "xform_extra",
    "objects",
    "tilemaps",
    "placements",
    "sprites",
    "sprite_pngs",
    "materials",
    "exporter_warnings",
)

_GRID_DTYPE = re.compile(r"\.([uif])(8|16|32|64)(le|be)?\.bin$")

# Errors that a malformed export can raise while a check reads it.
# PIL.UnidentifiedImageError is an OSError.
_READ_ERRORS = (OSError, ValueError, KeyError, TypeError, IndexError, zipfile.BadZipFile)

T = TypeVar("T")


@dataclass
class Report:
    problems: list[str] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)
    summary: dict[str, Any] = field(default_factory=dict)

    @property
    def ok(self) -> bool:
        return not self.problems


def count_entries(path: str, data: bytes) -> int | None:
    """Count that ``manifest.json`` should give for a file, or None when no rule applies.

    - ``*.bin`` grids: cells (bytes divided by the item size from the name).
    - ``*.jsonl``: non-empty lines.
    - ``*.json`` with a top-level array: its length.
    - ``chunks.json``, ``palette.json``, ``liquids.json``: length of ``chunks``,
      ``tiles`` and ``liquids``.
    - ``sprites.json``, ``materials.json``: number of keys.
    """
    if path.endswith(".bin"):
        match = _GRID_DTYPE.search(path)
        if match is None:
            return None
        return len(data) // (int(match.group(2)) // 8)
    if path.endswith(".jsonl"):
        return sum(1 for line in data.decode("utf-8").splitlines() if line.strip())
    if path.endswith(".json"):
        value = loads(data)
        if isinstance(value, list):
            return len(value)
        if path in COUNT_MAIN_LIST:
            return len(value[COUNT_MAIN_LIST[path]])
        if path in COUNT_KEYED_TABLE:
            return len(value)
    return None


def _guard(report: Report, label: str, check: Callable[[], T]) -> T | None:
    try:
        return check()
    except _READ_ERRORS as exc:
        report.problems.append(f"{label}: cannot read ({type(exc).__name__}: {exc})")
        return None


def _first_cell(mask: np.ndarray) -> str:
    x, y = np.argwhere(mask)[0]
    return f"({x}, {y})"


def _check_header(manifest: dict[str, Any], report: Report) -> None:
    if manifest.get("format") != "cuwe":
        report.problems.append(f"manifest.json: format is {manifest.get('format')!r}, not 'cuwe'")
    version = manifest.get("schema_version")
    if version not in SUPPORTED_SCHEMA_VERSIONS:
        report.problems.append(f"manifest.json: unsupported schema_version {version!r}")
    report.summary["exporter_warnings"] = len(manifest.get("warnings") or [])


def _check_files(export: Export, manifest: dict[str, Any], report: Report) -> None:
    entries = manifest.get("files")
    if not isinstance(entries, list):
        report.problems.append("manifest.json: 'files' is not a list")
        entries = []
    listed: set[str] = set()
    missing: set[str] = set()
    for entry in entries:
        path = entry.get("path") if isinstance(entry, dict) else None
        if not isinstance(path, str):
            report.problems.append(f"manifest.json: file entry without path: {entry!r}")
            continue
        try:
            check_relpath(path)
        except ValueError as exc:
            report.problems.append(f"manifest.json: {exc}")
            continue
        if path in listed:
            report.problems.append(f"{path}: listed more than once")
            continue
        listed.add(path)
        if path == MANIFEST:
            report.problems.append("manifest.json: lists itself")
            continue
        if not export.exists(path):
            report.problems.append(f"{path}: listed in manifest but missing")
            missing.add(path)
            continue
        data = export.read_bytes(path)
        if entry.get("bytes") != len(data):
            report.problems.append(
                f"{path}: size is {len(data)} bytes, manifest says {entry.get('bytes')}"
            )
        sha256 = hashlib.sha256(data).hexdigest()
        if str(entry.get("sha256", "")).lower() != sha256:
            report.problems.append(f"{path}: sha256 does not match manifest")
        if "count" not in entry:
            continue
        try:
            actual = count_entries(path, data)
        except _READ_ERRORS as exc:
            report.problems.append(f"{path}: cannot count entries ({type(exc).__name__}: {exc})")
            continue
        if actual is None:
            report.warnings.append(f"{path}: manifest gives a count, but no count rule applies")
        elif actual != entry["count"]:
            report.problems.append(f"{path}: count is {actual}, manifest says {entry['count']}")
    for path in REQUIRED_FILES:
        if path not in missing and not export.exists(path):
            report.problems.append(f"{path}: required file missing")
    for name in export.names():
        if name != MANIFEST and name not in listed:
            report.problems.append(f"{name}: present but not listed in manifest")
    report.summary["files"] = len(entries)


def _check_grids(export: Export, report: Report) -> None:
    size = export.world["size"]
    width, height = int(size["width"]), int(size["height"])
    report.summary["width"], report.summary["height"] = width, height
    layer = export.world.get("layer") or {}
    report.summary["layer"] = layer.get("index")
    report.summary["layer_title"] = layer.get("title")
    for axis, chunks in (("width", "chunk_width"), ("height", "chunk_height")):
        if size[chunks] * size["chunk_size"] != size[axis]:
            report.problems.append(f"world.json: size.{axis} {size[axis]} != {chunks} * chunk_size")
    good: set[str] = set()
    for path, itemsize in GRIDS.items():
        if not export.exists(path):
            continue
        actual = len(export.read_bytes(path))
        expected = width * height * itemsize
        if actual == expected:
            good.add(path)
        else:
            report.problems.append(
                f"{path}: grid size is {actual} bytes, expected {expected} "
                f"({width} x {height} x {itemsize})"
            )
    if "blocks.u16le.bin" in good and export.exists("palette.json"):
        _guard(report, "blocks.u16le.bin", lambda: _check_blocks(export, report))
    if "fluid.u8.bin" in good and export.exists("liquids.json"):
        _guard(report, "fluid.u8.bin", lambda: _check_fluid(export, report))
    if "tile_xform.u8.bin" in good and export.exists("tile_xform_extra.jsonl"):
        _guard(report, "tile_xform.u8.bin", lambda: _check_xform(export, report))


def _check_blocks(export: Export, report: Report) -> None:
    tiles = export.palette["tiles"]
    for i, tile in enumerate(tiles):
        if tile.get("index") != i:
            report.problems.append(f"palette.json: tiles[{i}] has index {tile.get('index')!r}")
    blocks = export.blocks
    bad = blocks >= len(tiles)
    if bad.any():
        report.problems.append(
            f"blocks.u16le.bin: {int(bad.sum())} cells >= {len(tiles)} palette tiles, "
            f"first at {_first_cell(bad)}"
        )
    report.summary["palette_tiles"] = len(tiles)
    report.summary["solid_cells"] = int(np.count_nonzero(blocks))


def _check_fluid(export: Export, report: Report) -> None:
    liquids = export.liquids["liquids"]
    for i, liquid in enumerate(liquids):
        if liquid.get("type") != i:
            report.problems.append(f"liquids.json: liquids[{i}] has type {liquid.get('type')!r}")
        swatch = liquid.get("swatch")
        if swatch and not export.exists(swatch):
            report.problems.append(f"liquids.json: swatch {swatch} missing")
    fluid = export.fluid
    bad = fluid > len(liquids)
    if bad.any():
        report.problems.append(
            f"fluid.u8.bin: {int(bad.sum())} cells above {len(liquids)} (number of liquids), "
            f"first at {_first_cell(bad)}"
        )
    report.summary["liquids"] = len(liquids)
    report.summary["fluid_cells"] = int(np.count_nonzero(fluid))


def _check_xform(export: Export, report: Report) -> None:
    xform = export.tile_xform
    reserved = (xform & XFORM_RESERVED) != 0
    if reserved.any():
        report.warnings.append(
            f"tile_xform.u8.bin: reserved bits 3-6 set in {int(reserved.sum())} cells, "
            f"first at {_first_cell(reserved)}"
        )
    flagged = {(int(x), int(y)) for x, y in np.argwhere(xform & XFORM_EXTRA)}
    extra: set[tuple[int, int]] = set()
    for record in export.tile_xform_extra:
        cell = (record["x"], record["y"])
        extra.add(cell)
        if len(record["m"]) != 16:
            report.problems.append(
                f"tile_xform_extra.jsonl: {cell} matrix has {len(record['m'])} values"
            )
    for cell in sorted(flagged - extra)[:5]:
        report.problems.append(f"tile_xform.u8.bin: bit 7 set at {cell} but no extra matrix")
    for cell in sorted(extra - flagged)[:5]:
        report.problems.append(f"tile_xform_extra.jsonl: {cell} has no bit 7 in tile_xform.u8.bin")
    report.summary["xform_extra"] = len(extra)


def _check_chunks(export: Export, report: Report) -> None:
    size = export.world["size"]
    chunks = export.chunks
    if (chunks["chunk_width"], chunks["chunk_height"]) != (
        size["chunk_width"],
        size["chunk_height"],
    ):
        report.problems.append("chunks.json: chunk_width/chunk_height differ from world.json size")
    expected = size["chunk_width"] * size["chunk_height"]
    if len(chunks["chunks"]) != expected:
        report.problems.append(f"chunks.json: {len(chunks['chunks'])} chunks, expected {expected}")


def _check_sprites(export: Export, report: Report) -> None:
    sprites = export.sprites
    sizes: dict[str, tuple[int, int] | None] = {}
    for key, info in sprites.items():
        png = info.get("png")
        if not png:
            continue
        if png not in sizes:
            sizes[png] = None
            if not export.exists(png):
                report.problems.append(f"sprites.json: {key!r} png {png} missing")
                continue
            data = export.read_bytes(png)
            if png.rsplit("/", 1)[-1] != hashlib.sha1(data).hexdigest() + ".png":
                report.problems.append(f"{png}: file name is not the SHA-1 of its bytes")
            with Image.open(io.BytesIO(data)) as image:
                sizes[png] = image.size
        png_rect = info.get("png_rect")
        if sizes[png] is not None and (png_rect is None or sizes[png] != tuple(png_rect[2:])):
            report.problems.append(
                f"sprites.json: {key!r} png is {sizes[png]} pixels, png_rect is {png_rect}"
            )
    report.summary["sprites"] = len(sprites)
    report.summary["sprite_pngs"] = len(sizes)


def _check_objects(export: Export, report: Report) -> None:
    ids: set[int] = set()
    refs: list[tuple[int, str, int]] = []
    for obj in export.objects():
        if obj["id"] in ids:
            report.problems.append(f"objects.jsonl: duplicate id {obj['id']}")
        ids.add(obj["id"])
        for key in ("parent", "in_container"):
            if obj.get(key) is not None:
                refs.append((obj["id"], key, obj[key]))
    unresolved = [(oid, key, ref) for oid, key, ref in refs if ref not in ids]
    for oid, key, ref in unresolved[:10]:
        report.problems.append(f"objects.jsonl: object {oid} {key} {ref} does not exist")
    if len(unresolved) > 10:
        report.problems.append(f"objects.jsonl: {len(unresolved) - 10} more unresolved references")
    report.summary["objects"] = len(ids)


def _count_lines(export: Export, path: str) -> int:
    return sum(1 for _ in export.read_jsonl(path))


def validate(export: Export | str | Path) -> Report:
    """Check an export (or a path to one) and return a report of problems and counts."""
    if not isinstance(export, Export):
        with open_export(export) as opened:
            return validate(opened)
    report = Report()
    manifest = _guard(report, MANIFEST, lambda: export.manifest)
    if not isinstance(manifest, dict):
        if manifest is not None:
            report.problems.append("manifest.json: not a JSON object")
        return report
    _check_header(manifest, report)
    _check_files(export, manifest, report)

    # Missing files are already reported above; skip the checks that need them.
    def run(paths: tuple[str, ...], label: str, check: Callable[[], Any]) -> Any:
        if all(export.exists(path) for path in paths):
            return _guard(report, label, check)
        return None

    run(("world.json",), "world.json size", lambda: _check_grids(export, report))
    run(("world.json", "chunks.json"), "chunks.json", lambda: _check_chunks(export, report))
    run(("sprites.json",), "sprites.json", lambda: _check_sprites(export, report))
    run(("objects.jsonl",), "objects.jsonl", lambda: _check_objects(export, report))
    for path, key in (("tilemaps.jsonl", "tilemaps"), ("placements.jsonl", "placements")):
        count = run((path,), path, lambda path=path: _count_lines(export, path))
        if count is not None:
            report.summary[key] = count
    materials = run(("materials.json",), "materials.json", lambda: export.materials)
    if materials is not None:
        report.summary["materials"] = len(materials)
    report.summary = {k: report.summary[k] for k in SUMMARY_KEYS if k in report.summary}
    return report
