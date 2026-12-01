using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuWorldExport
{
    // The names the game shows for the entities in this export, in the language it runs in.
    // Each (namespace, key) is looked up once and shared by every instance; an instance that
    // shows something else (an item label, a building renamed by a mod) carries its own text.
    // Locale may load the language file, so everything here runs in the snapshot frame.
    internal sealed class LocalizedNames
    {
        private const int MainType = 0;
        private const int BuildingsType = 1;
        private const int OtherType = 3;
        private static readonly string[] Namespaces = { "main", "buildings", "moodles", "other" };

        // FluidManager.LiquidName is a switch over the fluid value; these are its keys in 1.0.2.
        private static readonly Dictionary<int, string> VanillaFluidKeys = new Dictionary<int, string>
        {
            [1] = "water",
            [2] = "lumalgae",
            [3] = "oil",
            [4] = "sap",
            [5] = "dirtywater",
            [6] = "magma",
            [7] = "redsludge",
        };

        // BuildingEntity.Start looks the name up with the id the building has at that moment.
        // Casualties Together changes some ids afterwards (traders become trader1 to trader3),
        // so the id at export is not always the key the shown name came from.
        private static readonly ConditionalWeakTable<BuildingEntity, string> IdAtStart = new ConditionalWeakTable<BuildingEntity, string>();

        internal static void RecordIdAtStart(BuildingEntity __instance)
        {
            IdAtStart.Remove(__instance);
            IdAtStart.Add(__instance, __instance.id);
        }

        private readonly ExportContext _ctx;
        private readonly Dictionary<(int type, string key), JObject> _entries = new Dictionary<(int, string), JObject>();
        private readonly HashSet<(int type, string key)> _referenced = new HashSet<(int, string)>();
        private readonly SortedDictionary<int, JObject> _fluids = new SortedDictionary<int, JObject>();
        private readonly bool _languageLoaded;

        internal LocalizedNames(ExportContext ctx)
        {
            _ctx = ctx;
            _languageLoaded = Locale.currentLang != null;
        }

        internal JObject ItemRef(Item item)
        {
            if (!_languageLoaded || string.IsNullOrEmpty(item.id))
            {
                return null;
            }
            var entry = Entry(MainType, item.id, () =>
                Item.GlobalItems != null && Item.GlobalItems.TryGetValue(item.id, out var info)
                    ? info.fullName
                    : Locale.GetItem(item.id));
            return entry == null ? null : Ref(MainType, item.id, string.IsNullOrEmpty(item.label) ? null : item.label, entry);
        }

        internal JObject BuildingRef(BuildingEntity building)
        {
            if (!_languageLoaded || string.IsNullOrEmpty(building.id))
            {
                return null;
            }
            // fullName is empty until the building's Start has run.
            var shown = string.IsNullOrEmpty(building.fullName) ? null : building.fullName;
            if (shown != null && IdAtStart.TryGetValue(building, out var startId)
                && !string.IsNullOrEmpty(startId) && startId != building.id)
            {
                var startEntry = BuildingEntry(startId);
                if (startEntry != null && (string)startEntry["text"] == shown)
                {
                    var startRef = Ref(BuildingsType, startId, shown, startEntry);
                    startRef["id"] = building.id;
                    return startRef;
                }
            }
            var entry = BuildingEntry(building.id);
            return entry == null ? null : Ref(BuildingsType, building.id, shown, entry);
        }

        private JObject BuildingEntry(string key) => Entry(BuildingsType, key, () => Locale.GetBuilding(key));

        // A reference only when the shown text really is what the key gives, so a title
        // replaced by a mod gets none.
        internal JObject OtherRefIfShown(string key, string shown)
        {
            if (!_languageLoaded || shown == null)
            {
                return null;
            }
            var entry = Entry(OtherType, key, () => Locale.GetOther(key));
            return entry != null && (string)entry["text"] == shown
                ? Ref(OtherType, key, null, entry)
                : null;
        }

        // fluid is FluidManager.fluid copied in memory order, x outer.
        internal void AddFluids(byte[] fluid, JObject mods)
        {
            if (!_languageLoaded || FluidManager.main == null)
            {
                return;
            }
            var height = FluidManager.main.fluid.GetLength(1);
            var firstCell = new Dictionary<int, int>();
            for (var i = 0; i < fluid.Length; i++)
            {
                if (fluid[i] != 0 && !firstCell.ContainsKey(fluid[i]))
                {
                    firstCell[fluid[i]] = i;
                }
            }
            foreach (var kv in firstCell)
            {
                var value = kv.Key;
                try
                {
                    var shown = FluidManager.main.LiquidName(new Vector2Int(kv.Value / height, kv.Value % height)).Item1;
                    if (shown == null)
                    {
                        continue;
                    }
                    var fluidRef = new JObject();
                    if (VanillaFluidKeys.TryGetValue(value, out var key) && OtherRefIfShown(key, shown) is JObject keyRef)
                    {
                        fluidRef["ns"] = keyRef["ns"];
                        fluidRef["key"] = keyRef["key"];
                    }
                    else
                    {
                        fluidRef["ns"] = null;
                        fluidRef["key"] = null;
                        fluidRef["text"] = shown;
                        var modId = ModLiquidId(mods, value);
                        if (modId != null)
                        {
                            fluidRef["mod"] = modId;
                        }
                    }
                    _fluids[value] = fluidRef;
                }
                catch (Exception e)
                {
                    _ctx.Error("fluid " + value, "LocalizedNames", e);
                }
            }
        }

        internal JToken ToJson()
        {
            if (!_languageLoaded)
            {
                return JValue.CreateNull();
            }
            var entries = new JObject();
            foreach (var kv in _entries)
            {
                if (kv.Value == null || !_referenced.Contains(kv.Key))
                {
                    continue;
                }
                var ns = Namespaces[kv.Key.type];
                if (!(entries[ns] is JObject section))
                {
                    section = new JObject();
                    entries[ns] = section;
                }
                section[kv.Key.key] = kv.Value;
            }
            var fluids = new JObject();
            foreach (var kv in _fluids)
            {
                fluids[kv.Key.ToString()] = kv.Value;
            }
            return new JObject
            {
                ["language"] = Locale.currentLangName,
                ["language_name"] = Locale.currentLang.name,
                ["language_version"] = Locale.currentLang.version,
                ["entries"] = entries,
                ["fluids"] = fluids,
            };
        }

        private JObject Entry(int type, string key, Func<string> shownText)
        {
            if (_entries.TryGetValue((type, key), out var cached))
            {
                return cached;
            }
            JObject entry = null;
            try
            {
                var text = shownText() ?? "";
                entry = new JObject { ["text"] = text };
                if (LanguageText(type, key) != text)
                {
                    if (text == key)
                    {
                        entry["missing"] = true;
                    }
                    else
                    {
                        entry["from"] = "mod";
                    }
                }
            }
            catch (Exception e)
            {
                _ctx.Error(Namespaces[type] + ":" + key, "LocalizedNames", e);
            }
            _entries[(type, key)] = entry;
            return entry;
        }

        private JObject Ref(int type, string key, string shown, JObject entry)
        {
            _referenced.Add((type, key));
            var r = new JObject { ["ns"] = Namespaces[type], ["key"] = key };
            if (shown != null && shown != (string)entry["text"])
            {
                r["text"] = shown;
            }
            return r;
        }

        private static string LanguageText(int type, string key)
        {
            var lang = Locale.currentLang;
            var section = type == MainType ? lang.main
                : type == BuildingsType ? lang.buildings
                : type == OtherType ? lang.other
                : lang.moodles;
            return section != null && section.TryGetValue(key, out var text) ? text : null;
        }

        private static string ModLiquidId(JObject mods, int value)
        {
            if (!(mods?[Compat.CuCoreLibCompat.Source]?["liquid_tiles"] is JArray tiles))
            {
                return null;
            }
            foreach (var tile in tiles)
            {
                if ((int?)tile["fluid_value"] == value)
                {
                    return (string)tile["id"];
                }
            }
            return null;
        }
    }
}
