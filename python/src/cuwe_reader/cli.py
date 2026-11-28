"""Command line entry point: ``cuwe validate <path>`` and ``cuwe info <path>``."""

from __future__ import annotations

import argparse
import sys
import zipfile
from collections import Counter
from collections.abc import Sequence

import numpy as np

from .export import Export, open_export
from .validate import validate


def _cmd_validate(export: Export) -> int:
    report = validate(export)
    print(export.path)
    for key, value in report.summary.items():
        print(f"  {key}: {value}")
    for title, items in (("warnings", report.warnings), ("problems", report.problems)):
        if items:
            print(f"{title} ({len(items)}):")
            for item in items:
                print(f"  - {item}")
    print("OK" if report.ok else f"FAILED: {len(report.problems)} problems")
    return 0 if report.ok else 1


def _block_name(palette: dict, block: int) -> str:
    tiles = palette["tiles"]
    if block >= len(tiles):
        return "?"
    info = tiles[block].get("block_info") or {}
    return str(info.get("name", "?"))


def _cmd_info(export: Export, top: int) -> int:
    manifest, world = export.manifest, export.world
    exporter, game = manifest.get("exporter", {}), manifest.get("game", {})
    layer, size = world["layer"], world["size"]
    print(export.path)
    print(
        f"  format: {manifest.get('format')} v{manifest.get('schema_version')}, "
        f"{exporter.get('name')} {exporter.get('version')}, "
        f"game {game.get('version')} (Unity {game.get('unity')})"
    )
    print(f"  created: {manifest.get('created_utc')}")
    print(f"  layer: {layer['index']} {layer['title']} (override {layer.get('override')})")
    print(
        f"  size: {size['width']} x {size['height']} blocks, "
        f"{size['chunk_width']} x {size['chunk_height']} chunks of {size['chunk_size']}"
    )

    objects = list(export.objects())
    counts = {
        "objects": len(objects),
        "tilemaps": sum(1 for _ in export.tilemaps()),
        "placements": sum(1 for _ in export.placements()),
        "sprites": len(export.sprites),
        "materials": len(export.materials),
        "palette tiles": len(export.palette["tiles"]),
        "block damage": len(export.block_damage),
        "extra xforms": len(export.tile_xform_extra),
    }
    print("  counts: " + ", ".join(f"{k} {v}" for k, v in counts.items()))

    block_counts = np.bincount(export.blocks.ravel())
    print(f"  top block ids (of {np.count_nonzero(block_counts)} used):")
    for block in np.argsort(block_counts, kind="stable")[::-1][:top]:
        if block_counts[block]:
            name = _block_name(export.palette, int(block))
            print(f"    {int(block):5d} {name:<24} {int(block_counts[block])}")

    liquids = export.liquids["liquids"]
    fluid_counts = np.bincount(export.fluid.ravel(), minlength=len(liquids) + 1)
    print(f"  liquids (empty cells {int(fluid_counts[0])}):")
    for value in range(1, len(fluid_counts)):
        liquid = liquids[value - 1] if value - 1 < len(liquids) else {}
        print(f"    {value - 1:5d} {liquid.get('id', '?'):<24} {int(fluid_counts[value])}")

    categories = Counter(obj.get("category") for obj in objects)
    print("  object categories:")
    for category, count in categories.most_common():
        print(f"    {category!s:<29} {count}")

    warnings = manifest.get("warnings") or []
    if warnings:
        print(f"  exporter warnings ({len(warnings)}):")
        for warning in warnings:
            print(f"    - {warning}")
    return 0


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="cuwe", description="Inspect CUWE world exports.")
    sub = parser.add_subparsers(dest="command", required=True)
    p_validate = sub.add_parser("validate", help="check an export against the format")
    p_validate.add_argument("path", help=".cuwe.zip file or export directory")
    p_info = sub.add_parser("info", help="print a short description of an export")
    p_info.add_argument("path", help=".cuwe.zip file or export directory")
    p_info.add_argument("--top", type=int, default=10, help="number of block ids to list")
    args = parser.parse_args(argv)

    try:
        export = open_export(args.path)
    except (OSError, zipfile.BadZipFile) as exc:
        print(f"cuwe: cannot open {args.path}: {exc}", file=sys.stderr)
        return 2
    with export:
        if args.command == "validate":
            return _cmd_validate(export)
        try:
            return _cmd_info(export, args.top)
        except (OSError, ValueError, KeyError, TypeError) as exc:
            print(f"cuwe: cannot read {args.path}: {exc!r}; try 'cuwe validate'", file=sys.stderr)
            return 2


if __name__ == "__main__":
    sys.exit(main())
