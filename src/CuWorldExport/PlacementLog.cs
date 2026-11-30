using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace CuWorldExport
{
    // The game keeps no list of placed structures; only blocks and spawned
    // children remain. These postfixes record placements while a layer generates.
    internal static class PlacementLog
    {
        internal static readonly List<JObject> Entries = new List<JObject>();

        // True once a world started generating after the plugin loaded.
        internal static bool Complete;

        internal static bool PatchFailed;

        internal static readonly List<string> ModHooksMissing = new List<string>();

        internal static void Add(WorldGeneration world, string method, string space, JArray pos, JObject tilemap, string prefab, JObject args)
        {
            Entries.Add(Entry(Entries.Count, method, space, pos, tilemap, prefab, args,
                world != null && world.generatingWorld, world));
        }

        internal static JObject Entry(int seq, string method, string space, JArray pos, JObject tilemap, string prefab, JObject args,
            bool? duringGeneration, WorldGeneration world) => new JObject
        {
            ["seq"] = seq,
            ["method"] = method,
            ["space"] = space,
            ["pos"] = pos,
            ["tilemap"] = tilemap,
            ["prefab"] = prefab,
            ["args"] = args ?? new JObject(),
            ["during_generation"] = duringGeneration,
            ["biome_depth"] = world != null ? world.biomeDepth : -1,
        };

        internal static JObject DescribeTilemap(Tilemap tilemap)
        {
            if (tilemap == null)
            {
                return null;
            }
            var b = tilemap.cellBounds;
            return new JObject
            {
                ["name"] = tilemap.gameObject.name,
                ["root"] = tilemap.transform.root.name,
                ["cell_bounds"] = new JObject
                {
                    ["min"] = Json.Arr(b.xMin, b.yMin, b.zMin),
                    ["size"] = Json.Arr(b.size.x, b.size.y, b.size.z),
                },
            };
        }
    }

    [HarmonyPatch(typeof(WorldGeneration), "GenerateWorld")]
    internal static class GenerateWorldPatch
    {
        private static void Prefix()
        {
            PlacementLog.Entries.Clear();
            PlacementLog.Complete = true;
            if (Compat.TogetherTileSyncLog.State == "installed")
            {
                Compat.TogetherTileSyncLog.Reset();
            }
        }
    }

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateObjectAtPos))]
    internal static class GenerateObjectAtPosPatch
    {
        private static void Postfix(WorldGeneration __instance, Vector2Int pos, Tilemap tilemap, float blockChance, bool genMode)
        {
            PlacementLog.Add(__instance, "GenerateObjectAtPos", "block", Json.Arr(pos.x, pos.y),
                PlacementLog.DescribeTilemap(tilemap), null,
                new JObject { ["blockChance"] = blockChance, ["genMode"] = genMode });
        }
    }

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateObjectAtPosFast))]
    internal static class GenerateObjectAtPosFastPatch
    {
        private static void Postfix(WorldGeneration __instance, Vector2Int pos, Tilemap tilemap)
        {
            PlacementLog.Add(__instance, "GenerateObjectAtPosFast", "block", Json.Arr(pos.x, pos.y),
                PlacementLog.DescribeTilemap(tilemap), null, null);
        }
    }

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateEntityAtPos))]
    internal static class GenerateEntityAtPosPatch
    {
        private static void Postfix(WorldGeneration __instance, Vector2 pos, GameObject basObj)
        {
            PlacementLog.Add(__instance, "GenerateEntityAtPos", "world", Json.Arr(pos.x, pos.y),
                null, basObj != null ? basObj.name : null, null);
        }
    }

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateTree))]
    internal static class GenerateTreePatch
    {
        private static void Postfix(WorldGeneration __instance, Vector2Int pos)
        {
            PlacementLog.Add(__instance, "GenerateTree", "block", Json.Arr(pos.x, pos.y), null, null, null);
        }
    }

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateBigMushroom))]
    internal static class GenerateBigMushroomPatch
    {
        private static void Postfix(WorldGeneration __instance, Vector2Int pos)
        {
            PlacementLog.Add(__instance, "GenerateBigMushroom", "block", Json.Arr(pos.x, pos.y), null, null, null);
        }
    }
}
