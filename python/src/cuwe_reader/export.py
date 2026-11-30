"""Read access to a CUWE export stored as a ZIP file or as a plain directory."""

from __future__ import annotations

import io
import json
import math
import zipfile
from collections.abc import Iterator
from functools import cached_property
from pathlib import Path
from typing import Any

import numpy as np
from PIL import Image

MANIFEST = "manifest.json"

NON_FINITE = {"NaN": math.nan, "Infinity": math.inf, "-Infinity": -math.inf}


def as_float(value: float | int | str) -> float:
    """Convert a JSON number, or one of the strings used for non-finite floats, to float."""
    if isinstance(value, str):
        if value not in NON_FINITE:
            raise ValueError(f"not a float: {value!r}")
        return NON_FINITE[value]
    return float(value)


def _reject_constant(token: str) -> None:
    # Python accepts bare NaN/Infinity; the format writes them as strings.
    raise ValueError(f"bare {token} is not valid JSON; non-finite floats must be strings")


def loads(data: bytes | str) -> Any:
    """Strict JSON parsing as the format requires."""
    if isinstance(data, bytes):
        data = data.decode("utf-8")
    return json.loads(data, parse_constant=_reject_constant)


def check_relpath(relpath: str) -> str:
    """Reject paths that could leave the export root. Export paths use ``/``."""
    parts = relpath.split("/")
    if not relpath or "\\" in relpath or relpath.startswith("/") or ":" in parts[0]:
        raise ValueError(f"unsafe export path: {relpath!r}")
    if any(part in ("", ".", "..") for part in parts):
        raise ValueError(f"unsafe export path: {relpath!r}")
    return relpath


class _DirSource:
    def __init__(self, root: Path):
        self.root = root

    def read(self, relpath: str) -> bytes:
        return (self.root / relpath).read_bytes()

    def exists(self, relpath: str) -> bool:
        return (self.root / relpath).is_file()

    def names(self) -> list[str]:
        return sorted(
            p.relative_to(self.root).as_posix() for p in self.root.rglob("*") if p.is_file()
        )

    def close(self) -> None:
        pass


class _ZipSource:
    def __init__(self, path: Path):
        self.zip = zipfile.ZipFile(path)
        entries = [n for n in self.zip.namelist() if not n.endswith("/")]
        # The spec does not say whether files sit at the archive root or in one
        # top-level folder, so accept both.
        self.prefix = ""
        if MANIFEST not in entries:
            nested = [n for n in entries if n.count("/") == 1 and n.endswith("/" + MANIFEST)]
            if len(nested) == 1:
                self.prefix = nested[0][: -len(MANIFEST)]
        self._names = sorted(n[len(self.prefix) :] for n in entries if n.startswith(self.prefix))
        self._name_set = set(self._names)

    def read(self, relpath: str) -> bytes:
        if relpath not in self._name_set:
            raise FileNotFoundError(relpath)
        return self.zip.read(self.prefix + relpath)

    def exists(self, relpath: str) -> bool:
        return relpath in self._name_set

    def names(self) -> list[str]:
        return list(self._names)

    def close(self) -> None:
        self.zip.close()


def _parse_jsonl(data: bytes) -> Iterator[dict[str, Any]]:
    for line in data.decode("utf-8").splitlines():
        if line.strip():
            yield loads(line)


