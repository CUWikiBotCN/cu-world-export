using UnityEngine;

namespace CuWorldExport.MapSync
{
    // Notes which sync chunks the host sent. Whoever handles Together's host-chunk receiver
    // (Together itself, or CUCoreLib's prefix that replaces it and reads the message first)
    // writes the blocks and then calls WorldGeneration.UpdateChunkClosest with the chunk's
    // first block, so the coordinate is taken from that call while the receiver runs.
    internal static class ChunkReplies
    {
        internal static float[,] ReceivedAt;
        internal static float LastAnyAt = float.NegativeInfinity;

        private static int _chunkTiles;
        private static bool _inReceiver;

        internal static void Reset(int dimension, int chunkTiles)
        {
            _chunkTiles = chunkTiles;
            ReceivedAt = new float[dimension, dimension];
            for (var x = 0; x < dimension; x++)
            {
                for (var y = 0; y < dimension; y++)
                {
                    ReceivedAt[x, y] = float.NegativeInfinity;
                }
            }
        }

        internal static void ReceiverPrefix()
        {
            _inReceiver = true;
            MapSyncState.ReceiverCalls++;
        }

        internal static void ReceiverFinalizer()
        {
            _inReceiver = false;
        }

        internal static void UpdateChunkClosestPrefix(Vector2Int pos)
        {
            if (!_inReceiver || ReceivedAt == null || _chunkTiles <= 0)
            {
                return;
            }
            var x = pos.x / _chunkTiles;
            var y = pos.y / _chunkTiles;
            if (x < 0 || y < 0 || x >= ReceivedAt.GetLength(0) || y >= ReceivedAt.GetLength(1))
            {
                return;
            }
            var now = Time.realtimeSinceStartup;
            ReceivedAt[x, y] = now;
            LastAnyAt = now;
            MapSyncState.ChunksReceived++;
        }
    }
}
