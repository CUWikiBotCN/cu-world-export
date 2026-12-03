using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using BepInEx.Bootstrap;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuWorldExport
{
    public static class WorldExporter
    {
        // Natural tile randomisation spreads over 64 frames; waiting a bit longer
        // lets chunks that were just shown finish before the state is read.
        private const int SettleFrames = 70;

        public static bool Busy { get; private set; }
        public static string LastResult { get; private set; }
        public static string LastPath { get; private set; }

        // Entry point for the hotkey and for HotRepl. Returns a status message.
        public static string RequestExport()
        {
            if (Busy)
            {
                return Report("An export is already running.");
            }
            var reason = NotReadyReason();
            if (reason != null)
            {
                return Report("Cannot export: " + reason);
            }
            Plugin.Instance.StartCoroutine(Run());
            return Report("Export started.");
        }

        private static string NotReadyReason()
        {
            var w = WorldGeneration.world;
            if (w == null)
            {
                return "no world (start or continue a run first).";
            }
            if (!w.worldExists || w.generatingWorld)
            {
                return "the world is still generating.";
            }
            if (GlobalDark.main != null && GlobalDark.main.IsDarkening())
            {
                return "the screen is fading (layer change in progress).";
            }
            if (FluidManager.main == null || FluidManager.main.fluid == null)
            {
                return "fluid data is missing.";
            }
            return null;
        }

        private static string Report(string message, float seconds = 8f)
        {
            LastResult = message;
            // Message level: many BepInEx configs only write Message and above to LogOutput.log.
            Plugin.Log.LogMessage(message);
            Plugin.Instance.ShowStatus("[CuWorldExport] " + message, seconds);
            return message;
        }

        // Measure between consecutive coroutine callbacks. The last sample includes
        // closing the archive, which occurs after the manifest timings are recorded.
        private static IEnumerator Run()
        {
            var wall = Stopwatch.StartNew();
            var firstFrame = Time.frameCount;
            var longestFrame = firstFrame;
            long longestTicks = 0;
            float longestUnityDelta = 0f;
            var collections = GC.CollectionCount(0);
            var export = WriteExport();
            while (true)
            {
                var frame = Time.frameCount;
                var start = wall.ElapsedTicks;
                var more = export.MoveNext();
                if (!more && LastPath == null)
                {
                    yield break;
                }
                var elapsed = wall.ElapsedMilliseconds;
                yield return null;
                var ticks = wall.ElapsedTicks - start;
                if (ticks > longestTicks)
                {
                    longestTicks = ticks;
                    longestFrame = frame;
                }
                longestUnityDelta = Math.Max(longestUnityDelta, Time.unscaledDeltaTime);
                if (!more)
                {
                    var longestMs = longestTicks * 1000.0 / Stopwatch.Frequency;
                    Plugin.Log.LogMessage($"F9 frames {firstFrame}-{frame}: longest_frame={longestFrame}, longest_ms={longestMs:F1}, unity_longest_ms={longestUnityDelta * 1000:F1}, request_to_finish_ms={elapsed}, gc0={GC.CollectionCount(0) - collections}");
                    yield break;
                }
            }
        }

        private static IEnumerator WriteExport()
        {
            Busy = true;
            LastPath = null;
            Report("Preparing export…", 30f);
            for (var i = 0; i < SettleFrames; i++)
            {
                yield return null;
            }
            var reason = NotReadyReason();
            if (reason != null)
            {
                Report("Export cancelled: " + reason);
                Busy = false;
                yield break;
            }

            var cfg = Plugin.Instance;
            var world = WorldGeneration.world;
            var stopwatch = Stopwatch.StartNew();
            var ctx = new ExportContext(cfg.MaxCollectionItems.Value, cfg.MaxFieldDepth.Value);
            var baseName = $"{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}-L{world.biomeDepth}-{Sanitize(Title(world))}";
            ExportSink sink = null;
            IEnumerator spriteWriter = null;
            try
            {
                sink = new ExportSink(cfg.ResolveOutputDir(), baseName, cfg.PackZip.Value);
                ctx.Stats["snapshot_frame"] = Time.frameCount;
                var snapshot = Stopwatch.StartNew();
                Snapshot(world, ctx, sink, cfg);
                ctx.Timings["snapshot"] = snapshot.ElapsedMilliseconds;
                spriteWriter = ctx.Sprites.Write(sink, ctx, cfg.IncludeSprites.Value,
                    new SpriteCache(cfg.UseSpriteCache.Value ? SpriteCacheDir(cfg) : null));
            }
            catch (Exception e)
            {
                Fail(sink, e);
                yield break;
            }

            // The snapshot frame ends here. Serialising and compressing the captured data
            // does not need Unity, so it runs on a worker thread while frames continue.
            yield return null;
            ctx.Stats["deferred_start_frame"] = Time.frameCount;
            var deferredWatch = Stopwatch.StartNew();
            var deferred = System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var write in ctx.Deferred)
                {
                    write();
                }
            });
            while (!deferred.IsCompleted)
            {
                yield return null;
            }
            ctx.Deferred.Clear();
            if (deferred.IsFaulted)
            {
                Fail(sink, deferred.Exception?.GetBaseException() ?? new Exception("deferred write failed"));
                yield break;
            }
            ctx.Timings["deferred_write"] = deferredWatch.ElapsedMilliseconds;

            // Sprite pixels are read one texture per frame to avoid a long freeze.
            ctx.Stats["sprites_start_frame"] = Time.frameCount;
            var spriteWatch = Stopwatch.StartNew();
            while (true)
            {
                bool more;
                try
                {
                    more = spriteWriter.MoveNext();
                }
                catch (Exception e)
                {
                    Fail(sink, e);
                    yield break;
                }
                if (!more)
                {
                    break;
                }
                yield return null;
            }

            ctx.Timings["sprites"] = spriteWatch.ElapsedMilliseconds;
            try
            {
                var skipped = ctx.SkippedJson();
                if (ctx.Multiplayer != null && ctx.Multiplayer.Anonymized)
                {
                    ctx.Multiplayer.ReplaceNames(skipped);
                }
                sink.AddJson("skipped.json", skipped);
                stopwatch.Stop();
                sink.Finish(Manifest(ctx, sink, cfg, stopwatch.ElapsedMilliseconds));
                LastPath = sink.FinalPath;
                var errors = ctx.ErrorCount > 0 ? $" ({ctx.ErrorCount} errors, see skipped.json)" : "";
                Report($"Exported to {sink.FinalPath} in {stopwatch.ElapsedMilliseconds} ms{errors}. Phases: {string.Join(", ", ctx.Timings.Select(kv => kv.Key + "=" + kv.Value))}", 15f);
            }
            catch (Exception e)
            {
                Fail(sink, e);
                yield break;
            }
            Busy = false;
        }

        // Everything except sprite pixels is read within one frame, so the files describe one moment.
        private static void Snapshot(WorldGeneration world, ExportContext ctx, ExportSink sink, Plugin cfg)
        {
            var phase = Stopwatch.StartNew();
            void Mark(string name)
            {
                ctx.Timings[name] = phase.ElapsedMilliseconds;
                phase.Restart();
            }

            var ws = new WorldState(world);
            ws.CaptureRandomizeState();
            if (cfg.ForceTileRandomize.Value)
            {
                ws.ComputeRandomize(ctx);
            }
            Mark("randomize_setup");
            var multiplayer = Compat.TogetherCompat.Mod != null
                ? Compat.TogetherCompat.Capture(cfg.AnonymizePlayers.Value, ctx)
                : null;
            ctx.Timings["multiplayer_capture"] = phase.ElapsedMilliseconds;
            ctx.Multiplayer = multiplayer;
            if (cfg.ForceLegIk.Value)
            {
                ctx.ForcedIk = LegSettler.Run(ws, ctx);
            }
            ctx.Timings["leg_settle"] = phase.ElapsedMilliseconds - ctx.Timings["multiplayer_capture"];
            Mark("force_leg_ik");

            var dumpFields = cfg.IncludeComponentFields.Value;
            ctx.Names = new LocalizedNames(ctx);
            var worldJson = ws.WorldJson(ctx, dumpFields);
            worldJson["multiplayer"] = multiplayer != null ? Compat.TogetherCompat.ToJson(multiplayer) : null;
            if (multiplayer?.Role == "client")
            {
                sink.AddJson("sync.json", Compat.TogetherSync.ClientJson(multiplayer));
                ctx.Warnings.Add("Exported as a multiplayer client: only the region around the players matches the host; see sync.json. placements.jsonl comes from the client's own generation.");
            }
            var cells = (long)ws.Width * ws.Height;
            var blocks = ws.BlocksBytes();
            var fluid = ws.FluidBytes();
            ctx.Deferred.Add(() => sink.Add("blocks.u16le.bin", blocks, cells));
            ctx.Deferred.Add(() => sink.Add("fluid.u8.bin", fluid, cells));
            Mark("world_and_grids");

            var extra = new List<JToken>();
            var mismatches = new int[ws.ChunkWidth, ws.ChunkHeight];
            var xform = ws.TileXformBytes(extra, mismatches);
            ctx.Deferred.Add(() => sink.Add("tile_xform.u8.bin", xform, cells));
            sink.AddJsonLines("tile_xform_extra.jsonl", extra);
            var totalMismatch = 0;
            foreach (var m in mismatches)
            {
                totalMismatch += m;
            }
            if (totalMismatch > 0)
            {
                ctx.Warnings.Add($"{totalMismatch} world tiles differ from the block grid (see chunks.json tile_mismatches).");
            }
            var chunks = ws.ChunksJson(ctx, mismatches);
            sink.AddJson("chunks.json", chunks, ((JArray)chunks["chunks"]).Count);
            Mark("tile_xform_and_chunks");

            var palette = ws.PaletteJson(ctx);
            var liquids = ws.LiquidsJson(ctx, sink);
            var mods = new JObject();
            if (Compat.CuCoreLibCompat.Mod != null)
            {
                mods[Compat.CuCoreLibCompat.Source] = Compat.CuCoreLibCompat.CaptureAndTagModEntries(palette, liquids, ctx);
            }
            if (Compat.CustomStructuresCompat.Mod != null)
            {
                mods[Compat.CustomStructuresCompat.Source] = Compat.CustomStructuresCompat.Capture(world, ctx);
            }
            sink.AddJson("mods.json", mods, mods.Count);
            sink.AddJson("liquids.json", liquids, ((JArray)liquids["liquids"]).Count);
            Mark("palette_and_liquids");

            var walker = new ObjectWalker(ctx, ws, dumpFields, multiplayer);
            walker.Walk();
            Mark("object_walk");

            // world.json waits for the walk, which collects the names the objects refer to.
            ctx.Names.AddFluids(fluid, mods);
            worldJson["names"] = ctx.Names.ToJson();
            if (multiplayer != null && multiplayer.Anonymized)
            {
                multiplayer.ReplaceNames(worldJson);
            }
            sink.AddJson("world.json", worldJson);
            // Serialising the objects took about 2 s; it runs on the worker thread later.
            ctx.Deferred.Add(() => sink.AddJsonLines("objects.jsonl", walker.DrainObjectRows()));
            ctx.Deferred.Add(() => sink.AddJsonLines("tilemaps.jsonl", walker.Tilemaps));

            var placements = PlacementLog.Complete ? new List<JObject>(PlacementLog.Entries) : new List<JObject>();
            if (Compat.CustomStructuresCompat.Mod != null)
            {
                placements.AddRange(Compat.CustomStructuresCompat.Placements(world, placements.Count, ctx));
            }
            sink.AddJsonLines("placements.jsonl", placements);
            if (PlacementLog.PatchFailed)
            {
                ctx.Warnings.Add("At least one placement patch failed; placements.jsonl is incomplete.");
            }
            if (PlacementLog.ModHooksMissing.Count > 0)
            {
                ctx.Warnings.Add("placements.jsonl misses placements by mods whose methods changed: " + string.Join(", ", PlacementLog.ModHooksMissing));
            }
            if (!PlacementLog.Complete)
            {
                ctx.Warnings.Add("The plugin was loaded after this layer generated; placements.jsonl is empty.");
            }

            var damage = ws.BlockDamageJson();
            sink.AddJson("overlays/block_damage.json", damage, damage.Count);
            if (world.fungalRainMap != null)
            {
                try
                {
                    sink.Add("overlays/fungal_rain.png", PixelReader.Png(world.fungalRainMap));
                }
                catch (Exception e)
                {
                    ctx.Error("fungalRainMap", "overlay", e);
                }
            }

            // Tile assets register their sprites, so they go before the sprite table is written.
            palette["tile_assets"] = ctx.TileAssets.ToJson();
            sink.AddJson("palette.json", palette, ((JArray)palette["tiles"]).Count);
            var materials = ctx.Materials.ToJson(ctx);
            sink.AddJson("materials.json", materials, materials.Count);
            ctx.Textures.Write(sink, ctx, cfg.IncludeSprites.Value);
            Mark("overlays_assets_materials");
        }

        private static JObject Manifest(ExportContext ctx, ExportSink sink, Plugin cfg, long durationMs)
        {
            var plugins = new JArray();
            foreach (var kv in Chainloader.PluginInfos)
            {
                var meta = kv.Value.Metadata;
                plugins.Add(new JObject
                {
                    ["guid"] = meta.GUID,
                    ["name"] = meta.Name,
                    ["version"] = meta.Version.ToString(),
                    // Unity's == is false for a destroyed plugin, e.g. Casualties Together switched off in its menu.
                    ["active"] = kv.Value.Instance != null,
                });
            }
            return new JObject
            {
                ["format"] = "cuwe",
                ["schema_version"] = 1,
                ["exporter"] = new JObject { ["name"] = Plugin.Name, ["version"] = Plugin.Version },
                ["game"] = new JObject
                {
                    ["product"] = Application.productName,
                    ["version"] = Application.version,
                    ["unity"] = Application.unityVersion,
                },
                ["plugins"] = plugins,
                ["config"] = new JObject
                {
                    ["force_tile_randomize"] = cfg.ForceTileRandomize.Value,
                    ["force_leg_ik"] = cfg.ForceLegIk.Value,
                    ["include_sprites"] = cfg.IncludeSprites.Value,
                    ["include_component_fields"] = cfg.IncludeComponentFields.Value,
                    ["max_collection_items"] = cfg.MaxCollectionItems.Value,
                    ["max_field_depth"] = cfg.MaxFieldDepth.Value,
                    ["use_sprite_cache"] = cfg.UseSpriteCache.Value,
                    ["anonymize_players"] = cfg.AnonymizePlayers.Value,
                    ["pack_zip"] = cfg.PackZip.Value,
                },
                ["created_utc"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                ["duration_ms"] = durationMs,
                ["timings_ms"] = JObject.FromObject(ctx.Timings),
                ["stats"] = JObject.FromObject(ctx.Stats),
                ["placements_complete"] = PlacementLog.Complete && !PlacementLog.PatchFailed && PlacementLog.ModHooksMissing.Count == 0
                    && ctx.Multiplayer?.Role != "client",
                ["warnings"] = new JArray(ctx.Warnings),
                ["files"] = sink.Files,
            };
        }

        // One cache folder per game version and set of loaded plugins, so sprite-replacing
        // mods never share cached pixels with the plain game.
        private static string SpriteCacheDir(Plugin cfg)
        {
            var plugins = string.Join(";", Chainloader.PluginInfos.Values
                .Select(p => p.Metadata.GUID + "@" + p.Metadata.Version).OrderBy(x => x));
            var tag = ExportSink.Sha1Hex(Json.Utf8.GetBytes(plugins)).Substring(0, 12);
            return System.IO.Path.Combine(cfg.ResolveOutputDir(), ".sprite-cache", Sanitize(Application.version) + "-" + tag);
        }

        private static void Fail(ExportSink sink, Exception e)
        {
            Plugin.Log.LogError(e);
            try
            {
                sink?.Abort();
            }
            catch (Exception cleanup)
            {
                Plugin.Log.LogWarning("Could not remove the partial export: " + cleanup.Message);
            }
            Report("Export failed: " + e.GetType().Name + ": " + e.Message, 15f);
            Busy = false;
        }

        private static string Title(WorldGeneration w)
        {
            var titles = w.biomeTitles;
            return titles != null && w.biomeDepth >= 0 && w.biomeDepth < titles.Length ? titles[w.biomeDepth] : "unknown";
        }

        private static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s ?? "")
            {
                sb.Append(char.IsLetterOrDigit(ch) && ch < 128 ? ch : '_');
            }
            var r = sb.ToString().Trim('_');
            return r.Length == 0 ? "layer" : (r.Length > 40 ? r.Substring(0, 40) : r);
        }
    }
}
