import numpy as np
import pytest

from cuwe_reader import block_to_world, decode_xform, world_to_block

WORLD = {"size": {"width": 128, "height": 96, "half_width": 64, "half_height": 48}}

# R(q) @ diag(f, 1), written out by hand.
EXPECTED = {
    0: [[1, 0], [0, 1]],
    1: [[0, -1], [1, 0]],
    2: [[-1, 0], [0, -1]],
    3: [[0, 1], [-1, 0]],
    4: [[-1, 0], [0, 1]],
    5: [[0, -1], [-1, 0]],
    6: [[1, 0], [0, -1]],
    7: [[0, 1], [1, 0]],
}


@pytest.mark.parametrize("code", range(8))
def test_decode_xform_dihedral(code):
    matrix = decode_xform(code)
    assert np.issubdtype(matrix.dtype, np.integer)
    np.testing.assert_array_equal(matrix, EXPECTED[code])
    assert round(np.linalg.det(matrix)) == (1 if code < 4 else -1)


def test_decode_xform_directions():
    # One quarter turn counter-clockwise maps +x to +y.
    np.testing.assert_array_equal(decode_xform(1) @ [1, 0], [0, 1])
    # Mirroring negates x before the rotation.
    np.testing.assert_array_equal(decode_xform(5) @ [1, 0], decode_xform(1) @ [-1, 0])
    # Flip X + flip Y is a half turn without bit 2.
    np.testing.assert_array_equal(decode_xform(2), -np.eye(2))
    assert len({decode_xform(c).tobytes() for c in range(8)}) == 8


def test_decode_xform_extra():
    m = [0.5, 0.25, 0.0, 0.0, -0.25, 2.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 3.0, 4.0, 0.0, 1.0]
    expected = [[0.5, -0.25], [0.25, 2.0]]
    np.testing.assert_allclose(decode_xform(0x80, m), expected)
    np.testing.assert_allclose(decode_xform(0x80, {"x": 1, "y": 2, "m": m}), expected)
    with pytest.raises(ValueError):
        decode_xform(0x80)
    with pytest.raises(ValueError):
        decode_xform(0x80, m[:4])
    with pytest.raises(ValueError):
        decode_xform(256)


def test_block_to_world():
    assert block_to_world(0, 0, WORLD) == (-63.5, -47.5)
    assert block_to_world(127, 95, WORLD) == (63.5, 47.5)
    wx, wy = block_to_world(np.array([0, 64]), np.array([0, 48]), WORLD)
    np.testing.assert_array_equal(wx, [-63.5, 0.5])
    np.testing.assert_array_equal(wy, [-47.5, 0.5])


def test_world_to_block():
    assert world_to_block(-63.5, -47.5, WORLD) == (0, 0)
    assert world_to_block(-64.0, -48.0, WORLD) == (0, 0)
    assert world_to_block(63.999, 47.999, WORLD) == (127, 95)
    assert world_to_block(-64.001, 0.0, WORLD) == (-1, 48)
    result = world_to_block(-63.5, -47.5, WORLD)
    assert all(type(v) is int for v in result)


def test_round_trip_arrays():
    xs, ys = np.meshgrid(np.arange(128), np.arange(96), indexing="ij")
    bx, by = world_to_block(*block_to_world(xs, ys, WORLD), WORLD)
    np.testing.assert_array_equal(bx, xs)
    np.testing.assert_array_equal(by, ys)