class Export:
    """One CUWE export, opened with :func:`open_export`.

    JSON and grid properties read their file on first use and cache the result.
    Grids are read-only NumPy arrays indexed ``[x, y]``. The JSON Lines methods
    (``objects``, ``tilemaps``, ``placements``) read the file again on each call.
    """

    def __init__(self, path: Path, source: _DirSource | _ZipSource):
        self.path = path
        self._source = source

    def __enter__(self) -> Export:
        return self

    def __exit__(self, *exc: object) -> None:
        self.close()

    def __repr__(self) -> str:
        return f"Export({str(self.path)!r})"

    def close(self) -> None:
        self._source.close()

    # Raw access

    def read_bytes(self, relpath: str) -> bytes:
        """Bytes of one file, by its ``/``-separated path inside the export."""
        return self._source.read(check_relpath(relpath))

    def exists(self, relpath: str) -> bool:
        return self._source.exists(check_relpath(relpath))

    def names(self) -> list[str]:
        """Paths of all files in the export, including ``manifest.json``."""
        return self._source.names()

    def read_json(self, relpath: str) -> Any:
        return loads(self.read_bytes(relpath))

    def read_jsonl(self, relpath: str) -> Iterator[dict[str, Any]]:
        return _parse_jsonl(self.read_bytes(relpath))

    # JSON files

    @cached_property
    def manifest(self) -> dict[str, Any]:
        return self.read_json(MANIFEST)

    @cached_property
    def world(self) -> dict[str, Any]:
        return self.read_json("world.json")

    @cached_property
    def chunks(self) -> dict[str, Any]:
        return self.read_json("chunks.json")

    @cached_property
    def palette(self) -> dict[str, Any]:
        return self.read_json("palette.json")

    @cached_property
    def liquids(self) -> dict[str, Any]:
        return self.read_json("liquids.json")

    @property
    def multiplayer(self) -> dict[str, Any] | None:
        """Multiplayer session state, or None for single player and older exports."""
        return self.world.get("multiplayer")

    @cached_property
    def sync(self) -> dict[str, Any] | None:
        """Which parts of a multiplayer client's world match the host; None in other exports."""
        return self.read_json("sync.json") if self.exists("sync.json") else None

    @cached_property
    def mods(self) -> dict[str, Any]:
        """Content registered by mod libraries. Older exports have no mods.json."""
        return self.read_json("mods.json") if self.exists("mods.json") else {}

    @cached_property
    def materials(self) -> dict[str, Any]:
        return self.read_json("materials.json")

    @cached_property
    def sprites(self) -> dict[str, Any]:
        return self.read_json("sprites.json")

    @cached_property
    def block_damage(self) -> list[dict[str, Any]]:
        return self.read_json("overlays/block_damage.json")

    @cached_property
    def skipped(self) -> dict[str, Any]:
        return self.read_json("skipped.json")

    @cached_property
    def tile_xform_extra(self) -> list[dict[str, Any]]:
        return list(self.read_jsonl("tile_xform_extra.jsonl"))

    # Grids

    @property
    def width(self) -> int:
        return int(self.world["size"]["width"])

    @property
    def height(self) -> int:
        return int(self.world["size"]["height"])

    def _grid(self, relpath: str, dtype: str) -> np.ndarray:
        data = self.read_bytes(relpath)
        dt = np.dtype(dtype)
        expected = self.width * self.height * dt.itemsize
        if len(data) != expected:
            raise ValueError(f"{relpath}: {len(data)} bytes, expected {expected}")
        native = dt.newbyteorder("=")
        grid = np.frombuffer(data, dtype=dt).astype(native, copy=False)
        grid = grid.reshape(self.width, self.height)
        grid.flags.writeable = False
        return grid

    @cached_property
    def blocks(self) -> np.ndarray:
        return self._grid("blocks.u16le.bin", "<u2")

    @cached_property
    def fluid(self) -> np.ndarray:
        return self._grid("fluid.u8.bin", "u1")

    @cached_property
    def tile_xform(self) -> np.ndarray:
        return self._grid("tile_xform.u8.bin", "u1")

    # JSON Lines files

    def objects(self) -> Iterator[dict[str, Any]]:
        return self.read_jsonl("objects.jsonl")

    def objects_by_id(self) -> dict[int, dict[str, Any]]:
        """All objects keyed by instance id. Built once and cached."""
        return self._object_index

    @cached_property
    def _object_index(self) -> dict[int, dict[str, Any]]:
        return {obj["id"]: obj for obj in self.objects()}

    def tilemaps(self) -> Iterator[dict[str, Any]]:
        return self.read_jsonl("tilemaps.jsonl")

    def placements(self) -> Iterator[dict[str, Any]]:
        return self.read_jsonl("placements.jsonl")

    # Sprites

    def sprite_image(self, key: str | None) -> Image.Image | None:
        """PNG pixels of a sprite, or None when the key is null, unknown or has no PNG."""
        if key is None:
            return None
        info = self.sprites.get(key)
        if not info or not info.get("png"):
            return None
        image = Image.open(io.BytesIO(self.read_bytes(info["png"])))
        image.load()
        return image


def open_export(path: str | Path) -> Export:
    """Open a ``.cuwe.zip`` file or an export directory."""
    path = Path(path)
    if path.is_dir():
        return Export(path, _DirSource(path))
    if path.is_file():
        return Export(path, _ZipSource(path))
    raise FileNotFoundError(f"no export at {path}")
