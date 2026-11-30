using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static CuWorldExport.Compat.ModReflection;

namespace CuWorldExport.Compat
{
    // CUCoreLib's public registry lookups only read dictionaries.
    internal static class CuCoreLibCompat
    {
        internal const string Guid = "net.cucorelib";
        internal const string Source = "cucorelib";

        private static bool _probed;
        private static ModReflection _mod;

        private static MethodInfo _tileIndices;
        private static MethodInfo _tileDefinition;
        private static MethodInfo _tileOwner;
        private static MethodInfo _liquidIsCustom;
        private static MethodInfo _liquidTileId;
        private static MethodInfo _liquidTileInfo;
        private static MethodInfo _liquidColor;
        private static MethodInfo _liquidName;
        private static MethodInfo _buildingIds;
        private static MethodInfo _buildingOwner;
        private static MethodInfo _structureIds;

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

            var tiles = _mod.FindType("CUCoreLib.Registries.TileRegistry");
            _tileIndices = _mod.FindPublicStaticMethod(tiles, "GetRegisteredIndices");
            _tileDefinition = _mod.FindPublicStaticMethod(tiles, "TryGetDefinition", typeof(ushort), AnyType);
            _tileOwner = _mod.FindPublicStaticMethod(tiles, "TryGetOwnerModGuid", typeof(ushort), typeof(string));

            var liquidTiles = _mod.FindType("CUCoreLib.Registries.LiquidTileRegistry");
            _liquidIsCustom = _mod.FindPublicStaticMethod(liquidTiles, "IsCustomWorldByte", typeof(byte));
            _liquidTileId = _mod.FindPublicStaticMethod(liquidTiles, "TryGetTileId", typeof(byte), typeof(string));
            _liquidTileInfo = _mod.FindPublicStaticMethod(liquidTiles, "TryGet", typeof(string), AnyType);
            _liquidColor = _mod.FindPublicStaticMethod(liquidTiles, "TryGetDisplayColor", typeof(byte), typeof(Color));
            _liquidName = _mod.FindPublicStaticMethod(liquidTiles, "TryGetDisplayName", typeof(byte), typeof(string), typeof(string));

            var buildings = _mod.FindType("CUCoreLib.Registries.BuildingEntityRegistry");
            _buildingIds = _mod.FindPublicStaticMethod(buildings, "GetRegisteredIds");
            _buildingOwner = _mod.FindPublicStaticMethod(buildings, "TryGetOwnerModGuid", typeof(string), typeof(string));

            var structures = _mod.FindType("CUCoreLib.Registries.StructureRegistry");
            _structureIds = _mod.FindPublicStaticMethod(structures, "GetRegisteredIds");

            if (_mod.MissingMembers.Count > 0)
            {
                Plugin.Log.LogWarning("CUCoreLib lookups not found, their data is left out of exports: " + string.Join(", ", _mod.MissingMembers));
            }
        }

        internal static JObject CaptureAndTagModEntries(JObject palette, JObject liquids, ExportContext ctx)
        {
            return new JObject
            {
                ["version"] = _mod.Version,
                ["tiles"] = ReadSection(ctx, Source, "tiles", () => Tiles(palette)),
                ["liquid_tiles"] = ReadSection(ctx, Source, "liquid_tiles", () => LiquidTiles(liquids, ctx)),
                ["buildings"] = ReadSection(ctx, Source, "buildings", Buildings),
                ["structures"] = ReadSection(ctx, Source, "structures", () => new JArray(List(_structureIds).Cast<object>().Select(id => id as string))),
                ["lookups_missing"] = new JArray(_mod.MissingMembers),
            };
        }

