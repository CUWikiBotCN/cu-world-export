"""Render a CUWE export to a PNG image.

This is a small demonstration, not the full renderer. Draw order:

1. chunk backgrounds (chunks.json),
2. liquids (swatch average colour, surface cells per liquids.json surface_rule),
3. blocks with their tile sprites, rotated and mirrored by tile_xform,
4. SpriteRenderer objects that are active and in the world, player or scene
   category, sorted by sorting layer value, then order.

Usage: preview.py <export> <out.png> [--scale N]
"""

from __future__ import annotations

import argparse
import io
import math
import sys
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image

from cuwe_reader import Export, as_float, block_to_world, decode_xform, open_export
from cuwe_reader.geometry import XFORM_EXTRA

OBJECT_CATEGORIES = {"world", "player", "scene"}


class Canvas:
    """Float RGB canvas with the y axis up: row 0 is the bottom of the world."""

    def __init__(self, world: dict, scale: int):
        size = world["size"]
        self.half = (size["half_width"], size["half_height"])
        self.scale = scale
        background = [as_float(c) for c in world["environment"]["background_color"][:3]]
        self.pixels = np.empty((size["height"] * scale, size["width"] * scale, 3), np.float32)
        self.pixels[:] = background

    def to_px(self, wx: float, wy: float) -> tuple[float, float]:
        return (wx + self.half[0]) * self.scale, (wy + self.half[1]) * self.scale

    def blend(self, x0: int, y0: int, rgba: np.ndarray) -> None:
        """Alpha-blend an RGBA patch (y up) whose bottom-left pixel is at (x0, y0)."""
        h, w = rgba.shape[:2]
        height, width = self.pixels.shape[:2]
        cx0, cy0 = max(x0, 0), max(y0, 0)
        cx1, cy1 = min(x0 + w, width), min(y0 + h, height)
        if cx0 >= cx1 or cy0 >= cy1:
            return
        patch = rgba[cy0 - y0 : cy1 - y0, cx0 - x0 : cx1 - x0]
        alpha = patch[..., 3:4]
        dst = self.pixels[cy0:cy1, cx0:cx1]
        dst[:] = dst * (1.0 - alpha) + patch[..., :3] * alpha

    def image(self) -> Image.Image:
        pixels = np.clip(self.pixels[::-1] * 255.0 + 0.5, 0, 255).astype(np.uint8)
        return Image.fromarray(pixels, "RGB")


@dataclass
class Sprite:
    pixels: np.ndarray  # float RGBA, y up
    origin: tuple[float, float]  # bottom-left of the PNG relative to the pivot, in units
    ppu: float
    rect_size: tuple[float, float]  # sprite rect in units
    pivot: tuple[float, float]  # pivot as a fraction of the rect


class Sprites:
    def __init__(self, export: Export):
        self.export = export
        self.cache: dict[str, Sprite | None] = {}

    def get(self, key: str | None) -> Sprite | None:
        if key not in self.cache:
            self.cache[key] = self._load(key)
        return self.cache[key]

    def _load(self, key: str | None) -> Sprite | None:
        image = self.export.sprite_image(key)
        if image is None:
            return None
        info = self.export.sprites[key]
        pixels = np.asarray(image.convert("RGBA"), np.float32)[::-1] / 255.0
        # The PNG holds png_rect, which is texture_rect (or rect when texture_rect is
        # null) rounded outwards. texture_rect_offset places texture_rect inside rect.
        rect, ppu = info["rect"], info["pixels_per_unit"]
        if info.get("texture_rect"):
            base, offset = info["texture_rect"], info["texture_rect_offset"] or (0, 0)
        else:
            base, offset = rect, (0, 0)
        png_rect, pivot = info["png_rect"], info["pivot"]
        ox = offset[0] + png_rect[0] - base[0] - pivot[0]
        oy = offset[1] + png_rect[1] - base[1] - pivot[1]
        return Sprite(
            pixels=pixels,
            origin=(ox / ppu, oy / ppu),
            ppu=ppu,
            rect_size=(rect[2] / ppu, rect[3] / ppu),
            pivot=(pivot[0] / rect[2], pivot[1] / rect[3]),
        )


def resized(sprite: Sprite, draw_mode: str, size) -> Sprite:
    """Sprite pixels for the Tiled and Sliced draw modes (sliced is only stretched here)."""
    if draw_mode not in ("Tiled", "Sliced") or not size:
        return sprite
    w, h = as_float(size[0]), as_float(size[1])
    tw, th = max(round(w * sprite.ppu), 1), max(round(h * sprite.ppu), 1)
    if draw_mode == "Tiled":
        ph, pw = sprite.pixels.shape[:2]
        pixels = np.tile(sprite.pixels, (math.ceil(th / ph), math.ceil(tw / pw), 1))[:th, :tw]
    else:
        image = Image.fromarray((sprite.pixels * 255).astype(np.uint8), "RGBA")
        pixels = np.asarray(image.resize((tw, th), Image.Resampling.NEAREST), np.float32) / 255
    origin = (-w * sprite.pivot[0], -h * sprite.pivot[1])
    return Sprite(pixels, origin, sprite.ppu, (w, h), sprite.pivot)


