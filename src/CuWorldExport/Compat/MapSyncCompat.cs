using Newtonsoft.Json.Linq;
using static CuWorldExport.Compat.ModReflection;

namespace CuWorldExport.Compat
{
    // CuWorldExport.MapSync, the optional client helper shipped with the exporter, asks the
    // host to check regions away from the player and records which sync chunks it confirmed.
    internal static class MapSyncCompat
    {
        internal const string Guid = "cu.worldexport.mapsync";

        internal sealed class Snapshot
        {
            internal string Version;
            internal string State;
            internal int RegionsRequested;
            internal int ChunksReceived;
            internal float[,] ConfirmedAt;
            internal JArray LookupsMissing;
        }

        internal static Snapshot Read()
        {
            var mod = ForLoadedPlugin(Guid);
            if (mod == null)
            {
                return null;
            }
            var type = mod.FindType("CuWorldExport.MapSync.MapSyncState");
            var snapshot = new Snapshot
            {
                Version = mod.Version,
                State = mod.FindStaticField(type, "State")?.GetValue(null) as string,
                RegionsRequested = mod.FindStaticField(type, "RegionsRequested")?.GetValue(null) is int r ? r : 0,
                ChunksReceived = mod.FindStaticField(type, "ChunksReceived")?.GetValue(null) is int c ? c : 0,
                ConfirmedAt = mod.FindStaticField(type, "ConfirmedAt")?.GetValue(null) as float[,],
            };
            snapshot.LookupsMissing = new JArray(mod.MissingMembers);
            return snapshot;
        }

        internal static JObject ToJson(Snapshot snapshot, JToken confirmedSecondsAgo) => new JObject
        {
            ["version"] = snapshot.Version,
            ["state"] = snapshot.State,
            ["regions_requested"] = snapshot.RegionsRequested,
            ["chunks_received"] = snapshot.ChunksReceived,
            ["confirmed_seconds_ago"] = confirmedSecondsAgo,
            ["lookups_missing"] = snapshot.LookupsMissing,
        };
    }
}