        private static JArray Tiles(JObject palette)
        {
            var list = new JArray();
            var paletteTiles = palette["tiles"] as JArray;
            foreach (var raw in List(_tileIndices))
            {
                var index = Convert.ToInt32(raw);
                var definition = ArgsIfFound(_tileDefinition, (ushort)index)?[1];
                var id = Member(definition, "ID") as string;
                var owner = ArgsIfFound(_tileOwner, (ushort)index)?[1] as string;
                list.Add(new JObject { ["index"] = index, ["id"] = id, ["owner"] = owner });
                if (paletteTiles != null && index < paletteTiles.Count)
                {
                    paletteTiles[index]["mod"] = new JObject { ["source"] = Source, ["id"] = id, ["owner"] = owner };
                }
            }
            return list;
        }

        private static JArray LiquidTiles(JObject liquids, ExportContext ctx)
        {
            var list = new JArray();
            if (_liquidIsCustom == null || !(liquids["liquids"] is JArray entries))
            {
                return list;
            }
            foreach (var entry in entries.OfType<JObject>())
            {
                var value = (int?)entry["fluid_value"] ?? -1;
                // CUCoreLib also maps the game's own liquids to ids, so TryGetTileId alone does not mean modded.
                if (value < 0 || value > byte.MaxValue || !(bool)_liquidIsCustom.Invoke(null, new object[] { (byte)value }))
                {
                    continue;
                }
                var id = ArgsIfFound(_liquidTileId, (byte)value)?[1] as string;
                if (id == null)
                {
                    continue;
                }
                var tile = new JObject { ["fluid_value"] = value, ["id"] = id };
                var color = ArgsIfFound(_liquidColor, (byte)value);
                tile["display_color"] = color != null ? Json.C((Color)color[1]) : null;
                var name = ArgsIfFound(_liquidName, (byte)value);
                tile["display_name"] = name?[1] as string;
                tile["display_description"] = name?[2] as string;
                var info = ArgsIfFound(_liquidTileInfo, id)?[1];
                if (info != null)
                {
                    tile["visual_sprite"] = ctx.Sprites.Ref(Member(info, "VisualSprite") as Sprite);
                    tile["visual_material"] = ctx.Materials.Ref(Member(info, "VisualMaterial") as Material);
                    tile["info"] = ctx.Fields.DumpFields(info);
                }
                list.Add(tile);
                entry["mod"] = new JObject { ["source"] = Source, ["id"] = id };
            }
            return list;
        }

        private static JArray Buildings()
        {
            var list = new JArray();
            foreach (var raw in List(_buildingIds))
            {
                var id = raw as string;
                list.Add(new JObject { ["id"] = id, ["owner"] = ArgsIfFound(_buildingOwner, id)?[1] as string });
            }
            return list;
        }
    }

    // CUCoreLib writes its structures block by block, bypassing the game methods PlacementLog patches.
    [HarmonyPatch]
    internal static class CuCoreLibStructurePatch
    {
        private static MethodBase _target;

        private static bool Prepare()
        {
            var mod = CuCoreLibCompat.Mod;
            if (mod == null)
            {
                return false;
            }
            var type = mod.FindType("CUCoreLib.Registries.StructureRegistry");
            _target = type == null ? null : AccessTools.Method(type, "PlaceStructure");
            var parameters = _target?.GetParameters();
            if (parameters == null || parameters.Length != 2 || parameters[0].ParameterType != typeof(Vector2))
            {
                Plugin.Log.LogWarning("CUCoreLib StructureRegistry.PlaceStructure(Vector2, definition) not found; placements.jsonl will not list CUCoreLib structures.");
                PlacementLog.ModHooksMissing.Add(CuCoreLibCompat.Source + ":StructureRegistry.PlaceStructure");
                return false;
            }
            return true;
        }

        private static MethodBase TargetMethod() => _target;

        private static void Postfix(object[] __args)
        {
            var pos = (Vector2)__args[0];
            var definition = __args[1];
            var structure = Member(definition, "CompiledStructure");
            PlacementLog.Add(WorldGeneration.world, CuCoreLibCompat.Source + ":StructureRegistry.PlaceStructure", "world",
                Json.Arr(pos.x, pos.y), null, Member(definition, "ID") as string, WidthAndHeight(structure));
        }
    }
}
