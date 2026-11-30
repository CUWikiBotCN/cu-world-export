import json
import zipfile

import numpy as np
import pytest
from PIL import Image

from cuwe_reader import as_float, open_export
from cuwe_reader.testing import HEIGHT, WIDTH, build_synthetic


@pytest.mark.parametrize("kind", ["zip", "dir"])
def test_open_both_forms(kind, export_zip, export_dir):
    path = export_zip if kind == "zip" else export_dir
    with open_export(path) as export:
        assert export.manifest["format"] == "cuwe"
        assert export.manifest["config"]["pack_zip"] is (kind == "zip")
        assert export.world["size"]["width"] == WIDTH
        for grid, dtype in (
            (export.blocks, np.uint16),
            (export.fluid, np.uint8),
            (export.tile_xform, np.uint8),
        ):
            assert grid.shape == (WIDTH, HEIGHT)
            assert grid.dtype == dtype
            assert not grid.flags.writeable
        assert len(export.tile_xform_extra) == 2
        assert len(export.chunks["chunks"]) == 4
        assert export.palette["tiles"][0]["asset"] is None
        assert [liquid["id"] for liquid in export.liquids["liquids"]] == ["water", "acid"]
        assert export.materials
        assert export.block_damage[0]["damage"] > 0
        assert export.skipped["error_count"] == len(export.skipped["errors"])
        objects = list(export.objects())
        assert len(export.objects_by_id()) == len(objects)
        assert len(list(export.tilemaps())) == 1
        assert [p["seq"] for p in export.placements()] == [0, 1, 2]
        assert json.loads(export.read_bytes("world.json"))["layer"]["index"] == 2


def test_mods(tmp_path, synthetic):
    with open_export(synthetic.write(tmp_path / "with.cuwe.zip")) as export:
        assert export.mods["cucorelib"]["structures"] == ["examplehut"]
    del synthetic.files["mods.json"]
    with open_export(synthetic.write(tmp_path / "without.cuwe.zip")) as export:
        assert export.mods == {}


def test_multiplayer(tmp_path, synthetic):
    with open_export(synthetic.write(tmp_path / "single.cuwe.zip")) as export:
        assert export.multiplayer is None
    world = json.loads(synthetic.files["world.json"])
    world["multiplayer"] = {"role": "host", "players": [{"index": 1, "name": "Player 1"}]}
    synthetic.files["world.json"] = json.dumps(world).encode()
    with open_export(synthetic.write(tmp_path / "host.cuwe.zip")) as export:
        assert export.multiplayer["players"][0]["index"] == 1
        assert export.sync is None
    synthetic.files["sync.json"] = json.dumps({"role": "client", "grid": [32, 32]}).encode()
    with open_export(synthetic.write(tmp_path / "client.cuwe.zip")) as export:
        assert export.sync["role"] == "client"


def test_zip_and_dir_agree(export_zip, export_dir):
    with open_export(export_zip) as z, open_export(export_dir) as d:
        np.testing.assert_array_equal(z.blocks, d.blocks)
        np.testing.assert_array_equal(z.fluid, d.fluid)
        assert list(z.objects()) == list(d.objects())
        assert sorted(z.names()) == sorted(d.names())


def test_grid_index_order(export_dir):
    with open_export(export_dir) as export:
        raw = np.frombuffer(export.read_bytes("blocks.u16le.bin"), "<u2")
        x, y = 70, 75  # inside the brick room wall column
        assert export.blocks[x, y] == raw[x * HEIGHT + y]
        assert export.blocks[70, 70] == 4  # room corner is brick


def test_sprites(export_zip):
    with open_export(export_zip) as export:
        for key, info in export.sprites.items():
            image = export.sprite_image(key)
            if info["png"] is None:
                assert image is None
            else:
                assert isinstance(image, Image.Image)
                assert image.size == tuple(info["png_rect"][2:])
        assert export.sprite_image(None) is None
        assert export.sprite_image("no such key") is None
        pngs = [info["png"] for info in export.sprites.values() if info["png"]]
        assert len(pngs) > len(set(pngs)), "fixture should share one PNG between keys"


def test_zip_with_top_level_folder(tmp_path, synthetic):
    flat = synthetic.write(tmp_path / "flat.cuwe.zip")
    nested = tmp_path / "nested.cuwe.zip"
    with zipfile.ZipFile(flat) as src, zipfile.ZipFile(nested, "w") as dst:
        for name in src.namelist():
            dst.writestr(f"export/{name}", src.read(name))
    with open_export(nested) as export:
        assert export.world["layer"]["title"] == "Hollows"
        assert "manifest.json" in export.names()


def test_unsafe_paths_rejected(export_dir):
    with open_export(export_dir) as export:
        for bad in ("../secret", "/etc/passwd", "a//b", "a\\b", "C:/x", ""):
            with pytest.raises(ValueError):
                export.read_bytes(bad)
        with pytest.raises(FileNotFoundError):
            export.read_bytes("nope.json")


def test_missing_path():
    with pytest.raises(FileNotFoundError):
        open_export("/nonexistent/export.cuwe.zip")


def test_non_finite_floats(tmp_path, synthetic):
    with open_export(synthetic.write(tmp_path / "a.cuwe.zip")) as export:
        fields = export.world["fields"]["WorldGeneration"]
        assert as_float(fields["nearestExitDistance"]) == float("inf")
        assert as_float(fields["lastEarthquakeTime"]) == float("-inf")
    assert np.isnan(as_float("NaN"))
    assert as_float(2) == 2.0
    with pytest.raises(ValueError):
        as_float("nan")

    synthetic.files["world.json"] = synthetic.files["world.json"].replace(
        b'"Infinity"', b"Infinity"
    )
    with open_export(synthetic.write(tmp_path / "b.cuwe.zip")) as export, pytest.raises(ValueError):
        _ = export.world


def test_deterministic():
    first, second = build_synthetic(), build_synthetic()
    assert first.files == second.files
    assert first.manifest_entries() == second.manifest_entries()
