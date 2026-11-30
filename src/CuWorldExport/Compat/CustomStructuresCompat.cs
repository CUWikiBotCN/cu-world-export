using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static CuWorldExport.Compat.ModReflection;

namespace CuWorldExport.Compat
{
    // Custom Structures keeps its own record of the current layer: StructureLocations is
    // cleared when a layer generates and refilled on hosts, on multiplayer clients from the
    // host's list, and from QoL saves. Reading it needs no hook, so it also works when
    // CuWorldExport was loaded after the layer generated.
    internal static class CustomStructuresCompat
    {
        internal const string Guid = "com.Jimmyking.morestructures";
        internal const string Source = "custom_structures";
        private const string PlacementMethod = Source + ":StructureLocations";

        private static bool _probed;
        private static ModReflection _mod;
        private static FieldInfo _locations;
        private static FieldInfo _definitions;
        private static FieldInfo _layerSelectionCache;

        internal static ModReflection Mod
        {
            get
            {
                Probe();
                return _mod;
            }
        }

        private static void Probe()
        {
            if (_probed)
            {
                return;
            }
            _probed = true;
            _mod = ForLoadedPlugin(Guid);
            if (_mod == null)
            {
                return;
            }
            var patcher = _mod.FindType("Custom_Structures.WorldGenerationPatcher");
            _locations = _mod.FindStaticField(patcher, "StructureLocations");
            _definitions = _mod.FindStaticField(patcher, "StructureDefinitions");
            _layerSelectionCache = _mod.FindStaticField(patcher, "WorldLayerSelectionCache");
            if (_mod.MissingMembers.Count > 0)
            {
                Plugin.Log.LogWarning("Custom Structures members not found, their data is left out of exports: " + string.Join(", ", _mod.MissingMembers));
            }
        }

        internal static JObject Capture(WorldGeneration world, ExportContext ctx)
        {
            return new JObject
            {
                ["version"] = _mod.Version,
                ["structures"] = ReadSection(ctx, Source, "structures", Structures),
                ["world_layer"] = ReadSection(ctx, Source, "world_layer", () => WorldLayer(world)),
                ["lookups_missing"] = new JArray(_mod.MissingMembers),
            };
        }

        internal static List<JObject> Placements(WorldGeneration world, int firstSeq, ExportContext ctx)
        {
            var list = new List<JObject>();
            if (!(_locations?.GetValue(null) is IDictionary locations))
            {
                return list;
            }
            try
            {
                foreach (DictionaryEntry kv in locations)
                {
                    var id = kv.Key as string;
                    var structure = CompiledStructure(id);
                    foreach (var raw in (IEnumerable)kv.Value)
                    {
                        var pos = (Vector2)raw;
                        list.Add(PlacementLog.Entry(firstSeq + list.Count, PlacementMethod, "world",
                            Json.Arr(pos.x, pos.y), null, id, WidthAndHeight(structure), null, world));
                    }
                }
            }
            catch (System.Exception e)
            {
                ctx.Error("placements.jsonl/" + Source, Source, e);
            }
            return list;
        }

        private static JArray Structures()
        {
            var list = new JArray();
            if (!(_definitions?.GetValue(null) is IDictionary definitions))
            {
                return list;
            }
            foreach (DictionaryEntry kv in definitions)
            {
                var entry = new JObject { ["id"] = kv.Key as string };
                entry.Merge(WidthAndHeight(Member(kv.Value, "CompiledStructure")));
                entry["spawn_counts"] = Member(kv.Value, "SpawnCounts") is int[] counts ? new JArray(counts) : null;
                list.Add(entry);
            }
            return list;
        }

        private static object CompiledStructure(string id)
        {
            if (id == null || !(_definitions?.GetValue(null) is IDictionary definitions) || !definitions.Contains(id))
            {
                return null;
            }
            return Member(definitions[id], "CompiledStructure");
        }

        // The cache key is "<world instance id>:<layer>:<seed>"; a null value means the layer is not replaced.
        private static JToken WorldLayer(WorldGeneration world)
        {
            if (!(_layerSelectionCache?.GetValue(null) is IDictionary cache))
            {
                return JValue.CreateNull();
            }
            var prefix = world.GetInstanceID() + ":" + world.biomeDepth + ":";
            foreach (DictionaryEntry kv in cache)
            {
                if (kv.Value != null && kv.Key is string key && key.StartsWith(prefix))
                {
                    return new JObject
                    {
                        ["title"] = Member(kv.Value, "Title") as string,
                        // A full path would put the player's user name into a shared file.
                        ["source_file"] = Member(kv.Value, "SourceFile") is string file ? System.IO.Path.GetFileName(file) : null,
                    };
                }
            }
            return JValue.CreateNull();
        }
    }
}
