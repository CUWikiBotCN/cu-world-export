"""Synthetic CUWE exports for tests, examples and frontend fixtures.

All content is drawn here; no game data is used. The output follows
docs/format.md (schema version 1) and fills every documented field with a
plausible value. The output is deterministic.
"""

from __future__ import annotations

import copy
import hashlib
import io
import json
import math
import re
import zipfile
from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import numpy as np
from PIL import Image, ImageDraw

from .geometry import XFORM_EXTRA, XFORM_MIRROR, block_to_world, world_to_block

CHUNK_SIZE = 64
CHUNK_WIDTH = CHUNK_HEIGHT = 2
WIDTH, HEIGHT = CHUNK_WIDTH * CHUNK_SIZE, CHUNK_HEIGHT * CHUNK_SIZE
HALF_WIDTH, HALF_HEIGHT = WIDTH // 2, HEIGHT // 2
PPU = 8.0
LAYER = 2
BIOME_TITLES = ["Surface", "Shallows", "Hollows", "Depths"]
DEFAULT_NAME = f"20261128T120000Z-L{LAYER}-{BIOME_TITLES[LAYER]}.cuwe.zip"
SIZE = {
    "width": WIDTH,
    "height": HEIGHT,
    "chunk_width": CHUNK_WIDTH,
    "chunk_height": CHUNK_HEIGHT,
    "chunk_size": CHUNK_SIZE,
    "half_width": HALF_WIDTH,
    "half_height": HALF_HEIGHT,
}
_WORLD = {"size": SIZE}
_SEED = 20261128
_ZIP_TIME = (2026, 11, 28, 12, 0, 0)

WHITE = [1.0, 1.0, 1.0, 1.0]
SORTING_LAYERS = [
    {"id": -1288343125, "name": "Background", "value": -1},
    {"id": 0, "name": "Default", "value": 0},
    {"id": 1512398455, "name": "Liquid", "value": 1},
    {"id": 1925346071, "name": "Objects", "value": 2},
    {"id": 297218357, "name": "Player", "value": 3},
    {"id": 869183647, "name": "Foreground", "value": 4},
    {"id": 1634577543, "name": "UI", "value": 5},
]

# Block palette: (name, health, noVariation, solid)
BLOCKS = [
    ("air", 0.0, True, False),
    ("dirt", 1.0, False, True),
    ("stone", 3.0, False, True),
    ("crystal", 5.0, False, True),
    ("brick", 4.0, True, True),
    ("metal", 8.0, True, True),
]
AIR, DIRT, STONE, CRYSTAL, BRICK, METAL = range(len(BLOCKS))
LIQUIDS = [("water", [0.25, 0.5, 0.95, 0.8]), ("acid", [0.45, 0.9, 0.2, 0.85])]

CAVES = [(30, 60, 14, 7), (90, 40, 18, 8), (64, 20, 10, 5)]  # centre x, y, radius x, y
ROOM = (70, 70, 17, 11)  # x, y, width, height of the brick room, in blocks
PLAYER_X, CHIP_X, CRATE_X = 20, 26, 79  # block columns
# (cx, cy): randomize, renderer enabled, tile mismatches
CHUNK_STATE = {
    (0, 0): ("computed", False, 0),
    (0, 1): ("natural", True, 0),
    (1, 0): ("computed", False, 0),
    (1, 1): ("natural", False, 2),
}


def _matrix16(a: float, b: float, c: float, d: float) -> list[float]:
    """Column-major 4x4 matrix with the 2x2 linear part [[a, b], [c, d]]."""
    return [a, c, 0.0, 0.0, b, d, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0]


IDENTITY16 = _matrix16(1.0, 0.0, 0.0, 1.0)
_COS30, _SIN30 = math.cos(math.pi / 6), math.sin(math.pi / 6)
# World tiles whose matrix is not a pure quarter turn or mirror (bit 7).
EXTRA_XFORM_CELLS = {
    (10, 10): _matrix16(_COS30, -_SIN30, _SIN30, _COS30),
    (12, 10): _matrix16(0.5, 0.0, 0.0, 1.0),
}

FOOTSTEP_ERROR = "TypeLoadException: Could not load type 'FMOD.Studio.EventInstance'"
BODY_ERROR = "InvalidOperationException: Sequence contains no elements"

MODS = {
    "cucorelib": {
        "version": "1.2",
        "tiles": [],
        "liquid_tiles": [],
        "buildings": [{"id": "examplecrate", "owner": "example.mod"}],
        "structures": ["examplehut"],
        "lookups_missing": [],
    }
}

MANIFEST = {
    "format": "cuwe",
    "schema_version": 1,
    "exporter": {"name": "CuWorldExport", "version": "0.1.0"},
    "game": {"product": "Casualties Unknown", "version": "1.0.2", "unity": "2022.3.62f3"},
    "plugins": [
        {"guid": "cuwe.worldexport", "name": "CuWorldExport", "version": "0.1.0"},
        {"guid": "com.example.synthetic", "name": "SyntheticFixture", "version": "1.0.0"},
    ],
    "config": {
        "force_tile_randomize": True,
        "include_sprites": True,
        "pack_zip": True,
        "max_field_depth": 3,
        "max_collection_length": 64,
    },
    "created_utc": "2026-11-28T12:00:00Z",
    "duration_ms": 1234,
    "placements_complete": True,
    "warnings": ["chunk (1, 1): 2 tilemap cells differ from the palette"],
}


@dataclass
class SyntheticExport:
    """Export content in memory. Tests may edit the fields before ``write``.

    ``manifest`` holds every manifest key except ``files``; ``write`` adds the
    file list with sizes, hashes and the counts in ``counts``.
    """

    files: dict[str, bytes]
    counts: dict[str, int]
    manifest: dict[str, Any]

    def manifest_entries(self) -> list[dict[str, Any]]:
        entries = []
        for path in sorted(self.files):
            data = self.files[path]
            entry: dict[str, Any] = {
                "path": path,
                "bytes": len(data),
                "sha256": hashlib.sha256(data).hexdigest(),
            }
            if path in self.counts:
                entry["count"] = self.counts[path]
            entries.append(entry)
        return entries

    def write(self, out: str | Path, *, as_dir: bool = False) -> Path:
        """Write a ``.cuwe.zip`` file, or a directory when ``as_dir`` is true."""
        out = Path(out)
        manifest = copy.deepcopy(self.manifest)
        manifest["config"]["pack_zip"] = not as_dir
        manifest["files"] = self.manifest_entries()
        files = {"manifest.json": _json_bytes(manifest), **self.files}
        if as_dir:
            if out.exists() and any(out.iterdir()):
                raise FileExistsError(f"{out} exists and is not empty")
            for path, data in files.items():
                target = out / path
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(data)
        else:
            out.parent.mkdir(parents=True, exist_ok=True)
            with zipfile.ZipFile(out, "w") as archive:
                for path, data in files.items():
                    info = zipfile.ZipInfo(path, date_time=_ZIP_TIME)
                    info.compress_type = zipfile.ZIP_DEFLATED
                    archive.writestr(info, data)
        return out