def rasterize(sprite: Sprite, linear: np.ndarray, anchor: tuple[float, float], scale: int):
    """Draw ``sprite`` mapped by the 2x2 ``linear`` matrix, pivot at canvas pixel ``anchor``.

    Returns the RGBA patch and the canvas pixel of its bottom-left corner.
    """
    h, w = sprite.pixels.shape[:2]
    local = np.array([[0, 0], [w, 0], [0, h], [w, h]]) / sprite.ppu + sprite.origin
    corners = local @ linear.T * scale + anchor
    x0, y0 = np.floor(corners.min(axis=0)).astype(int)
    x1, y1 = np.ceil(corners.max(axis=0)).astype(int)
    gx, gy = np.meshgrid(np.arange(x0, x1) + 0.5 - anchor[0], np.arange(y0, y1) + 0.5 - anchor[1])
    inverse = np.linalg.inv(linear) / scale
    lx = inverse[0, 0] * gx + inverse[0, 1] * gy
    ly = inverse[1, 0] * gx + inverse[1, 1] * gy
    u = np.floor((lx - sprite.origin[0]) * sprite.ppu).astype(int)
    v = np.floor((ly - sprite.origin[1]) * sprite.ppu).astype(int)
    inside = (u >= 0) & (u < w) & (v >= 0) & (v < h)
    patch = np.zeros((*gx.shape, 4), np.float32)
    patch[inside] = sprite.pixels[v[inside], u[inside]]
    return patch, int(x0), int(y0)


def tinted(sprite: Sprite, color) -> Sprite:
    rgba = np.array([as_float(c) for c in color], np.float32)
    if np.allclose(rgba, 1.0):
        return sprite
    return Sprite(sprite.pixels * rgba, sprite.origin, sprite.ppu, sprite.rect_size, sprite.pivot)


def object_matrix(euler_z: float, scale, flip_x: bool, flip_y: bool) -> np.ndarray:
    angle = math.radians(euler_z)
    rotation = np.array([[math.cos(angle), -math.sin(angle)], [math.sin(angle), math.cos(angle)]])
    sx = as_float(scale[0]) * (-1 if flip_x else 1)
    sy = as_float(scale[1]) * (-1 if flip_y else 1)
    return rotation @ np.diag([sx, sy])


def draw_backgrounds(export: Export, canvas: Canvas, sprites: Sprites) -> None:
    for chunk in export.chunks["chunks"]:
        background = chunk.get("background")
        sprite = sprites.get(background["sprite"]) if background else None
        if sprite is None:
            continue
        sprite = tinted(
            resized(sprite, background["draw_mode"], background["size"]), background["color"]
        )
        position = [as_float(v) for v in background["position"]]
        patch, x0, y0 = rasterize(sprite, np.eye(2), canvas.to_px(*position[:2]), canvas.scale)
        canvas.blend(x0, y0, patch)


def swatch_colour(export: Export, liquid: dict) -> np.ndarray:
    """Alpha-weighted average colour of the swatch, else start_color, else a default blue."""
    if liquid.get("swatch") and export.exists(liquid["swatch"]):
        image = Image.open(io.BytesIO(export.read_bytes(liquid["swatch"]))).convert("RGBA")
        pixels = np.asarray(image, np.float64).reshape(-1, 4) / 255.0
        alpha = pixels[:, 3]
        if alpha.sum() > 0:
            rgb = (pixels[:, :3] * alpha[:, None]).sum(axis=0) / alpha.sum()
            return np.array([*rgb, alpha[alpha > 0].mean()], np.float32)
    fallback = liquid.get("start_color") or (0.3, 0.5, 0.9, 0.8)
    return np.array([as_float(c) for c in fallback], np.float32)


def draw_liquids(export: Export, canvas: Canvas) -> None:
    liquids = export.liquids
    rule = liquids["surface_rule"]
    colours = [swatch_colour(export, liquid) for liquid in liquids["liquids"]]
    fluid = export.fluid
    filled = fluid > 0
    # Surface cell: the cell above is empty and the cell to the left or right is
    # empty. Cells outside the grid count as empty.
    empty = np.pad(~filled, 1, constant_values=True)
    surface = filled & empty[1:-1, 2:] & (empty[:-2, 1:-1] | empty[2:, 1:-1])

    # Particles of one liquid overlap; paint them into one layer, then blend once.
    layer = np.zeros((*canvas.pixels.shape[:2], 4), np.float32)
    cell = as_float(rule["cell_size"])
    for x, y in zip(*np.nonzero(filled), strict=True):
        kind = int(fluid[x, y]) - 1
        if kind >= len(colours):
            continue
        wx, wy = block_to_world(int(x), int(y), export.world)
        height, cy = cell, wy
        if surface[x, y]:
            height, cy = as_float(rule["surface_height"]), wy + as_float(rule["surface_offset_y"])
        px0, py0 = canvas.to_px(wx - cell / 2, cy - height / 2)
        px1, py1 = canvas.to_px(wx + cell / 2, cy + height / 2)
        x0, y0 = max(round(px0), 0), max(round(py0), 0)
        layer[y0 : max(round(py1), 0), x0 : max(round(px1), 0)] = colours[kind]
    canvas.blend(0, 0, layer)


