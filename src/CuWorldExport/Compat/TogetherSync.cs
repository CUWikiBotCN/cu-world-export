using System;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuWorldExport.Compat
{
    // A Together client sends the hashes of the sync chunks around its player about once a
    // second, and the host answers with the blocks of every chunk that differs. A chunk in
    // that region therefore matched the host right after the check. Together keeps no record
    // of which chunks were checked; this patch does, for the current layer.
    [HarmonyPatch]
    internal static class TogetherTileSyncLog
    {
        internal static int ChunkTiles = 32;
        internal static int Dimension = 32;
        internal static int RegionSize = 8;
        internal static int HalfRegion = 4;

        // Time.realtimeSinceStartup of the last check per sync chunk, NaN for never.
        private static float[,] _lastChecked;
        internal static string State = "not_installed";

        private static MethodBase _target;

        private static bool Prepare()
        {
            var mod = TogetherCompat.Mod;
            if (mod == null)
            {
                return false;
            }
            var type = mod.FindType("Together.WorldChunkSync");
            _target = type == null ? null : AccessTools.Method(type, "TilemapSyncUpdate");
            if (_target == null)
            {
                State = "missing";
                Plugin.Log.LogWarning("Together WorldChunkSync.TilemapSyncUpdate not found; client exports only mark the region around the player as checked.");
                return false;
            }
            ChunkTiles = Constant(type, "SYNCCHUNK_TILESIZE", ChunkTiles);
            Dimension = Constant(type, "SYNCCHUNK_DIMENSION", Dimension);
            RegionSize = Constant(type, "SYNCREGION_SIZE", RegionSize);
            HalfRegion = Constant(type, "HALF_SYNCREGION_SIZE", HalfRegion);
            Reset();
            State = "installed";
            return true;
        }

        private static MethodBase TargetMethod() => _target;

        private static int Constant(Type type, string name, int fallback) =>
            type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetRawConstantValue() is int value
                ? value
                : fallback;

        internal static void Reset()
        {
            _lastChecked = new float[Dimension, Dimension];
            for (var x = 0; x < Dimension; x++)
            {
                for (var y = 0; y < Dimension; y++)
                {
                    _lastChecked[x, y] = float.NaN;
                }
            }
        }

        // Runs on host and client after every call; only a client's call sends hashes.
        private static void Postfix()
        {
            if (State != "installed" || TogetherCompat.Role() != "client" || WorldGeneration.world == null)
            {
                return;
            }
            try
            {
                var region = RegionAround(SyncPosition());
                var now = Time.realtimeSinceStartup;
                for (var x = region.xMin; x < region.xMax; x++)
                {
                    for (var y = region.yMin; y < region.yMax; y++)
                    {
                        _lastChecked[x, y] = now;
                    }
                }
            }
            catch (Exception e)
            {
                State = "failed: " + e.GetType().Name + ": " + e.Message;
                Plugin.Log.LogWarning("Recording Together tile checks stopped: " + e);
            }
        }

        // The position WorldChunkSync.TilemapSyncUpdate uses on a client.
        internal static Vector2 SyncPosition()
        {
            var body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (body != null && body.brainHealth > 0f)
            {
                return body.transform.position;
            }
            return Camera.main != null ? (Vector2)Camera.main.transform.position : Vector2.zero;
        }

        // Mirrors the region WorldChunkSync.TilemapSyncUpdate reports: centred on the sync
        // chunk under the position, one row lower, clamped to the world.
        internal static RectInt RegionAround(Vector2 worldPos)
        {
            var center = SyncChunkAt(worldPos);
            var x0 = Mathf.Clamp(center.x - HalfRegion, 0, Dimension - RegionSize);
            var y0 = Mathf.Clamp(center.y - HalfRegion - 1, 0, Dimension - RegionSize);
            return new RectInt(x0, y0, RegionSize, RegionSize);
        }

        internal static Vector2Int SyncChunkAt(Vector2 worldPos)
        {
            var world = WorldGeneration.world;
            var bx = (int)(worldPos.x + world.halfWidth);
            var by = (int)(worldPos.y + world.halfHeight);
            return new Vector2Int(Mathf.Clamp(bx / ChunkTiles, 0, Dimension - 1), Mathf.Clamp(by / ChunkTiles, 0, Dimension - 1));
        }

        internal static float[,] LastChecked => State == "installed" ? _lastChecked : null;

        // Columns of seconds since each time, null for NaN (never); null without times.
        internal static JToken SecondsAgo(float[,] times)
        {
            if (times == null)
            {
                return JValue.CreateNull();
            }
            var now = Time.realtimeSinceStartup;
            var columns = new JArray();
            for (var x = 0; x < times.GetLength(0); x++)
            {
                var column = new JArray();
                for (var y = 0; y < times.GetLength(1); y++)
                {
                    var t = times[x, y];
                    column.Add(float.IsNaN(t) ? JValue.CreateNull() : (JToken)Math.Round(now - t, 1));
                }
                columns.Add(column);
            }
            return columns;
        }

        // The later of two times per chunk; NaN counts as never.
        internal static float[,] Latest(float[,] a, float[,] b)
        {
            if (a == null || b == null)
            {
                return a ?? b;
            }
            var latest = new float[Dimension, Dimension];
            for (var x = 0; x < Dimension; x++)
            {
                for (var y = 0; y < Dimension; y++)
                {
                    latest[x, y] = float.IsNaN(a[x, y]) ? b[x, y] : float.IsNaN(b[x, y]) ? a[x, y] : Math.Max(a[x, y], b[x, y]);
                }
            }
            return latest;
        }
    }

    internal static class TogetherSync
    {
        // The host sends fluid around every player except its own, to all clients: 3 by 3 sync
        // chunks starting at the chunk half a fluid chunk below and left of the player.
        private const int FluidChunkTiles = 64;

        internal static JObject ClientJson(MultiplayerState state)
        {
            var region = TogetherTileSyncLog.RegionAround(TogetherTileSyncLog.SyncPosition());
            var mapSync = MapSyncCompat.Read();
            var dimension = TogetherTileSyncLog.Dimension;
            var confirmed = mapSync?.ConfirmedAt != null && mapSync.ConfirmedAt.GetLength(0) == dimension && mapSync.ConfirmedAt.GetLength(1) == dimension
                ? mapSync.ConfirmedAt
                : null;
            var fluid = new JArray();
            foreach (var p in state.Players)
            {
                if (p.Host || p.Body == null || p.Body.brainHealth <= 0f)
                {
                    continue;
                }
                var corner = TogetherTileSyncLog.SyncChunkAt((Vector2)p.Body.transform.position - Vector2.one * (FluidChunkTiles * 0.5f));
                var x1 = Mathf.Min(corner.x + 3, TogetherTileSyncLog.Dimension);
                var y1 = Mathf.Min(corner.y + 3, TogetherTileSyncLog.Dimension);
                fluid.Add(new JObject
                {
                    ["player"] = p.Index,
                    ["chunks"] = Rect(corner.x, corner.y, x1 - corner.x, y1 - corner.y),
                });
            }
            return new JObject
            {
                ["role"] = state.Role,
                ["sync_chunk_tiles"] = TogetherTileSyncLog.ChunkTiles,
                ["grid"] = Json.Arr(TogetherTileSyncLog.Dimension, TogetherTileSyncLog.Dimension),
                ["tiles"] = new JObject
                {
                    ["log"] = TogetherTileSyncLog.State,
                    ["region_now"] = Rect(region.x, region.y, region.width, region.height),
                    ["checked_seconds_ago"] = TogetherTileSyncLog.SecondsAgo(TogetherTileSyncLog.Latest(TogetherTileSyncLog.LastChecked, confirmed)),
                    ["map_sync"] = mapSync != null ? MapSyncCompat.ToJson(mapSync, TogetherTileSyncLog.SecondsAgo(confirmed)) : null,
                },
                ["fluid"] = new JObject { ["regions"] = fluid },
            };
        }

        private static JObject Rect(int x, int y, int w, int h) => new JObject
        {
            ["x"] = x,
            ["y"] = y,
            ["w"] = w,
            ["h"] = h,
        };
    }
}