def make_synthetic(out: str | Path, *, as_dir: bool = False) -> Path:
    """Build the synthetic export and write it to ``out``."""
    return build_synthetic().write(out, as_dir=as_dir)


# Serialisation


def _json_bytes(value: Any) -> bytes:
    return (json.dumps(value, indent=2, ensure_ascii=False, allow_nan=False) + "\n").encode()


def _jsonl_bytes(records: Iterable[dict[str, Any]]) -> bytes:
    dump = json.JSONEncoder(ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode
    return "".join(dump(record) + "\n" for record in records).encode()


def _png_bytes(image: Image.Image) -> bytes:
    buffer = io.BytesIO()
    image.save(buffer, format="PNG")
    return buffer.getvalue()


def _r(value: float) -> float:
    return round(float(value), 6)


# Procedural sprites (y down, as in PNG files)


def _canvas(w: int, h: int, fill=(0, 0, 0, 0)) -> tuple[Image.Image, ImageDraw.ImageDraw]:
    image = Image.new("RGBA", (w, h), fill)
    return image, ImageDraw.Draw(image)


def _draw_dirt() -> Image.Image:
    image, d = _canvas(8, 8, (122, 86, 58, 255))
    d.line([(0, 0), (7, 0)], fill=(152, 114, 80, 255))
    d.point([(1, 2), (5, 1), (3, 4), (6, 5), (1, 6), (4, 7)], fill=(88, 60, 40, 255))
    d.point((6, 2), fill=(176, 156, 124, 255))
    return image


def _draw_stone(base=(118, 118, 128)) -> Image.Image:
    image, d = _canvas(8, 8, (*base, 255))
    light = (*(min(c + 32, 255) for c in base), 255)
    dark = (*(max(c - 34, 0) for c in base), 255)
    d.line([(0, 7), (0, 0), (7, 0)], fill=light)
    d.line([(1, 7), (7, 7), (7, 1)], fill=dark)
    d.line([(2, 2), (4, 4), (4, 6)], fill=dark)
    return image


def _draw_crystal() -> Image.Image:
    image = _draw_stone((92, 88, 106))
    d = ImageDraw.Draw(image)
    d.polygon([(4, 1), (6, 4), (4, 6), (2, 4)], fill=(80, 220, 235), outline=(40, 150, 170))
    d.point((4, 2), fill=(240, 255, 255, 255))
    return image


def _draw_brick(mortar=(72, 60, 56), brick=(165, 68, 48)) -> Image.Image:
    image, d = _canvas(8, 8, (*mortar, 255))
    for box in ((0, 0, 2, 2), (4, 0, 7, 2), (0, 4, 5, 6), (7, 4, 7, 6)):
        d.rectangle(box, fill=(*brick, 255))
    return image


def _draw_brick_back() -> Image.Image:
    return _draw_brick((40, 35, 44), (62, 54, 66))


def _draw_metal() -> Image.Image:
    image, d = _canvas(8, 8, (150, 156, 168, 255))
    d.rectangle((0, 0, 7, 7), outline=(100, 104, 116, 255))
    d.point([(1, 1), (6, 1), (1, 6), (6, 6)], fill=(210, 214, 224, 255))
    return image


def _draw_null_tile() -> Image.Image:
    image, d = _canvas(8, 8, (255, 0, 255, 255))
    d.rectangle((0, 0, 3, 3), fill=(0, 0, 0, 255))
    d.rectangle((4, 4, 7, 7), fill=(0, 0, 0, 255))
    return image


def _draw_cave_back() -> Image.Image:
    image, d = _canvas(16, 16, (34, 30, 40, 255))
    d.ellipse((1, 2, 6, 6), fill=(44, 38, 52, 255))
    d.ellipse((8, 8, 14, 13), fill=(42, 37, 50, 255))
    d.ellipse((10, 1, 13, 3), fill=(40, 35, 47, 255))
    d.point([(3, 11), (12, 6), (6, 14)], fill=(54, 48, 62, 255))
    return image


def _draw_crate() -> Image.Image:
    image, d = _canvas(16, 16, (152, 104, 58, 255))
    d.rectangle((0, 0, 15, 15), outline=(92, 60, 30, 255))
    d.line([(1, 5), (14, 5)], fill=(120, 80, 42, 255))
    d.line([(1, 10), (14, 10)], fill=(120, 80, 42, 255))
    d.line([(1, 14), (14, 1)], fill=(110, 72, 36, 255))
    return image


def _draw_bandage() -> Image.Image:
    image, d = _canvas(8, 8)
    d.rectangle((1, 2, 6, 5), fill=(236, 234, 224, 255))
    d.rectangle((3, 3, 4, 4), fill=(200, 40, 40, 255))
    return image


def _draw_lantern() -> Image.Image:
    image, d = _canvas(8, 8)
    d.line([(3, 0), (4, 0)], fill=(90, 80, 60, 255))
    d.rectangle((2, 1, 5, 6), fill=(200, 170, 60, 255))
    d.rectangle((3, 3, 4, 4), fill=(255, 240, 170, 255))
    return image


def _draw_chip() -> Image.Image:
    image, d = _canvas(6, 6, (40, 120, 70, 255))
    d.rectangle((2, 2, 3, 3), fill=(20, 30, 25, 255))
    d.point([(5, 0), (0, 5), (5, 5)], fill=(230, 200, 80, 255))
    d.point((0, 0), fill=(0, 0, 0, 0))
    return image


def _draw_torso() -> Image.Image:
    image, d = _canvas(8, 12)
    d.rectangle((2, 0, 5, 8), fill=(215, 120, 40, 255))
    d.line([(1, 1), (1, 6)], fill=(195, 105, 35, 255))
    d.line([(6, 1), (6, 6)], fill=(195, 105, 35, 255))
    d.line([(2, 7), (5, 7)], fill=(90, 70, 50, 255))
    d.rectangle((2, 9, 3, 11), fill=(170, 90, 30, 255))
    d.rectangle((5, 9, 5, 11), fill=(170, 90, 30, 255))
    return image


def _draw_head() -> Image.Image:
    image, d = _canvas(8, 8)
    d.ellipse((1, 1, 6, 7), fill=(225, 185, 150, 255))
    d.line([(1, 1), (6, 1)], fill=(90, 60, 40, 255))
    d.point((5, 3), fill=(30, 30, 40, 255))
    d.line([(4, 5), (5, 5)], fill=(150, 90, 80, 255))
    return image


def _draw_swatch(rgba: Sequence[float]) -> Image.Image:
    yy, xx = np.mgrid[0:32, 0:32]
    alpha = np.clip(1.0 - np.hypot(xx - 15.5, yy - 15.5) / 16.0, 0.0, 1.0) ** 0.7 * rgba[3]
    pixels = np.zeros((32, 32, 4), dtype=np.uint8)
    pixels[..., :3] = np.array(rgba[:3]) * 255
    pixels[..., 3] = alpha * 255
    return Image.fromarray(pixels, "RGBA")


def _draw_fungal_rain() -> Image.Image:
    # One pixel per block; row 0 is the top of the world, like other upright images.
    yy, xx = np.mgrid[0:HEIGHT, 0:WIDTH]
    value = np.zeros((HEIGHT, WIDTH))
    for cx, cy, r in ((24, 30, 14.0), (96, 50, 20.0), (60, 100, 10.0)):
        value += np.exp(-((xx - cx) ** 2 + (yy - cy) ** 2) / (2 * r * r))
    return Image.fromarray((np.clip(value, 0, 1) * 255).astype(np.uint8), "L")


# Sprite table: name -> (drawing, texture, texture size, rect, pivot, extra add_sprite arguments)
_ATLAS = "sactx-0-256x256-Uncompressed-ExperimentAtlas-5f2a9c1e"
_SPRITES: dict[str, tuple] = {
    "dirt_0": (_draw_dirt, "blocks_atlas", (64, 16), (0, 8, 8, 8), (4, 4), {}),
    "stone_0": (_draw_stone, "blocks_atlas", (64, 16), (8, 8, 8, 8), (4, 4), {}),
    "crystal_0": (_draw_crystal, "blocks_atlas", (64, 16), (16, 8, 8, 8), (4, 4), {}),
    "brick_0": (_draw_brick, "blocks_atlas", (64, 16), (24, 8, 8, 8), (4, 4), {}),
    "metal_0": (_draw_metal, "blocks_atlas", (64, 16), (32, 8, 8, 8), (4, 4), {}),
    "brick_back_0": (_draw_brick_back, "blocks_atlas", (64, 16), (40, 8, 8, 8), (4, 4), {}),
    # Pixels not readable: png is null.
    "null_tile": (_draw_null_tile, "blocks_atlas", (64, 16), (0, 0, 8, 8), (4, 4), {"png": False}),
    # Two keys with the same pixels share one PNG file.
    "cave_back": (_draw_cave_back, "cave_back", (16, 16), (0, 0, 16, 16), (8, 8), {}),
    "cave_back_dark": (_draw_cave_back, "cave_back_dark", (16, 16), (0, 0, 16, 16), (8, 8), {}),
    "crate": (_draw_crate, "crate", (16, 16), (0, 0, 16, 16), (8, 0), {}),
    "bandage": (_draw_bandage, "items", (32, 16), (0, 0, 8, 8), (4, 4), {}),
    "lantern": (_draw_lantern, "items", (32, 16), (8, 0, 8, 8), (4, 4), {}),
    # Trimmed, with a fractional texture_rect that png_rect rounds outwards.
    "chip": (
        _draw_chip, "items", (32, 16), (16, 0, 8, 8), (4, 4),
        {"texture_rect": (17.25, 1, 5.5, 6), "texture_rect_offset": (1.25, 1)},
    ),
    # Tightly packed: texture_rect and texture_rect_offset are null.
    "experiment_torso": (_draw_torso, _ATLAS, (256, 256), (48, 72, 8, 12), (4, 6), {"tight": True}),
    # Packed in an atlas as a rectangle.
    "experiment_head": (
        _draw_head, _ATLAS, (256, 256), (0, 0, 8, 8), (4, 4),
        {"texture_rect": (40, 72, 8, 8), "packed": True},
    ),
}  # fmt: skip


# Terrain


@dataclass
class _Terrain:
    blocks: np.ndarray
    fluid: np.ndarray
    xform: np.ndarray
    surface: np.ndarray  # first air block above ground, per column


def _make_terrain() -> _Terrain:
    rng = np.random.default_rng(_SEED)
    x = np.arange(WIDTH)[:, None]
    y = np.arange(HEIGHT)[None, :]
    surface = 96 + np.round(3 * np.sin(x / 9.0) + 2 * np.sin(x / 23.0 + 1.0)).astype(int)
    blocks = np.where(y < surface, STONE, AIR).astype(np.uint16)
    blocks[(y < surface) & (y >= surface - 5)] = DIRT

    ore = (blocks == STONE) & (rng.random((WIDTH, HEIGHT)) < 0.012)
    ore |= np.roll(ore, 1, axis=0) & (rng.random((WIDTH, HEIGHT)) < 0.6)
    ore |= np.roll(ore, 1, axis=1) & (rng.random((WIDTH, HEIGHT)) < 0.6)
    blocks[ore & (blocks == STONE)] = CRYSTAL

    caves = [((x - cx) / rx) ** 2 + ((y - cy) / ry) ** 2 <= 1.0 for cx, cy, rx, ry in CAVES]
    for cave in caves:
        blocks[cave] = AIR

    rx, ry, rw, rh = ROOM
    blocks[rx : rx + rw, ry : ry + rh] = BRICK
    blocks[rx + 1 : rx + rw - 1, ry + 1 : ry + rh - 1] = AIR
    blocks[58:71, 22] = np.where(blocks[58:71, 22] == AIR, METAL, blocks[58:71, 22])

    fluid = np.zeros((WIDTH, HEIGHT), dtype=np.uint8)
    for kind, cave in enumerate(caves[:2], start=1):
        fluid[cave & (y <= CAVES[kind - 1][1] - 3) & (blocks == AIR)] = kind

    variable = np.isin(blocks, [b for b, info in enumerate(BLOCKS) if not info[2]])
    codes = rng.integers(0, 8, size=(WIDTH, HEIGHT), dtype=np.uint8)
    xform = np.where(variable, codes, 0).astype(np.uint8)
    for bx, by in EXTRA_XFORM_CELLS:
        blocks[bx, by] = STONE
        xform[bx, by] = XFORM_EXTRA
    return _Terrain(blocks, fluid, xform, surface[:, 0])


# Record helpers


def _sorting(layer: str, order: int = 0) -> dict[str, Any]:
    info = next(s for s in SORTING_LAYERS if s["name"] == layer)
    return {"layer": layer, "layer_id": info["id"], "layer_value": info["value"], "order": order}


def _ref(obj: dict[str, Any]) -> dict[str, Any]:
    return {"$ref": obj["id"], "name": obj["name"], "type": "UnityEngine.GameObject"}


def _quat_z(degrees: float) -> list[float]:
    half = math.radians(degrees) / 2
    return [0.0, 0.0, _r(math.sin(half)), _r(math.cos(half))]


def _comp(type_name: str, **keys: Any) -> dict[str, Any]:
    """A component that has ``enabled``, with extra keys."""
    return {"type": type_name, "enabled": True, **keys}


def _script(type_name: str, **fields: Any) -> dict[str, Any]:
    """An Assembly-CSharp component with a field dump."""
    return {"type": type_name, "enabled": True, "fields": fields}


def _sprite_renderer(sprite: str, sorting: dict, material: str, **keys: Any) -> dict[str, Any]:
    renderer = _comp(
        "UnityEngine.SpriteRenderer",
        sprite=sprite,
        color=WHITE,
        flip_x=False,
        flip_y=False,
        draw_mode="Simple",
        size=None,  # set by add_object for the Simple draw mode
        tile_mode="Continuous",
        mask_interaction="None",
        sorting=sorting,
        material=material,
    )
    renderer.update(keys)
    return renderer


def _rigidbody(mass: float, sleeping: bool = True, simulated: bool = True) -> dict[str, Any]:
    return {
        "type": "UnityEngine.Rigidbody2D",
        "body_type": "Dynamic",
        "simulated": simulated,
        "velocity": [0.0, 0.0],
        "angular_velocity": 0.0,
        "sleeping": sleeping,
        "mass": mass,
        "gravity_scale": 1.0,
    }


def _collider(kind: str, pos: Sequence[float], half: tuple[float, float], dy: float = 0.0):
    x, y = pos[0], pos[1] + dy
    bounds = {
        "min": [_r(x - half[0]), _r(y - half[1]), 0.0],
        "max": [_r(x + half[0]), _r(y + half[1]), 0.0],
    }
    return _comp(f"UnityEngine.{kind}", is_trigger=False, bounds=bounds)


def _particles(material: str, color: Sequence[float], count: int, size: float, sorting):
    return {
        "type": "UnityEngine.ParticleSystem",
        "particle_count": count,
        "max_particles": 4096,
        "is_playing": True,
        "start_color": list(color),
        "start_size": size,
        "material": material,
        "sorting": sorting,
        "render_mode": "Billboard",
    }


def _light(light_type: str, color: Sequence[float], intensity: float, outer: float):
    return _comp(
        "UnityEngine.Rendering.Universal.Light2D",
        light_type=light_type,
        color=list(color),
        intensity=intensity,
        inner_radius=0.0 if light_type == "Global" else 0.5,
        outer_radius=outer,
        inner_angle=360.0,
        outer_angle=360.0,
        falloff_intensity=0.5,
        sorting_layers=[s["id"] for s in SORTING_LAYERS if s["name"] != "UI"],
    )


# Builder


class _Builder:
    def __init__(self, terrain: _Terrain):
        self.terrain = terrain
        self.files: dict[str, bytes] = {}
        self.counts: dict[str, int] = {}
        self.sprites: dict[str, dict[str, Any]] = {}
        self.materials: dict[str, dict[str, Any]] = {}
        self.tile_assets: dict[str, dict[str, Any]] = {}
        self.objects: list[dict[str, Any]] = []
        self.by_id: dict[int, dict[str, Any]] = {}
        self.chunk_enabled = {cell: enabled for cell, (_, enabled, _) in CHUNK_STATE.items()}
        self.mat: dict[str, str] = {}  # short name -> material key
        self.spr: dict[str, str] = {}  # sprite name -> sprite key
        self._next = {"object": 1000, "sprite": 21000, "material": 31000, "asset": 41000}

    def new_key(self, kind: str) -> str:
        self._next[kind] += 1
        return str(self._next[kind])

    def put_json(self, path: str, value: Any, count: int | None = None) -> None:
        self.files[path] = _json_bytes(value)
        if count is not None:
            self.counts[path] = count

    def put_jsonl(self, path: str, records: list[dict[str, Any]]) -> None:
        self.files[path] = _jsonl_bytes(records)
        self.counts[path] = len(records)

    def put_grid(self, path: str, grid: np.ndarray, dtype: str) -> None:
        self.files[path] = np.ascontiguousarray(grid.astype(dtype)).tobytes()
        self.counts[path] = grid.size

    def add_sprite(
        self,
        name: str,
        image: Image.Image,
        *,
        texture: str,
        texture_size: tuple[int, int],
        rect: Sequence[float],
        pivot: Sequence[float],
        texture_rect: Sequence[float] | None = None,
        texture_rect_offset: Sequence[float] = (0, 0),
        packed: bool = False,
        tight: bool = False,
        png: bool = True,
    ) -> str:
        """Register a sprite. ``image`` holds the pixels inside ``png_rect``.

        ``tight`` marks a tightly packed sprite: ``texture_rect`` and
        ``texture_rect_offset`` are null and the PNG covers ``rect``.
        """
        if tight:
            base, texture_rect_json, offset_json = rect, None, None
        else:
            base = texture_rect or rect
            texture_rect_json = [float(v) for v in base]
            offset_json = [float(v) for v in texture_rect_offset]
        x0, y0 = max(math.floor(base[0]), 0), max(math.floor(base[1]), 0)
        x1 = min(math.ceil(base[0] + base[2]), texture_size[0])
        y1 = min(math.ceil(base[1] + base[3]), texture_size[1])
        png_rect = [x0, y0, x1 - x0, y1 - y0]
        assert image.size == (png_rect[2], png_rect[3]), (name, image.size, png_rect)
        png_path = None
        if png:
            data = _png_bytes(image)
            png_path = f"sprites/{hashlib.sha1(data).hexdigest()}.png"
            self.files[png_path] = data
        key = self.new_key("sprite")
        self.sprites[key] = {
            "name": name,
            "texture": texture,
            "texture_size": list(texture_size),
            "rect": [float(v) for v in rect],
            "texture_rect": texture_rect_json,
            "texture_rect_offset": offset_json,
            "pivot": [float(v) for v in pivot],
            "pixels_per_unit": PPU,
            "border": [0.0, 0.0, 0.0, 0.0],
            "packed": packed or tight,
            "png_rect": png_rect,
            "png": png_path,
        }
        self.spr[name] = key
        return key

    def add_material(self, short: str, name: str, shader: str, properties: dict, **extra) -> None:
        key = self.new_key("material")
        self.materials[key] = {
            "name": name,
            "shader": shader,
            "render_queue": extra.get("queue", 3000),
            "keywords": extra.get("keywords", []),
            "properties": {p: {"type": t, "value": v} for p, (t, v) in properties.items()},
        }
        self.mat[short] = key

    def add_tile_asset(self, name: str, sprite: str, *, color=WHITE, collider="Grid") -> str:
        key = self.new_key("asset")
        self.tile_assets[key] = {
            "name": name,
            "type": "Tile",
            "sprite": self.spr[sprite],
            "color": list(color),
            "flags": "LockColor",
            "collider_type": collider,
            "transform": list(IDENTITY16),
        }
        return key

    def add_object(
        self,
        name: str,
        category: str,
        components: Sequence[dict[str, Any]] = (),
        *,
        parent: dict[str, Any] | None = None,
        pos: Sequence[float] = (0.0, 0.0, 0.0),
        euler_z: float = 0.0,
        active: bool = True,
        tag: str = "Untagged",
        layer: int = 0,
    ) -> dict[str, Any]:
        """Add a GameObject record. Parents must not be rotated or scaled.

        Like the exporter, the record lists no Transform component.
        """
        pos = [_r(v) for v in pos]
        local_pos = pos
        if parent is not None:
            local_pos = [_r(a - b) for a, b in zip(pos, parent["position"], strict=True)]
        bx, by = world_to_block(pos[0], pos[1], _WORLD)
        chunk = None
        if 0 <= bx < WIDTH and 0 <= by < HEIGHT:
            chunk = [bx // CHUNK_SIZE, by // CHUNK_SIZE]
        in_container = None
        ancestor = parent
        while ancestor is not None and in_container is None:
            if any(c["type"] == "Container" for c in ancestor["components"]):
                in_container = ancestor["id"]
            ancestor = self.by_id.get(ancestor["parent"])
        record = {
            "id": int(self.new_key("object")),
            "parent": parent["id"] if parent else None,
            "path": f"{parent['path']}/{name}" if parent else name,
            "name": name,
            "base_name": re.sub(r"(\s*\(Clone\))+$", "", name),
            "active_self": active,
            "active_in_hierarchy": active and (parent is None or parent["active_in_hierarchy"]),
            "tag": tag,
            "layer": layer,
            "position": pos,
            "rotation": _quat_z(euler_z),
            "euler_z": float(euler_z % 360.0),
            "lossy_scale": [1.0, 1.0, 1.0],
            "local": {"position": local_pos, "rotation": _quat_z(euler_z), "scale": [1.0] * 3},
            "category": category,
            "chunk": chunk,
            "chunk_active": self.chunk_enabled[tuple(chunk)] if chunk else None,
            "in_container": in_container,
            "components": list(components),
        }
        for component in record["components"]:
            if component["type"] == "UnityEngine.SpriteRenderer":
                self._finish_sprite_renderer(component, record)
        self.objects.append(record)
        self.by_id[record["id"]] = record
        return record

    def _finish_sprite_renderer(self, comp: dict[str, Any], obj: dict[str, Any]) -> None:
        sprite = self.sprites[comp["sprite"]]
        rw, rh = sprite["rect"][2], sprite["rect"][3]
        if comp["draw_mode"] == "Simple":
            comp["size"] = [rw / PPU, rh / PPU]
        w, h = comp["size"]
        ox, oy = -w * sprite["pivot"][0] / rw, -h * sprite["pivot"][1] / rh
        fx = -1.0 if comp["flip_x"] else 1.0
        fy = -1.0 if comp["flip_y"] else 1.0
        c, s = math.cos(math.radians(obj["euler_z"])), math.sin(math.radians(obj["euler_z"]))
        px, py, pz = obj["position"]
        xs, ys = [], []
        for cx, cy in ((ox, oy), (ox + w, oy), (ox, oy + h), (ox + w, oy + h)):
            xs.append(px + c * cx * fx - s * cy * fy)
            ys.append(py + s * cx * fx + c * cy * fy)
        comp["bounds"] = {
            "min": [_r(min(xs)), _r(min(ys)), pz],
            "max": [_r(max(xs)), _r(max(ys)), pz],
        }


# Content sections


def _add_assets(b: _Builder) -> None:
    for name, (draw, texture, texture_size, rect, pivot, extra) in _SPRITES.items():
        b.add_sprite(
            name,
            draw(),
            texture=texture,
            texture_size=texture_size,
            rect=rect,
            pivot=pivot,
            **extra,
        )
    no_tex = ("Texture", None)
    lit = "Universal Render Pipeline/2D/Sprite-Lit-Default"
    unlit_particles = "Universal Render Pipeline/Particles/Unlit"
    particle_tex = ("Texture", {"name": "Default-Particle", "width": 64, "height": 64})
    b.add_material(
        "lit",
        "Sprite-Lit-Default",
        lit,
        {"_Color": ("Color", WHITE), "_MainTex": no_tex, "_MaskTex": no_tex,
         "_NormalMap": no_tex, "_ZWrite": ("Float", 0.0)},
    )  # fmt: skip
    b.add_material(
        "back",
        "ChunkBack",
        lit,
        {"_Color": ("Color", [0.55, 0.5, 0.6, 1.0]),
         "_MainTex": ("Texture", {"name": "cave_back", "width": 16, "height": 16})},
    )  # fmt: skip
    for name, color in LIQUIDS:
        b.add_material(
            name,
            f"{name.capitalize()}Particle",
            unlit_particles,
            {"_BaseColor": ("Color", color), "_BaseMap": particle_tex,
             "_BaseMap_ST": ("Vector", [1.0, 1.0, 0.0, 0.0]), "_Cutoff": ("Range", 0.5),
             "_Surface": ("Float", 1.0), "_QueueOffset": ("Int", 0)},
            keywords=["_SURFACE_TYPE_TRANSPARENT", "_ALPHABLEND_ON"],
        )  # fmt: skip
    b.add_material(
        "dust",
        "DustParticle",
        unlit_particles,
        {"_BaseColor": ("Color", [0.8, 0.75, 0.7, 0.5]), "_BaseMap": particle_tex},
    )
    b.add_material(
        "line", "RadiationLine", "Sprites/Default", {"_Color": ("Color", [0.4, 1.0, 0.3, 1.0])}
    )
    b.add_material(
        "los",
        "LineOfSight",
        "Custom/LineOfSight",
        {"_Color": ("Color", [0.0, 0.0, 0.0, 0.85])},
        queue=3100,
    )
    b.add_material(
        "sky",
        "Default-Skybox",
        "Skybox/Procedural",
        {"_SkyTint": ("Color", [0.5, 0.5, 0.5, 1.0]), "_Exposure": ("Range", 1.3)},
        queue=1000,
    )


def _palette(b: _Builder) -> dict[str, Any]:
    tiles = []
    for index, (name, health, no_variation, solid) in enumerate(BLOCKS):
        asset = None if index == AIR else b.add_tile_asset(f"{name.capitalize()}Tile", f"{name}_0")
        block_info = {"name": name, "health": health, "noVariation": no_variation, "solid": solid}
        tiles.append({"index": index, "asset": asset, "block_info": block_info})
    special = b.add_tile_asset("SpecialNullTile", "null_tile", collider="None")
    return {
        "tiles": tiles,
        "tile_assets": b.tile_assets,
        "biome_titles": BIOME_TITLES,
        "tile_colors_unused": [
            [0.0, 0.0, 0.0, 0.0],
            [0.48, 0.34, 0.23, 1.0],
            [0.46, 0.46, 0.5, 1.0],
            [0.31, 0.86, 0.92, 1.0],
            [0.65, 0.27, 0.19, 1.0],
            [0.59, 0.61, 0.66, 1.0],
        ],
        "special_null_tile": special,
    }


def _liquids(b: _Builder) -> dict[str, Any]:
    liquids = []
    for kind, (name, color) in enumerate(LIQUIDS):
        swatch = f"liquids/{kind}.png"
        b.files[swatch] = _png_bytes(_draw_swatch(color))
        liquids.append(
            {
                "type": kind,
                "fluid_value": kind + 1,
                "id": name,
                "particle_object": f"{name.capitalize()}Particles",
                "material": b.mat[name],
                "sorting": _sorting("Liquid", kind),
                "swatch": swatch,
                "start_color": color,
                "start_size": 1.25,
            }
        )
    rule = {"cell_size": 1.25, "surface_height": 0.625, "surface_offset_y": -0.3125}
    return {"liquids": liquids, "surface_rule": rule}


def _scene_managers(b: _Builder) -> tuple[dict[str, Any], dict[str, Any]]:
    """WorldGeneration and FluidManager objects. Their field dumps are added later."""
    world_gen = b.add_object("WorldGeneration", "scene", [{"type": "<missing script>"}])
    fluid = b.add_object("FluidManager", "scene")
    for kind, (name, color) in enumerate(LIQUIDS):
        renderer = _comp("UnityEngine.ParticleSystemRenderer")
        particles = _particles(b.mat[name], color, 0, 1.25, _sorting("Liquid", kind))
        b.add_object(f"{name.capitalize()}Particles", "scene", [particles, renderer], parent=fluid)
    b.add_object("Global Light 2D", "scene", [_light("Global", [0.85, 0.85, 1.0, 1.0], 0.6, 0.0)])
    return world_gen, fluid


def _chunks(b: _Builder) -> tuple[list[dict[str, Any]], list[dict[str, Any]]]:
    """World chunk Tilemaps and their backgrounds. Returns chunks.json records and objects."""
    grid = b.add_object("WorldGrid", "scene", [_comp("UnityEngine.Grid")])
    records, objects = [], []
    for (cx, cy), (randomize, enabled, mismatches) in CHUNK_STATE.items():
        centre = (
            (cx + 0.5) * CHUNK_SIZE - HALF_WIDTH,
            (cy + 0.5) * CHUNK_SIZE - HALF_HEIGHT,
            0.0,
        )
        script = _script("ChunkScript", chunkX=cx, chunkY=cy, randomized=randomize != "none")
        tilemap = [
            _comp("UnityEngine.Tilemaps.Tilemap", tilemap=None),
            _comp("UnityEngine.Tilemaps.TilemapRenderer", enabled=enabled),
            script,
        ]
        chunk = b.add_object("Chunk(Clone)", "terrain", tilemap, parent=grid, pos=centre)
        renderer = _sprite_renderer(
            b.spr["cave_back_dark" if cy else "cave_back"],
            _sorting("Background"),
            b.mat["back"],
            enabled=enabled,
            color=[0.55, 0.5, 0.6, 1.0] if cy else [0.45, 0.4, 0.5, 1.0],
            draw_mode="Tiled",
            size=[float(CHUNK_SIZE), float(CHUNK_SIZE)],
        )
        back = b.add_object("ChunkBack", "terrain", [renderer], parent=chunk, pos=centre)
        script["fields"]["backRenderer"] = _ref(back)
        objects.append(chunk)
        background = {"object": back["id"]}
        background.update(
            {
                k: renderer[k]
                for k in ("sprite", "color", "sorting", "material", "draw_mode", "size")
            }
        )
        background["position"] = back["position"]
        records.append(
            {
                "cx": cx,
                "cy": cy,
                "randomize": randomize,
                "renderer_enabled": enabled,
                "tilemap_object": chunk["id"],
                "tile_mismatches": mismatches,
                "background": background,
            }
        )
    return records, objects


def _room(b: _Builder) -> dict[str, Any]:
    """Brick room with a background Tilemap, a crate holding a bandage, and a lantern.

    Returns the tilemaps.jsonl record.
    """
    rx, ry, rw, rh = ROOM
    structure = _script("Structure", structureName="Room", size=[rw, rh], spawned=True)
    room = b.add_object(
        "Room(Clone)",
        "world",
        [_comp("UnityEngine.Grid"), structure],
        pos=(rx - HALF_WIDTH, ry - HALF_HEIGHT, 0.0),
    )
    tilemap_pos = (rx + 1 - HALF_WIDTH, ry + 1 - HALF_HEIGHT, 0.0)
    tilemap_obj = b.add_object(
        "Background",
        "world",
        [
            _comp("UnityEngine.Tilemaps.Tilemap", tilemap=1),
            _comp("UnityEngine.Tilemaps.TilemapRenderer"),
        ],
        parent=room,
        pos=tilemap_pos,
    )
    back_tile = b.add_tile_asset(
        "BrickBackTile", "brick_back_0", color=[0.8, 0.8, 0.85, 1.0], collider="None"
    )
    cells: list[list[Any]] = []
    for i in range(rw - 2):
        for j in range(rh - 2):
            tint = [0.7, 0.7, 0.75, 1.0] if (i + j) % 5 == 0 else None
            cells.append([i, j, back_tile, XFORM_MIRROR if i % 4 == 3 else 0, tint])
    # One cell with a matrix that has no code: bit 7 and a sixth element.
    cells[7] = [*cells[7][:3], XFORM_EXTRA, cells[7][4], _matrix16(0.5, 0.0, 0.0, 1.0)]

    crate_pos = (CRATE_X - HALF_WIDTH + 0.5, ry + 1 - HALF_HEIGHT, 0.0)
    no_sound = {"$ref": None, "destroyed": True, "type": "UnityEngine.AudioClip"}
    container = _script("Container", capacity=6, locked=False, items=[], openSound=no_sound)
    crate = b.add_object(
        "Crate(Clone)",
        "world",
        [
            _sprite_renderer(b.spr["crate"], _sorting("Objects"), b.mat["lit"]),
            _rigidbody(4.0),
            _collider("BoxCollider2D", crate_pos, (1.0, 1.0), dy=1.0),
            container,
        ],
        pos=crate_pos,
        layer=9,
    )
    bandage_pos = (crate_pos[0], crate_pos[1] + 0.5, 0.0)
    bandage = b.add_object(
        "Bandage(Clone)",
        "world",
        [
            _sprite_renderer(b.spr["bandage"], _sorting("Objects", 2), b.mat["lit"]),
            _rigidbody(0.1, simulated=False),
            _collider("BoxCollider2D", bandage_pos, (0.375, 0.25)),
            _script("Item", itemName="bandage", condition=1.0, stack=2, container=_ref(crate)),
        ],
        parent=crate,
        pos=bandage_pos,
        active=False,
        layer=10,
    )
    container["fields"]["items"] = [_ref(bandage)]
    b.add_object(
        "Lantern(Clone)",
        "world",
        [
            _sprite_renderer(b.spr["lantern"], _sorting("Objects", 1), b.mat["lit"]),
            _light("Point", [1.0, 0.85, 0.55, 1.0], 1.2, 6.0),
        ],
        pos=(74 - HALF_WIDTH + 0.5, 77 - HALF_HEIGHT, 0.0),
        active=False,
        layer=10,
    )
    return {
        "id": 1,
        "object": tilemap_obj["id"],
        "path": tilemap_obj["path"],
        "cell_bounds": {"min": [0, 0, 0], "size": [rw - 2, rh - 2, 1]},
        "tile_anchor": [0.5, 0.5, 0.0],
        "orientation": "XY",
        "color": WHITE,
        "position": list(tilemap_pos),
        "lossy_scale": [1.0, 1.0, 1.0],
        "rotation": [0.0, 0.0, 0.0, 1.0],
        "renderer": {
            "enabled": True,
            "sorting": _sorting("Background", 5),
            "material": b.mat["lit"],
            "mode": "Chunk",
        },
        "cells": cells,
    }


def _player_and_chip(b: _Builder) -> tuple[dict[str, Any], dict[str, Any]]:
    """The player with two child sprites, and the chip lying next to them."""
    surface = b.terrain.surface
    feet = (PLAYER_X - HALF_WIDTH + 0.5, int(surface[PLAYER_X]) - HALF_HEIGHT, 0.0)
    body = _script("Body")
    player = b.add_object(
        "Experiment(Clone)",
        "player",
        [
            _rigidbody(70.0, sleeping=False),
            _collider("CapsuleCollider2D", feet, (0.4, 1.2), dy=1.2),
            _comp("UnityEngine.Animator", controller="ExperimentController", speed=1.0),
            body,
            {"type": "FootstepSounds", "enabled": True, "$error": FOOTSTEP_ERROR},
        ],
        pos=feet,
        tag="Player",
        layer=8,
    )
    torso = b.add_object(
        "Torso",
        "player",
        [_sprite_renderer(b.spr["experiment_torso"], _sorting("Player"), b.mat["lit"])],
        parent=player,
        pos=(feet[0], feet[1] + 0.75, 0.0),
        layer=8,
    )
    head_renderer = _sprite_renderer(
        b.spr["experiment_head"], _sorting("Player", 1), b.mat["lit"], flip_x=True
    )
    head = b.add_object(
        "Head",
        "player",
        [head_renderer],
        parent=torso,
        pos=(feet[0], feet[1] + 2.0, 0.0),
        euler_z=8.0,
        layer=8,
    )
    body["fields"] = {
        "health": 87.5,
        "maxHealth": 100.0,
        "lastHitAngle": "NaN",
        "facingRight": False,
        "lookDirection": [-1.0, 0.0],
        "gridCell": [PLAYER_X, int(surface[PLAYER_X])],
        "limbs": {"$truncated": 14, "items": [_ref(torso), _ref(head)]},
        "statusEffects": [["bleeding", 0.0], ["hunger", 0.35]],
        "aimRect": {"x": -0.5, "y": 0.0, "w": 1.0, "h": 2.5},
        "hitBounds": {"center": [0.0, 1.25, 0.0], "size": [1.0, 2.5, 0.0]},
        "velocityHistory": {"$multidim": [8, 2]},
        "onDeath": {"$type": "System.Action"},
        "inventory": {
            "$type": "Inventory",
            "fields": {"slots": 6, "selected": 0, "owner": {"$type": "Body"}},
        },
        "cachedPath": {"$error": BODY_ERROR},
    }

    chip_pos = (CHIP_X - HALF_WIDTH + 0.5, int(surface[CHIP_X]) - HALF_HEIGHT + 0.375, 0.0)
    chip_renderer = _sprite_renderer(
        b.spr["chip"], _sorting("Objects", 3), b.mat["lit"], color=[0.9, 1.0, 0.9, 1.0]
    )
    chip = b.add_object(
        "Chip(Clone)",
        "world",
        [
            chip_renderer,
            _rigidbody(0.05),
            _collider("CircleCollider2D", chip_pos, (0.375, 0.375)),
            _script("Item", itemName="chip", condition=1.0, stack=1, container=None),
        ],
        pos=chip_pos,
        euler_z=-15.0,
        layer=10,
    )
    return player, chip


def _camera_overlays_ui(b: _Builder, player: dict[str, Any]) -> dict[str, Any]:
    """Camera, line of sight, radiation line, UI text and a dust effect. Returns the camera."""
    px, py, _ = player["position"]
    camera = b.add_object(
        "Main Camera",
        "camera",
        [
            _comp("UnityEngine.Camera", orthographic_size=12.0),
            _comp("UnityEngine.AudioListener"),
        ],
        pos=(px, py + 1.0, -10.0),
        tag="MainCamera",
    )
    cx, cy, _ = camera["position"]
    los_bounds = {"min": [cx - 21.3, cy - 12.0, 0.0], "max": [cx + 21.3, cy + 12.0, 0.0]}
    b.add_object(
        "LineOfSight",
        "overlay",
        [
            {"type": "UnityEngine.MeshFilter"},
            _comp(
                "UnityEngine.MeshRenderer",
                material=b.mat["los"],
                sorting=_sorting("Foreground", 10),
                bounds=los_bounds,
            ),
            _script("LineOfSight", rayCount=360, viewDistance=24.0, target=_ref(player)),
        ],
        pos=(cx, cy, 0.0),
        layer=11,
    )
    line = _comp(
        "UnityEngine.LineRenderer",
        use_world_space=True,
        positions=[[-64.0, -80.0, 0.0], [64.0, -80.0, 0.0]],
        loop=False,
        start_width=0.25,
        end_width=0.25,
        width_multiplier=1.0,
        start_color=[0.4, 1.0, 0.3, 1.0],
        end_color=[0.4, 1.0, 0.3, 0.5],
        material=b.mat["line"],
        sorting=_sorting("Foreground"),
    )
    b.add_object("RadiationLine", "overlay", [line], pos=(0.0, -80.0, 0.0), active=False)
    canvas = b.add_object(
        "Canvas",
        "ui",
        [_comp("UnityEngine.Canvas"), _comp("UnityEngine.UI.CanvasScaler")],
        layer=5,
    )
    text = _comp(
        "TMPro.TextMeshProUGUI",
        text=f"Layer {LAYER + 1}: {BIOME_TITLES[LAYER]}",
        color=WHITE,
        font_size=24.0,
    )
    b.add_object(
        "DepthText",
        "ui",
        [{"type": "UnityEngine.CanvasRenderer"}, text],
        parent=canvas,
        layer=5,
    )
    dust = _particles(b.mat["dust"], [0.8, 0.75, 0.7, 0.5], 12, 0.3, _sorting("Foreground", 1))
    b.add_object(
        "Dust(Clone)",
        "fx",
        [dust, _comp("UnityEngine.ParticleSystemRenderer")],
        pos=(px + 1.0, py + 0.2, 0.0),
    )
    return camera


def _field_dumps(
    player: dict[str, Any], chunks: list[dict[str, Any]], block_damage: list[dict[str, Any]]
) -> dict[str, Any]:
    """Generic field dumps that show every form listed in the format."""
    world_generation = {
        "biomeDepth": LAYER,
        "CHUNKSIZE": CHUNK_SIZE,
        "chunkWidth": CHUNK_WIDTH,
        "chunkHeight": CHUNK_HEIGHT,
        "halfWidth": HALF_WIDTH,
        "halfHeight": HALF_HEIGHT,
        "genMode": "Normal",
        "finishedGeneration": True,
        "currentBiomeTitle": BIOME_TITLES[LAYER],
        "spawnOffset": [0.5, 1.0],
        "spawnCell": [PLAYER_X, 100],
        "structureRect": {"x": 6.0, "y": 6.0, "w": 17.0, "h": 11.0},
        "worldBounds": {"center": [0.0, 0.0, 0.0], "size": [float(WIDTH), float(HEIGHT), 0.0]},
        "worldBlocks": {"$multidim": [WIDTH, HEIGHT]},
        "chunks": {"$truncated": len(chunks), "items": [_ref(chunks[0]), _ref(chunks[1])]},
        "player": _ref(player),
        "lastBoss": {"$ref": None, "destroyed": True, "type": "UnityEngine.GameObject"},
        "blockDamages": [[d["pos"], d["damage"]] for d in block_damage],
        "settings": {
            "$type": "WorldGeneration+GenSettings",
            "fields": {
                "caveDensity": 0.4,
                "oreChance": 0.012,
                "nested": {"$type": "WorldGeneration+StructureSettings"},
            },
        },
        "onFinishedGenerating": {"$type": "System.Action"},
        "generationRoutine": {"$type": "UnityEngine.Coroutine"},
        "cachedSpawnList": {"$error": "NullReferenceException: Object reference not set"},
        "lastEarthquakeTime": "-Infinity",
        "nearestExitDistance": "Infinity",
    }
    fluid_manager = {
        "fluid": {"$multidim": [WIDTH, HEIGHT]},
        "liquidColors": [[*color[:3], 0.004] for _, color in LIQUIDS],
        "WorldFluidToLiquidID": [[kind + 1, name] for kind, (name, _) in enumerate(LIQUIDS)],
        "updateRadius": 40,
        "simulationStep": 0.05,
    }
    return {"WorldGeneration": world_generation, "FluidManager": fluid_manager}


def _world_json(b: _Builder, player: dict, chip: dict, camera: dict, fields: dict) -> dict:
    return {
        "layer": {"index": LAYER, "title": BIOME_TITLES[LAYER], "override": "None"},
        "run": {
            "isMercRun": False,
            "unchippedMode": False,
            "lineOfSight": True,
            "totalTraveled": LAYER,
            "endlessLoops": 0,
            "runSettings": {"difficulty": "Normal", "permadeath": True, "startItems": ["bandage"]},
        },
        "size": SIZE,
        "modifiers": [
            {"index": 4, "type": "DarknessModifier", "fields": {"darkness": 0.35, "lights": True}}
        ],
        "environment": {
            "ambientTemperature": 14.5,
            "temperatureOffset": -2.0,
            "fogAmount": 0.2,
            "forceRain": False,
            "specialLightEnable": False,
            "allowEarthquakes": True,
            "gravity": [0.0, -9.81],
            "background_color": [0.06, 0.05, 0.08, 1.0],
            "sky_material": b.mat["sky"],
        },
        "time": {
            "timeSinceFinishedGeneration": 12.5,
            "layerTimeSpent": 40.25,
            "earthquakeTime": 0.0,
            "realTimeElapsed": 600.125,
            "radiation_line": {"active": False, "y": -80.0},
        },
        "player": {"object": player["id"], "char_type": 0, "position": player["position"][:2]},
        "chip": {"object": chip["id"], "position": chip["position"][:2]},
        "camera": {"position": camera["position"], "orthographic_size": 12.0},
        "sorting_layers": SORTING_LAYERS,
        "world_tilemap": {
            "tile_anchor": [0.5, 0.5, 0.0],
            "orientation": "XY",
            "cell_size": [1.0, 1.0, 0.0],
        },
        "fluid_ids": {str(kind + 1): name for kind, (name, _) in enumerate(LIQUIDS)},
        "fields": fields,
    }


def _placements(terrain: _Terrain) -> list[dict[str, Any]]:
    rx, ry, rw, rh = ROOM
    crate = block_to_world(CRATE_X, ry + 1, _WORLD)
    common = {"during_generation": True, "biome_depth": LAYER}
    room_tilemap = {
        "name": "Room",
        "root": "Room(Clone)",
        "cell_bounds": {"min": [0, 0, 0], "size": [rw, rh, 1]},
    }
    return [
        {"seq": 0, "method": "GenerateObjectAtPos", "space": "block", "pos": [rx, ry],
         "tilemap": room_tilemap, "prefab": None, "args": {"blockChance": 0.75, "genMode": True},
         **common},
        {"seq": 1, "method": "GenerateEntityAtPos", "space": "world",
         "pos": [crate[0] + 0.5, crate[1] + 0.5], "tilemap": None, "prefab": "Crate",
         "args": {"spawnChance": 1.0}, **common},
        {"seq": 2, "method": "GenerateTree", "space": "block",
         "pos": [40, int(terrain.surface[40])], "tilemap": None, "prefab": None,
         "args": {"height": 6}, **common},
    ]  # fmt: skip


def _skipped(objects: list[dict[str, Any]]) -> dict[str, Any]:
    counts: dict[str, int] = {}
    samples: dict[str, list[str]] = {}
    # Renderers whose data is written with their Tilemap or ParticleSystem.
    written_elsewhere = {
        "UnityEngine.Tilemaps.TilemapRenderer",
        "UnityEngine.ParticleSystemRenderer",
    }
    for obj in objects:
        for comp in obj["components"]:
            if set(comp) - {"type", "enabled"} or comp["type"] in written_elsewhere:
                continue
            if comp["type"] == "<missing script>":
                continue
            reason = f"component-type-only:{comp['type']}"
            counts[reason] = counts.get(reason, 0) + 1
            if len(samples.setdefault(reason, [])) < 3:
                samples[reason].append(obj["path"])
    errors = [
        {"path": "Experiment(Clone)", "component": "FootstepSounds", "message": FOOTSTEP_ERROR},
        {"path": "Experiment(Clone)", "component": "Body", "message": f"cachedPath: {BODY_ERROR}"},
    ]
    return {"counts": counts, "samples": samples, "errors": errors, "error_count": len(errors)}


def build_synthetic() -> SyntheticExport:
    """Build the synthetic export in memory."""
    terrain = _make_terrain()
    b = _Builder(terrain)
    _add_assets(b)
    palette = _palette(b)
    liquids = _liquids(b)
    world_gen, fluid = _scene_managers(b)
    chunk_records, chunk_objects = _chunks(b)
    tilemap = _room(b)
    player, chip = _player_and_chip(b)
    camera = _camera_overlays_ui(b, player)

    block_damage = [
        {"pos": [x, int(terrain.surface[x]) - 1], "damage": damage}
        for x, damage in ((21, 0.4), (22, 1.25), (23, 0.75))
    ]
    fields = _field_dumps(player, chunk_objects, block_damage)
    world_gen["components"].append(_script("WorldGeneration", **fields["WorldGeneration"]))
    fluid["components"].append(_script("FluidManager", **fields["FluidManager"]))
    extra = [{"x": x, "y": y, "m": m} for (x, y), m in EXTRA_XFORM_CELLS.items()]
    chunks = {"chunk_width": CHUNK_WIDTH, "chunk_height": CHUNK_HEIGHT, "chunks": chunk_records}

    b.put_json("world.json", _world_json(b, player, chip, camera, fields))
    b.put_grid("blocks.u16le.bin", terrain.blocks, "<u2")
    b.put_grid("fluid.u8.bin", terrain.fluid, "u1")
    b.put_grid("tile_xform.u8.bin", terrain.xform, "u1")
    b.put_jsonl("tile_xform_extra.jsonl", extra)
    b.put_json("chunks.json", chunks, count=len(chunk_records))
    b.put_json("palette.json", palette, count=len(palette["tiles"]))
    b.put_json("liquids.json", liquids, count=len(liquids["liquids"]))
    b.put_json("mods.json", MODS, count=len(MODS))
    b.put_json("materials.json", b.materials, count=len(b.materials))
    b.put_jsonl("objects.jsonl", b.objects)
    b.put_jsonl("tilemaps.jsonl", [tilemap])
    b.put_jsonl("placements.jsonl", _placements(terrain))
    b.put_json("overlays/block_damage.json", block_damage, count=len(block_damage))
    b.files["overlays/fungal_rain.png"] = _png_bytes(_draw_fungal_rain())
    b.put_json("sprites.json", b.sprites, count=len(b.sprites))
    b.put_json("skipped.json", _skipped(b.objects))
    return SyntheticExport(files=b.files, counts=b.counts, manifest=copy.deepcopy(MANIFEST))