def draw_blocks(export: Export, canvas: Canvas, sprites: Sprites) -> None:
    palette = export.palette
    tiles = []
    for tile in palette["tiles"]:
        asset = palette["tile_assets"].get(tile["asset"]) if tile["asset"] else None
        sprite = sprites.get(asset.get("sprite")) if asset else None
        if sprite is not None:
            sprite = tinted(sprite, asset.get("color") or (1, 1, 1, 1))
        tiles.append(sprite)
    extra = {(r["x"], r["y"]): r["m"] for r in export.tile_xform_extra}
    blocks, xform, scale = export.blocks, export.tile_xform, canvas.scale
    # All cell centres share the same fractional pixel position.
    frac = (0.5 * scale) % 1.0
    grey = np.full((scale, scale, 4), (0.5, 0.5, 0.5, 1.0), np.float32)
    patches: dict[tuple, tuple[np.ndarray, int, int]] = {}
    for x, y in zip(*np.nonzero(blocks), strict=True):
        block, code = int(blocks[x, y]), int(xform[x, y])
        ax, ay = math.floor((x + 0.5) * scale), math.floor((y + 0.5) * scale)
        sprite = tiles[block] if block < len(tiles) else None
        if sprite is None:
            canvas.blend(int(x) * scale, int(y) * scale, grey)
            continue
        matrix = extra.get((int(x), int(y))) if code & XFORM_EXTRA else None
        key = (block, code, tuple(matrix) if matrix else None)
        if key not in patches:
            try:
                linear = decode_xform(code, matrix).astype(np.float64)
                patches[key] = rasterize(sprite, linear, (frac, frac), scale)
            except (ValueError, np.linalg.LinAlgError):
                patches[key] = (grey, -scale // 2, -scale // 2)
        patch, dx, dy = patches[key]
        canvas.blend(ax + dx, ay + dy, patch)


def draw_objects(export: Export, canvas: Canvas, sprites: Sprites) -> None:
    renderers = []
    for obj in export.objects():
        if not obj["active_in_hierarchy"] or obj["category"] not in OBJECT_CATEGORIES:
            continue
        for comp in obj["components"]:
            if (
                comp["type"] == "UnityEngine.SpriteRenderer"
                and comp.get("enabled", True)
                and "$error" not in comp
                and comp.get("sprite")
            ):
                sorting = comp["sorting"]
                renderers.append(
                    (sorting["layer_value"], sorting["order"], len(renderers), obj, comp)
                )
    renderers.sort(key=lambda r: r[:3])
    for *_, obj, comp in renderers:
        sprite = sprites.get(comp["sprite"])
        if sprite is None:
            continue
        sprite = tinted(resized(sprite, comp["draw_mode"], comp.get("size")), comp["color"])
        linear = object_matrix(
            as_float(obj["euler_z"]), obj["lossy_scale"], comp["flip_x"], comp["flip_y"]
        )
        position = [as_float(v) for v in obj["position"]]
        if not np.isfinite(linear).all() or abs(np.linalg.det(linear)) < 1e-9:
            continue
        patch, x0, y0 = rasterize(sprite, linear, canvas.to_px(*position[:2]), canvas.scale)
        canvas.blend(x0, y0, patch)


def render(export: Export, scale: int) -> Image.Image:
    canvas = Canvas(export.world, scale)
    sprites = Sprites(export)
    draw_backgrounds(export, canvas, sprites)
    draw_liquids(export, canvas)
    draw_blocks(export, canvas, sprites)
    draw_objects(export, canvas, sprites)
    return canvas.image()


def main() -> int:
    parser = argparse.ArgumentParser(description="Render a CUWE export to a PNG image.")
    parser.add_argument("export", type=Path, help=".cuwe.zip file or export directory")
    parser.add_argument("out", type=Path, help="output PNG path")
    parser.add_argument("--scale", type=int, default=8, help="pixels per block (default 8)")
    args = parser.parse_args()
    if args.scale < 1:
        parser.error("--scale must be at least 1")
    with open_export(args.export) as export:
        image = render(export, args.scale)
    image.save(args.out)
    print(f"{args.out}: {image.width} x {image.height}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
