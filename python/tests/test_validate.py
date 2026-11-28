import json

import numpy as np
import pytest

from cuwe_reader import open_export, validate
from cuwe_reader.testing import HEIGHT, WIDTH
from cuwe_reader.validate import count_entries


def problems(path) -> list[str]:
    return validate(path).problems


def assert_problem(path, *fragments):
    found = problems(path)
    assert any(all(f in p for f in fragments) for p in found), found


@pytest.mark.parametrize("kind", ["zip", "dir"])
def test_good_export_passes(kind, export_zip, export_dir):
    path = export_zip if kind == "zip" else export_dir
    with open_export(path) as export:
        report = validate(export)
    assert report.ok, report.problems
    assert report.warnings == []
    summary = report.summary
    assert (summary["width"], summary["height"]) == (WIDTH, HEIGHT)
    assert summary["objects"] > 20
    assert summary["tilemaps"] == 1
    assert summary["placements"] == 3
    assert summary["liquids"] == 2
    assert summary["fluid_cells"] > 0
    assert summary["xform_extra"] == 2
    assert summary["sprite_pngs"] < summary["sprites"]


def test_hash_mismatch(export_dir):
    target = export_dir / "tile_xform.u8.bin"
    data = bytearray(target.read_bytes())
    data[0] ^= 0x01
    target.write_bytes(bytes(data))
    assert_problem(export_dir, "tile_xform.u8.bin", "sha256")
    assert not any("size is" in p for p in problems(export_dir))


def test_size_mismatch(export_dir):
    target = export_dir / "skipped.json"
    target.write_bytes(target.read_bytes() + b"\n")
    assert_problem(export_dir, "skipped.json", "size is")


def test_missing_file(export_dir):
    (export_dir / "overlays" / "block_damage.json").unlink()
    assert_problem(export_dir, "overlays/block_damage.json", "missing")


def test_missing_manifest(export_dir):
    (export_dir / "manifest.json").unlink()
    assert_problem(export_dir, "manifest.json")


def test_unlisted_file(export_dir):
    (export_dir / "notes.txt").write_text("hello")
    assert_problem(export_dir, "notes.txt", "not listed")


def test_wrong_grid_size(tmp_path, synthetic):
    synthetic.files["blocks.u16le.bin"] = synthetic.files["blocks.u16le.bin"][:-2]
    path = synthetic.write(tmp_path / "x.cuwe.zip")
    assert_problem(path, "blocks.u16le.bin", "grid size")
    assert_problem(path, "blocks.u16le.bin", "count")


def test_fluid_out_of_range(tmp_path, synthetic):
    fluid = np.frombuffer(synthetic.files["fluid.u8.bin"], np.uint8).reshape(WIDTH, HEIGHT).copy()
    fluid[5, 6] = 3  # two liquids, so the maximum is 2
    synthetic.files["fluid.u8.bin"] = fluid.tobytes()
    assert_problem(synthetic.write(tmp_path / "x.cuwe.zip"), "fluid.u8.bin", "(5, 6)")


def test_block_out_of_range(tmp_path, synthetic):
    blocks = np.frombuffer(synthetic.files["blocks.u16le.bin"], "<u2").reshape(WIDTH, HEIGHT).copy()
    blocks[7, 8] = 99
    synthetic.files["blocks.u16le.bin"] = blocks.astype("<u2").tobytes()
    assert_problem(synthetic.write(tmp_path / "x.cuwe.zip"), "blocks.u16le.bin", "(7, 8)")


def test_xform_flag_without_extra(tmp_path, synthetic):
    xform = np.frombuffer(synthetic.files["tile_xform.u8.bin"], np.uint8).reshape(WIDTH, HEIGHT)
    xform = xform.copy()
    xform[1, 2] = 0x80
    synthetic.files["tile_xform.u8.bin"] = xform.tobytes()
    assert_problem(synthetic.write(tmp_path / "x.cuwe.zip"), "bit 7", "(1, 2)")


def test_unresolved_parent(tmp_path, synthetic):
    lines = synthetic.files["objects.jsonl"].decode().splitlines()
    record = json.loads(lines[-1])
    record["parent"] = 999999
    lines[-1] = json.dumps(record)
    synthetic.files["objects.jsonl"] = ("\n".join(lines) + "\n").encode()
    assert_problem(synthetic.write(tmp_path / "x.cuwe.zip"), "parent 999999")


def test_count_mismatch(tmp_path, synthetic):
    synthetic.counts["objects.jsonl"] += 1
    assert_problem(synthetic.write(tmp_path / "x.cuwe.zip"), "objects.jsonl", "count")


def test_header(tmp_path, synthetic):
    synthetic.manifest["format"] = "other"
    synthetic.manifest["schema_version"] = 2
    path = synthetic.write(tmp_path / "x.cuwe.zip")
    assert_problem(path, "format")
    assert_problem(path, "schema_version 2")


def test_sprite_png_missing(export_dir):
    sprites = json.loads((export_dir / "sprites.json").read_text())
    png = next(info["png"] for info in sprites.values() if info["png"])
    (export_dir / png).unlink()
    assert_problem(export_dir, png, "missing")


def test_sprite_png_rect(tmp_path, synthetic):
    sprites = json.loads(synthetic.files["sprites.json"])
    key = next(k for k, info in sprites.items() if info["png"])
    sprites[key]["png_rect"][2] += 1
    synthetic.files["sprites.json"] = json.dumps(sprites).encode()
    assert_problem(synthetic.write(tmp_path / "x.cuwe.zip"), key, "png_rect")


def test_count_rules():
    assert count_entries("blocks.u16le.bin", bytes(8)) == 4
    assert count_entries("fluid.u8.bin", bytes(8)) == 8
    assert count_entries("objects.jsonl", b'{"a":1}\n\n{"a":2}\n') == 2
    assert count_entries("tilemaps.jsonl", b"") == 0
    assert count_entries("overlays/block_damage.json", b"[{}, {}]") == 2
    assert count_entries("chunks.json", b'{"chunk_width": 1, "chunks": [{}, {}, {}]}') == 3
    assert count_entries("palette.json", b'{"tiles": [{}], "tile_assets": {"1": {}}}') == 1
    assert count_entries("liquids.json", b'{"liquids": [{}, {}], "surface_rule": {}}') == 2
    assert count_entries("sprites.json", b'{"1": {}, "2": {}}') == 2
    assert count_entries("world.json", b'{"layer": {}}') is None
    assert count_entries("sprites/abc.png", b"") is None
