using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CuWorldExport
{
    // Creature legs (IKHandle) only update in active chunks, so far legs stay
    // collapsed at their spawn point. This runs the game's IK step for those
    // handles after setting targets (see below). Only leg state and the
    // GrabberPlant tip change; AI, physics and spawning are not touched.
    internal static class LegSettler
    {
        private const int Frames = 60;

        // GrabberPlant tips wander for PlantFrames steps of PlantDt (15 s) before export.
        // Each step costs two Physics2D queries; 1800 steps of 1/60 s took about 4.3 s
        // for 67 plants (rounds 7 and 8), so the walk uses coarser steps.
        private const int PlantFrames = 300;
        private const float PlantDt = 0.05f;

        private static readonly FieldInfo PlantNoise = AccessTools.Field(typeof(GrabberPlant), "moveNoise");
        private static readonly FieldInfo PlantOffset = AccessTools.Field(typeof(GrabberPlant), "randOffset");

        internal static HashSet<int> Run(WorldState ws, ExportContext ctx)
        {
            var forced = new HashSet<int>();
            foreach (var spider in Object.FindObjectsOfType<SpiderHandler>(true))
            {
                if (!NeedsSettling(ws, ctx, spider.transform) || spider.legs == null || spider.targets == null)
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
            var plants = new HashSet<IKHandle>();
            foreach (var plant in Object.FindObjectsOfType<GrabberPlant>(true))
            {
                var ik = plant.GetComponent<IKHandle>();
                if (ik == null || ik.lineRenderer == null || !NeedsSettling(ws, ctx, plant.transform))
                {
                    continue;
                }
                try
                {
                    WanderPlant(plant, ik);
                    plants.Add(ik);
                    forced.Add(ik.gameObject.GetInstanceID());
                }
                catch (Exception e)
                {
                    ctx.Error(plant.name, "GrabberPlant tip", e);
                }
            }
            foreach (var ik in Object.FindObjectsOfType<IKHandle>(true))
            {
                if (plants.Contains(ik) || ik.alwaysUpdate || ik.doPos || ik.lineRenderer == null
                    || !NeedsSettling(ws, ctx, ik.transform))
                {
                    continue;
                }
                try
                {
                    for (var f = 0; f < Frames; f++)
                    {
                        ik.UpdateIK();
                    }
                    WriteLine(ik);
                    forced.Add(ik.gameObject.GetInstanceID());
                }
                catch (Exception e)
                {
                    ctx.Error(ik.name, "IKHandle.UpdateIK", e);
                }
            }
            return forced;
        }

        // A far GrabberPlant never ran Update, so its tip is still at Vector2.up, and the IK
        // folds the whole tentacle next to the root. This repeats the tip walk of
        // GrabberPlant.Update (holding nothing, time scale 1) with the plant's own noise and
        // offset, and runs the IK every step, so the tentacle takes the curled pose it has
        // in game. Ground checks use read-only Physics2D queries. The LineRenderer is written
        // once at the end.
        private static void WanderPlant(GrabberPlant plant, IKHandle ik)
        {
            var noise = (FastNoiseLite)PlantNoise.GetValue(plant);
            var offset = (float)PlantOffset.GetValue(plant);
            if (noise == null)
            {
                throw new InvalidOperationException("GrabberPlant.Start has not run");
            }
            var ground = LayerMask.GetMask("Ground");
            var tip = plant.tipPos;
            for (var f = 0; f < PlantFrames; f++)
            {
                var t = f * PlantDt;
                var step = new Vector2(noise.GetNoise((t + offset) * 60f, 0f), noise.GetNoise(t * 60f, 500f))
                    * PlantDt * 18f * Mathf.Sin((t + offset) * 1.75f);
                var hit = Physics2D.Raycast(plant.transform.TransformPoint(tip), step.normalized, 2f, ground);
                if (hit)
                {
                    step += step.magnitude * hit.normal;
                }
                tip += step;
                if (tip.magnitude > ik.maxLength)
                {
                    tip = Vector2.ClampMagnitude(tip, ik.maxLength);
                }
                if (tip.y < 0f)
                {
                    tip.y = 0f;
                }
                ik.targetPos = tip;
                if (Physics2D.OverlapPoint(plant.transform.TransformPoint(tip), ground))
                {
                    tip = Vector2.Lerp(tip, Vector2.up * 2f, PlantDt * 2f);
                }
                ik.UpdateIK();
            }
            plant.tipPos = tip;
            WriteLine(ik);
        }

        // What IKHandle.Update writes after its IK step. Calling Update itself would also run
        // other mods' patches on it; Casualties Together 5.5.5 skipped it outside the local
        // player's chunks, which left every forced line on one point.
        private static void WriteLine(IKHandle ik)
        {
            ik.lineRenderer.SetPosition(0, ik.rootPos);
            for (var i = 0; i < ik.segments.Count; i++)
            {
                var pos = ik.segments[i].pos;
                ik.lineRenderer.SetPosition(i + 1, new Vector3(pos.x, pos.y, -i * 0.02f));
            }
        }

        // Objects that a mod switched off far from the players (Casualties Together) never
        // update either. Other inactive objects, such as templates, are left alone.
        private static bool NeedsSettling(WorldState ws, ExportContext ctx, Transform t)
        {
            var chunk = ws.ChunkAt(t.position);
            if (chunk.HasValue && ws.ChunkRendererEnabled(chunk.Value))
            {
                return false;
            }
            return t.gameObject.activeInHierarchy || (ctx.Multiplayer != null && ctx.Multiplayer.SwitchedOffOnlyByMods(t));
        }
    }
}
