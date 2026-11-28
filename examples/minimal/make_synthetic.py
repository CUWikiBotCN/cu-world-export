"""Write a synthetic, spec-conformant CUWE export.

The export has 2 x 2 chunks of 64 blocks (128 x 128 blocks), procedurally
drawn sprites and every field of docs/format.md. It is deterministic, so it
can serve as a reference fixture. The content comes from cuwe_reader.testing,
which the reader tests use too.

Usage: make_synthetic.py [out_path] [--dir]
"""

from __future__ import annotations

import argparse
import sys
from pathlib import Path

from cuwe_reader.testing import DEFAULT_NAME, make_synthetic


def main() -> int:
    parser = argparse.ArgumentParser(description="Write a synthetic CUWE export.")
    parser.add_argument(
        "out_path",
        nargs="?",
        type=Path,
        help=f"output path (default: {DEFAULT_NAME}, without .zip for --dir)",
    )
    parser.add_argument("--dir", action="store_true", help="write a plain directory, not a ZIP")
    args = parser.parse_args()
    out = args.out_path or Path(DEFAULT_NAME.removesuffix(".zip") if args.dir else DEFAULT_NAME)
    make_synthetic(out, as_dir=args.dir)
    print(out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
