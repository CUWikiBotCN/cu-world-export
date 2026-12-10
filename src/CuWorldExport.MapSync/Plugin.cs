using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace CuWorldExport.MapSync
{
    // Optional helper for Casualties Together clients: while the game runs, it asks the host to
    // check the rest of the map block by block, so more of the client's layer matches the host
    // and CuWorldExport can mark it as checked. It changes nothing on the host.
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(TogetherLink.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "cu.worldexport.mapsync";
        public const string Name = "CuWorldExport MapSync";
        public const string Version = "0.1.1";

        internal static ManualLogSource Log;

        internal ConfigEntry<bool> Enabled;
        internal ConfigEntry<float> IntervalSeconds;
        internal ConfigEntry<float> RecheckSeconds;
        internal ConfigEntry<float> MaxFrameMilliseconds;

        private bool _linked;
        private MapSyncer _syncer;

        private void Awake()
        {
            Log = Logger;
            Enabled = Config.Bind("MapSync", "Enabled", false,
                "As a Casualties Together client, ask the host to check the rest of the map in the background. Takes effect after a restart.");
            IntervalSeconds = Config.Bind("MapSync", "IntervalSeconds", 2f,
                "Pause between two regions of 256 by 256 blocks.");
            RecheckSeconds = Config.Bind("MapSync", "RecheckSeconds", 300f,
                "Check a region again after this many seconds, after all unchecked regions.");
            MaxFrameMilliseconds = Config.Bind("MapSync", "MaxFrameMilliseconds", 40f,
                "Wait while a frame takes longer than this.");
            if (!Enabled.Value)
            {
                MapSyncState.State = "off";
            }
        }

        // Linking waits for the first frame: Together switches itself off after loading when
        // the player disabled it in its menu.
        private void Update()
        {
            if (!Enabled.Value)
            {
                return;
            }
            try
            {
                if (!_linked)
                {
                    _linked = true;
                    _syncer = Link();
                }
                if (_syncer == null || _syncer.Stopped)
                {
                    return;
                }
                _syncer.Tick();
            }
            catch (Exception e)
            {
                var inner = e is System.Reflection.TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                MapSyncState.State = "failed: " + inner.GetType().Name + ": " + inner.Message;
                Log.LogWarning("Map sync stopped after an error: " + inner);
                _syncer = null;
            }
        }

        private MapSyncer Link()
        {
            var link = TogetherLink.Find(out var missing);
            if (link == null)
            {
                MapSyncState.State = "stopped: Casualties Together is not active";
                Log.LogInfo("Casualties Together is not active; map sync does nothing.");
                return null;
            }
            if (missing.Count > 0)
            {
                MapSyncState.State = "stopped: Together " + link.Version + " lacks " + string.Join(", ", missing);
                Log.LogWarning("Map sync does not work with Casualties Together " + link.Version + "; not found: " + string.Join(", ", missing));
                return null;
            }
            var harmony = new Harmony(Guid);
            // First, because CUCoreLib's prefix on the same receiver applies the chunk itself
            // (including the UpdateChunkClosest call) and skips the original.
            harmony.Patch(link.ChunkReceiver,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(ChunkReplies), nameof(ChunkReplies.ReceiverPrefix))) { priority = Priority.First },
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(ChunkReplies), nameof(ChunkReplies.ReceiverFinalizer))));
            harmony.Patch(AccessTools.Method(typeof(WorldGeneration), nameof(WorldGeneration.UpdateChunkClosest)),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(ChunkReplies), nameof(ChunkReplies.UpdateChunkClosestPrefix))));
            MapSyncState.State = "waiting";
            Log.LogInfo("Map sync is on (Casualties Together " + link.Version + ").");
            return new MapSyncer(link, this);
        }
    }
}
