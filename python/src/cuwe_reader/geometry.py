"""Tile orientation codes and block/world coordinate conversion."""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from typing import Any

import numpy as np

XFORM_QUARTER_MASK = 0x03
XFORM_MIRROR = 0x04
XFORM_EXTRA = 0x80
XFORM_RESERVED = 0x78

# R(q) for q quarter turns counter-clockwise.
_ROTATIONS = (
    np.array([[1, 0], [0, 1]], dtype=np.int8),
    np.array([[0, -1], [1, 0]], dtype=np.int8),
    np.array([[-1, 0], [0, -1]], dtype=np.int8),
    np.array([[0, 1], [-1, 0]], dtype=np.int8),
)
_MIRROR_X = np.array([[-1, 0], [0, 1]], dtype=np.int8)


def decode_xform(code: int, extra: Sequence[float] | Mapping[str, Any] | None = None) -> np.ndarray:
    """Return the 2x2 linear part of a tile transform code.

    For codes without bit 7 the result is an integer matrix ``R(q) @ diag(f, 1)``.
    With bit 7 set, ``extra`` must hold the 16 column-major floats of the 4x4
    matrix (a ``tile_xform_extra.jsonl`` record is accepted too) and the result
    is a float matrix. Translation is not part of the result. Reserved bits 3-6
    are ignored.
    """
    code = int(code)
    if not 0 <= code <= 0xFF:
        raise ValueError(f"xform code out of range: {code}")
    if code & XFORM_EXTRA:
        if extra is None:
            raise ValueError("xform code has bit 7 set but no extra matrix was given")
        values = extra["m"] if isinstance(extra, Mapping) else extra
        if len(values) != 16:
            raise ValueError(f"extra matrix needs 16 floats, got {len(values)}")
        m = [float(v) for v in values]
        return np.array([[m[0], m[4]], [m[1], m[5]]], dtype=np.float64)
    matrix = _ROTATIONS[code & XFORM_QUARTER_MASK]
    if code & XFORM_MIRROR:
        matrix = matrix @ _MIRROR_X
    return matrix.astype(np.int64)


def _half_size(world: Mapping[str, Any]) -> tuple[float, float]:
    size = world["size"]
    return size["half_width"], size["half_height"]


def block_to_world(x, y, world: Mapping[str, Any]):
    """World position of the centre of block ``(x, y)``. ``world`` is the world.json object.

    Works with scalars and NumPy arrays.
    """
    half_width, half_height = _half_size(world)
    return x - half_width + 0.5, y - half_height + 0.5


def world_to_block(wx, wy, world: Mapping[str, Any]):
    """Block that contains world point ``(wx, wy)``. The result can be outside the grid.

    Scalars give Python ints; arrays give integer arrays.
    """
    half_width, half_height = _half_size(world)
    bx = np.floor(np.asarray(wx, dtype=np.float64) + half_width).astype(np.int64)
    by = np.floor(np.asarray(wy, dtype=np.float64) + half_height).astype(np.int64)
    if bx.ndim == 0 and by.ndim == 0:
        return int(bx), int(by)
    return bx, by
