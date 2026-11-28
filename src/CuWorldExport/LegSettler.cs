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
    // those handles after setting targets (see below). Only leg state changes;
    // AI, physics and spawning are not touched.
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
                // A creature that never moved still has its leg targets at the leg roots, and
                // its segment positions are the prefab values near the world origin, so the IK
                // would fold every leg towards the origin. In game the legs spread as soon as the
                // creature walks. Lay each leg out straight from the body centre through its root
                // and aim it at 85% of its length in that direction instead.
                Vector2 center = spider.transform.position;
                for (var i = 0; i < spider.legs.Length && i < spider.targets.Length; i++)
                {
                    var leg = spider.legs[i];
                    if (leg == null || leg.segments == null)
                    {
                        continue;
                    }
                    Vector2 root = leg.transform.position;
                    var dir = root - center;
                    dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : (Vector2)leg.transform.right;
                    var along = 0f;
                    foreach (var segment in leg.segments)
                    {
                        along += segment.length;
                        segment.pos = root + dir * along;
                    }
                    var target = root + dir * (leg.maxLength * 0.85f);
                    leg.rootPos = root;
                    leg.targetPos = target;
                    spider.targets[i] = target;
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
