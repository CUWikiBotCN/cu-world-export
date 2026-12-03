using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace CuWorldExport
{
    [BepInPlugin(Guid, Name, Version)]
    // Soft: only makes CUCoreLib load first, so Compat can see it. It is not required.
    [BepInDependency(Compat.CuCoreLibCompat.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "cu.worldexport";
        public const string Name = "CuWorldExport";
        public const string Version = "0.3.4";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        internal ConfigEntry<KeyboardShortcut> Hotkey;
        internal ConfigEntry<string> OutputDir;
        internal ConfigEntry<bool> PackZip;
        internal ConfigEntry<bool> ForceTileRandomize;
        internal ConfigEntry<bool> ForceLegIk;
        internal ConfigEntry<bool> IncludeSprites;
        internal ConfigEntry<bool> IncludeComponentFields;
        internal ConfigEntry<bool> UseSpriteCache;
        internal ConfigEntry<bool> AnonymizePlayers;
        internal ConfigEntry<int> MaxCollectionItems;
        internal ConfigEntry<int> MaxFieldDepth;

        private string _status;
        private float _statusUntil;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            Hotkey = Config.Bind("General", "Hotkey", new KeyboardShortcut(KeyCode.F9),
                "Starts an export of the current layer.");
            OutputDir = Config.Bind("General", "OutputDir", "",
                "Output folder. Empty means <game folder>/CUWorldExport.");
            PackZip = Config.Bind("General", "PackZip", true,
                "Write one .cuwe.zip file. False writes a plain folder.");
            ForceTileRandomize = Config.Bind("Export", "ForceTileRandomize", true,
                "For chunks the game never showed, compute tile orientations with the game's own algorithm (written to the export only; the game is not changed).");
            ForceLegIk = Config.Bind("Export", "ForceLegIk", true,
                "Run the game's leg IK for creatures and grabber plants in chunks that were never on screen, so their legs and tentacles are not collapsed.");
            IncludeSprites = Config.Bind("Export", "IncludeSprites", true,
                "Write the pixels of every referenced sprite as PNG.");
            UseSpriteCache = Config.Bind("Export", "UseSpriteCache", true,
                "Keep sprite PNGs in <OutputDir>/.sprite-cache and reuse them, so only new sprites are read from the GPU.");
            AnonymizePlayers = Config.Bind("Export", "AnonymizePlayers", false,
                "In multiplayer, write Player 1, Player 2, ... instead of player names.");
            IncludeComponentFields = Config.Bind("Export", "IncludeComponentFields", true,
                "Dump all fields of game components by reflection.");
            MaxCollectionItems = Config.Bind("Export", "MaxCollectionItems", 4096,
                "Longer arrays and lists in field dumps are truncated.");
            MaxFieldDepth = Config.Bind("Export", "MaxFieldDepth", 3,
                "Nesting depth for plain C# objects in field dumps.");

            var harmony = new Harmony(Guid);
            PatchEach(harmony);
            PatchBuildingStart(harmony);
            Log.LogMessage($"{Name} {Version} loaded. Press {Hotkey.Value} in a generated layer to export.");
        }

        // Patches one class at a time: a failed placement hook must not disable exports.
        private static void PatchEach(Harmony harmony)
        {
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0)
                {
                    continue;
                }
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                }
                catch (System.Exception e)
                {
                    PlacementLog.PatchFailed = true;
                    Log.LogError($"Patch {type.Name} failed; placements.jsonl will be incomplete. {e}");
                }
            }
        }

        // Last among prefixes, so it sees the id the original Start will look the name up with.
        private static void PatchBuildingStart(Harmony harmony)
        {
            try
            {
                harmony.Patch(AccessTools.Method(typeof(BuildingEntity), "Start"),
                    prefix: new HarmonyMethod(typeof(LocalizedNames), nameof(LocalizedNames.RecordIdAtStart)) { priority = Priority.Last });
            }
            catch (System.Exception e)
            {
                Log.LogWarning($"Could not watch BuildingEntity.Start; name_ref keys of buildings whose id a mod changed will be their new id. {e}");
            }
        }

        private void Update()
        {
            if (Hotkey.Value.IsDown())
            {
                WorldExporter.RequestExport();
            }
        }

        private void OnGUI()
        {
            if (_status == null || Time.unscaledTime > _statusUntil)
            {
                return;
            }
            var style = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.MiddleLeft, wordWrap = true };
            GUI.Box(new Rect(10, 10, Mathf.Min(900, Screen.width - 20), 60), _status, style);
        }

        internal void ShowStatus(string message, float seconds = 8f)
        {
            _status = message;
            _statusUntil = Time.unscaledTime + seconds;
        }

        internal string ResolveOutputDir()
        {
            var dir = OutputDir.Value;
            if (string.IsNullOrWhiteSpace(dir))
            {
                dir = Path.Combine(Paths.GameRootPath, "CUWorldExport");
            }
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
