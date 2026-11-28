using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CuWorldExport
{
    // Creature legs (IKHandle) only update in active chunks, so far legs stay
    // collapsed at their spawn point. This runs the game's own leg update for
    // those handles, after setting the targets the owning script would set.
    // Only leg state changes; AI, physics and spawning are not touched.
    internal static class LegSettler
    {
        private const int Frames = 60;

        private static readonly MethodInfo IkUpdate = AccessTools.Method(typeof(IKHandle), "Update");

        internal static HashSet<int> Run(WorldState ws, ExportContext ctx)
        {
            var forced = new HashSet<int>();
            foreach (var spider in Object.FindObjectsOfType<SpiderHandler>())
            {
                if (IsActive(ws, spider.transform) || spider.legs == null || spider.targets == null)
                {
                    continue;
                }
                // Same as SpiderHandler.Update for a creature that has not moved.
                for (var i = 0; i < spider.legs.Length && i < spider.targets.Length; i++)
                {
                    var leg = spider.legs[i];
                    if (leg == null)
                    {
                        continue;
                    }
                    leg.rootPos = leg.transform.position;
                    leg.targetPos = spider.targets[i];
                }
            }
            foreach (var plant in Object.FindObjectsOfType<GrabberPlant>())
            {
                var ik = plant.GetComponent<IKHandle>();
                if (ik != null && !IsActive(ws, plant.transform))
                {
                    // GrabberPlant.Update aims the tip at tipPos when it holds nothing.
                    ik.targetPos = plant.tipPos;
                }
            }
            foreach (var ik in Object.FindObjectsOfType<IKHandle>())
            {
                if (ik.alwaysUpdate || ik.doPos || ik.lineRenderer == null || IsActive(ws, ik.transform))
                {
                    continue;
                }
                try
                {
                    ik.alwaysUpdate = true;
                    for (var f = 0; f < Frames; f++)
                    {
                        IkUpdate.Invoke(ik, null);
                    }
                    forced.Add(ik.gameObject.GetInstanceID());
                }
                catch (Exception e)
                {
                    ctx.Error(ik.name, "IKHandle.Update", e);
                }
                finally
                {
                    ik.alwaysUpdate = false;
                }
            }
            return forced;
        }

        private static bool IsActive(WorldState ws, Transform t)
        {
            var chunk = ws.ChunkAt(t.position);
            return chunk.HasValue && ws.ChunkRendererEnabled(chunk.Value);
        }
    }
}
