namespace CuWorldExport.MapSync
{
    // Read by CuWorldExport (by reflection) for sync.json.
    public static class MapSyncState
    {
        // Time.realtimeSinceStartup when each sync chunk [x, y] of the current layer was last
        // confirmed to match the host; NaN for never. Null while no layer is tracked.
        public static float[,] ConfirmedAt;

        // off, waiting, running, stopped: <reason>, failed: <error>
        public static string State = "off";

        public static int RegionsRequested;
        public static int ChunksReceived;

        // Calls of Together's host-chunk receiver; differs from ChunksReceived only when the
        // chunk coordinate could not be noted.
        public static int ReceiverCalls;
    }
}
