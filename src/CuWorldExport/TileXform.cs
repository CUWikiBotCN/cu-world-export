using UnityEngine;

namespace CuWorldExport
{
    // Encodes a tile matrix as R(q) * diag(f, 1); see docs/format.md.
    internal static class TileXform
    {
        internal const byte Mirror = 1 << 2;
        internal const byte Nonstandard = 1 << 7;

        private const float Eps = 1e-3f;

        // Second column of R(q) is (-sin, cos).
        private static readonly int[] Sin = { 0, 1, 0, -1 };
        private static readonly int[] Cos = { 1, 0, -1, 0 };

        internal static byte Encode(Matrix4x4 m)
        {
            if (!Near(m.m02, 0) || !Near(m.m12, 0) || !Near(m.m20, 0) || !Near(m.m21, 0) || !Near(m.m22, 1) ||
                !Near(m.m03, 0) || !Near(m.m13, 0) || !Near(m.m23, 0) ||
                !Near(m.m30, 0) || !Near(m.m31, 0) || !Near(m.m32, 0) || !Near(m.m33, 1))
            {
                return Nonstandard;
            }
            for (var q = 0; q < 4; q++)
            {
                if (!Near(m.m01, -Sin[q]) || !Near(m.m11, Cos[q]))
                {
                    continue;
                }
                if (Near(m.m00, Cos[q]) && Near(m.m10, Sin[q]))
                {
                    return (byte)q;
                }
                if (Near(m.m00, -Cos[q]) && Near(m.m10, -Sin[q]))
                {
                    return (byte)(q | Mirror);
                }
            }
            return Nonstandard;
        }

        private static bool Near(float a, float b) => Mathf.Abs(a - b) < Eps;
    }
}
