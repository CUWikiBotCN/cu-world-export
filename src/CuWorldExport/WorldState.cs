using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace CuWorldExport
{
    // Access to WorldGeneration internals and the grid-shaped export files.
    internal sealed class WorldState
    {
        private static readonly AccessTools.FieldRef<WorldGeneration, ushort[,]> BlocksRef =
            AccessTools.FieldRefAccess<WorldGeneration, ushort[,]>("worldBlocks");
        private static readonly AccessTools.FieldRef<WorldGeneration, Tilemap[,]> ChunksRef =
            AccessTools.FieldRefAccess<WorldGeneration, Tilemap[,]>("chunks");
        private static readonly AccessTools.FieldRef<WorldGeneration, ChunkScript[,]> ChunkScriptsRef =
            AccessTools.FieldRefAccess<WorldGeneration, ChunkScript[,]>("chunkScripts");
        private static readonly AccessTools.FieldRef<WorldGeneration, Transform> ChipRef =
            AccessTools.FieldRefAccess<WorldGeneration, Transform>("chip");
        private static readonly AccessTools.FieldRef<ChunkScript, bool> HasRandomizedRef =
            AccessTools.FieldRefAccess<ChunkScript, bool>("hasRandomized");
        private static readonly System.Reflection.MethodInfo RandomizeTilesMethod =
            AccessTools.Method(typeof(ChunkScript), "RandomizeTiles");
        private static readonly AccessTools.FieldRef<FluidManager, List<ParticleSystem>> LiquidParticlesRef =
            AccessTools.FieldRefAccess<FluidManager, List<ParticleSystem>>("liquidParticles");

        internal readonly WorldGeneration World;
        internal readonly int Width;
        internal readonly int Height;
        internal readonly int ChunkWidth;
        internal readonly int ChunkHeight;
        internal readonly int ChunkSize;
        internal readonly int HalfChunk;
        private readonly Tilemap[,] _chunks;
        private readonly ChunkScript[,] _chunkScripts;
        private readonly HashSet<Tilemap> _chunkSet = new HashSet<Tilemap>();
        private string[,] _randomize;

        internal WorldState(WorldGeneration world)
        {
            World = world;
            Width = (int)world.width;
            Height = (int)world.height;
            ChunkWidth = (int)world.chunkWidth;
            ChunkHeight = (int)world.chunkHeight;
            ChunkSize = WorldGeneration.CHUNKSIZE;
            HalfChunk = world.HALFCHUNKSIZE;
            _chunks = ChunksRef(world);
            _chunkScripts = ChunkScriptsRef(world);
            foreach (var c in _chunks)
            {
                if (c != null)
                {
                    _chunkSet.Add(c);
                }
            }
        }

        internal bool IsWorldChunk(Tilemap t) => _chunkSet.Contains(t);

        internal Vector2Int? ChunkAt(Vector3 worldPos)
        {
            var bx = Mathf.FloorToInt(worldPos.x + World.halfWidth);
            var by = Mathf.FloorToInt(worldPos.y + World.halfHeight);
            if (bx < 0 || by < 0 || bx >= Width || by >= Height)
            {
                return null;
            }
            return new Vector2Int(bx / ChunkSize, by / ChunkSize);
        }

        internal bool ChunkRendererEnabled(Vector2Int c)
        {
            var r = World.renderChunks?[c.x, c.y];
            return r != null && r.enabled;
        }

        // Records which chunks the game already randomised. Must run before ForceRandomize.
        internal bool CaptureRandomizeState()
        {
            _randomize = new string[ChunkWidth, ChunkHeight];
            var anyNatural = false;
            for (var x = 0; x < ChunkWidth; x++)
            {
                for (var y = 0; y < ChunkHeight; y++)
                {
                    var s = _chunkScripts[x, y];
                    var natural = s != null && HasRandomizedRef(s);
                    _randomize[x, y] = natural ? "natural" : "none";
                    anyNatural |= natural;
                }
            }
            return anyNatural;
        }

        // Runs the game's own RandomizeTiles to completion for chunks never shown.
        // The coroutine only sets tile matrices, so draining it synchronously is safe.
        internal int ForceRandomize(ExportContext ctx)
        {
            var forced = 0;
            for (var x = 0; x < ChunkWidth; x++)
            {
                for (var y = 0; y < ChunkHeight; y++)
                {
                    var s = _chunkScripts[x, y];
                    if (s == null || HasRandomizedRef(s))
                    {
                        continue;
                    }
                    try
                    {
                        HasRandomizedRef(s) = true;
                        var it = (IEnumerator)RandomizeTilesMethod.Invoke(s, null);
                        while (it.MoveNext())
                        {
                        }
                        _randomize[x, y] = "forced";
                        forced++;
                    }
                    catch (Exception e)
                    {
                        ctx.Error($"chunk {x},{y}", "ChunkScript.RandomizeTiles", e);
                    }
                }
            }
            return forced;
        }

        internal byte[] BlocksBytes()
        {
            var blocks = BlocksRef(World);
            var bytes = new byte[blocks.Length * 2];
            Buffer.BlockCopy(blocks, 0, bytes, 0, bytes.Length);
            if (!BitConverter.IsLittleEndian)
            {
                throw new NotSupportedException("Big-endian host");
            }
            return bytes;
        }

        internal byte[] FluidBytes()
        {
            var fluid = FluidManager.main.fluid;
            var bytes = new byte[fluid.Length];
            Buffer.BlockCopy(fluid, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        internal ushort Block(int x, int y) => BlocksRef(World)[x, y];

        // Reads every world tile matrix and checks the Tilemap tile against the block grid.
        internal byte[] TileXformBytes(List<JToken> extra, int[,] mismatches)
        {
            var codes = new byte[Width * Height];
            var blocks = BlocksRef(World);
            var tiles = World.tiles;
            for (var cx = 0; cx < ChunkWidth; cx++)
            {
                for (var cy = 0; cy < ChunkHeight; cy++)
                {
                    var map = _chunks[cx, cy];
                    var bad = 0;
                    for (var i = 0; i < ChunkSize; i++)
                    {
                        for (var j = 0; j < ChunkSize; j++)
                        {
                            var x = cx * ChunkSize + i;
                            var y = cy * ChunkSize + j;
                            var cell = new Vector3Int(i - HalfChunk, j - HalfChunk, 0);
                            var m = map.GetTransformMatrix(cell);
                            var code = TileXform.Encode(m);
                            codes[x * Height + y] = code;
                            if ((code & TileXform.Nonstandard) != 0)
                            {
                                extra.Add(new JObject { ["x"] = x, ["y"] = y, ["m"] = Json.M(m) });
                            }
                            var block = blocks[x, y];
                            var expected = block < tiles.Length ? tiles[block] : null;
                            if (map.GetTile(cell) != expected)
                            {
                                bad++;
                            }
                        }
                    }
                    mismatches[cx, cy] = bad;
                }
            }
            return codes;
        }

        internal JObject ChunksJson(ExportContext ctx, int[,] mismatches)
        {
            var list = new JArray();
            for (var cx = 0; cx < ChunkWidth; cx++)
            {
                for (var cy = 0; cy < ChunkHeight; cy++)
                {
                    var map = _chunks[cx, cy];
                    var back = map.transform.Find("ChunkBack");
                    var sr = back != null ? back.GetComponent<SpriteRenderer>() : null;
                    list.Add(new JObject
                    {
                        ["cx"] = cx,
                        ["cy"] = cy,
                        ["randomize"] = _randomize[cx, cy],
                        ["renderer_enabled"] = ChunkRendererEnabled(new Vector2Int(cx, cy)),
                        ["tilemap_object"] = map.gameObject.GetInstanceID(),
                        ["tile_mismatches"] = mismatches[cx, cy],
                        ["background"] = sr == null ? null : new JObject
                        {
                            ["object"] = back.gameObject.GetInstanceID(),
                            ["sprite"] = ctx.Sprites.Ref(sr.sprite),
                            ["color"] = Json.C(sr.color),
                            ["sorting"] = ComponentWriter.Sorting(sr),
                            ["material"] = ctx.Materials.Ref(sr.sharedMaterial),
                            ["draw_mode"] = sr.drawMode.ToString(),
                            ["size"] = Json.V2(sr.size),
                            ["position"] = Json.V3(back.position),
                        },
                    });
                }
            }
            return new JObject { ["chunk_width"] = ChunkWidth, ["chunk_height"] = ChunkHeight, ["chunks"] = list };
        }

        internal JObject PaletteJson(ExportContext ctx)
        {
            var tiles = new JArray();
            for (var i = 0; i < World.tiles.Length; i++)
            {
                JToken info;
                try
                {
                    // GetBlockInfo is a pure lookup that builds a new BlockInfo.
                    var bi = World.GetBlockInfo((ushort)i);
                    info = bi == null ? JValue.CreateNull() : (JToken)ctx.Fields.DumpFields(bi);
                }
                catch (Exception e)
                {
                    info = new JObject { ["$error"] = e.GetType().Name + ": " + e.Message };
                }
                tiles.Add(new JObject
                {
                    ["index"] = i,
                    ["asset"] = ctx.TileAssets.Ref(World.tiles[i]),
                    ["block_info"] = info,
                });
            }
            var unused = new JArray();
            if (World.tileColors != null)
            {
                foreach (var c in World.tileColors)
                {
                    unused.Add(Json.C(c));
                }
            }
            return new JObject
            {
                ["tiles"] = tiles,
                ["biome_titles"] = new JArray(World.biomeTitles ?? new string[0]),
                ["tile_colors_unused"] = unused,
                ["special_null_tile"] = ctx.TileAssets.Ref(World.specialNullTile),
            };
        }

        internal JObject LiquidsJson(ExportContext ctx, ExportSink sink)
        {
            var fm = FluidManager.main;
            var instances = LiquidParticlesRef(fm);
            var list = new JArray();
            var count = fm.LiquidParticlePrefabs?.Count ?? 0;
            for (var i = 0; i < count; i++)
            {
                var prefab = fm.LiquidParticlePrefabs[i];
                var ps = instances != null && i < instances.Count ? instances[i] : null;
                // Particle system i draws fluid value i + 1; WorldFluidToLiquidID is keyed by the fluid value.
                FluidManager.WorldFluidToLiquidID.TryGetValue(i + 1, out var liquidId);
                var entry = new JObject
                {
                    ["type"] = i,
                    ["fluid_value"] = i + 1,
                    ["id"] = liquidId,
                    ["particle_object"] = prefab != null ? prefab.name : null,
                    ["swatch"] = null,
                };
                if (ps != null)
                {
                    var psr = ps.GetComponent<ParticleSystemRenderer>();
                    var main = ps.main;
                    entry["start_color"] = Json.C(main.startColor.color);
                    entry["start_size"] = main.startSize.constant;
                    if (psr != null)
                    {
                        entry["material"] = ctx.Materials.Ref(psr.sharedMaterial);
                        entry["sorting"] = ComponentWriter.Sorting(psr);
                        try
                        {
                            var swatch = PixelReader.Render(Texture2D.whiteTexture, psr.sharedMaterial, 32, 32);
                            var path = $"liquids/{i}.png";
                            sink.Add(path, swatch.EncodeToPNG());
                            UnityEngine.Object.Destroy(swatch);
                            entry["swatch"] = path;
                        }
                        catch (Exception e)
                        {
                            ctx.Error("liquid " + i, "swatch", e);
                        }
                    }
                }
                list.Add(entry);
            }
            return new JObject
            {
                ["liquids"] = list,
                ["surface_rule"] = new JObject
                {
                    ["cell_size"] = 1.25f,
                    ["surface_height"] = 0.625f,
                    ["surface_offset_y"] = -0.3125f,
                },
            };
        }

        internal JObject WorldJson(ExportContext ctx, bool dumpFields)
        {
            var w = World;
            var title = w.biomeTitles != null && w.biomeDepth >= 0 && w.biomeDepth < w.biomeTitles.Length
                ? w.biomeTitles[w.biomeDepth]
                : null;

            var modifiers = new JArray();
            foreach (var m in LayerModifier.availableModifiers)
            {
                if (m != null && m.active)
                {
                    modifiers.Add(new JObject
                    {
                        ["index"] = m.modifierIndex,
                        ["type"] = m.GetType().Name,
                        ["fields"] = ctx.Fields.DumpFields(m),
                    });
                }
            }

            JToken background;
            try
            {
                background = Json.C(w.GetBackgroundColor());
            }
            catch (Exception e)
            {
                background = new JObject { ["$error"] = e.Message };
            }

            var rad = RadiationLine.line;
            var player = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            var chip = ChipRef(w);
            var cam = Camera.main;
            var chunk0 = _chunks[0, 0];

            var sortingLayers = new JArray();
            foreach (var l in SortingLayer.layers)
            {
                sortingLayers.Add(new JObject { ["id"] = l.id, ["name"] = l.name, ["value"] = l.value });
            }

            var fluidIds = new JObject();
            foreach (var kv in FluidManager.WorldFluidToLiquidID)
            {
                fluidIds[kv.Key.ToString()] = kv.Value;
            }

            var result = new JObject
            {
                ["layer"] = new JObject
                {
                    ["index"] = w.biomeDepth,
                    ["title"] = title,
                    ["override"] = w.biomeOverride.ToString(),
                },
                ["run"] = new JObject
                {
                    ["isMercRun"] = w.isMercRun,
                    ["unchippedMode"] = w.unchippedMode,
                    ["lineOfSight"] = w.lineOfSight,
                    ["totalTraveled"] = w.totalTraveled,
                    ["endlessLoops"] = w.endlessLoops,
                    ["runSettings"] = ctx.Fields.DumpValue(WorldGeneration.runSettings),
                },
                ["size"] = new JObject
                {
                    ["width"] = Width,
                    ["height"] = Height,
                    ["chunk_width"] = ChunkWidth,
                    ["chunk_height"] = ChunkHeight,
                    ["chunk_size"] = ChunkSize,
                    ["half_width"] = w.halfWidth,
                    ["half_height"] = w.halfHeight,
                },
                ["modifiers"] = modifiers,
                ["environment"] = new JObject
                {
                    ["ambientTemperature"] = w.ambientTemperature,
                    ["temperatureOffset"] = w.temperatureOffset,
                    ["fogAmount"] = w.fogAmount,
                    ["forceRain"] = w.forceRain,
                    ["specialLightEnable"] = w.specialLightEnable,
                    ["allowEarthquakes"] = w.allowEarthquakes,
                    ["gravity"] = Json.V2(Physics2D.gravity),
                    ["background_color"] = background,
                    ["sky_material"] = ctx.Materials.Ref(w.skyMaterial),
                },
                ["time"] = new JObject
                {
                    ["timeSinceFinishedGeneration"] = w.timeSinceFinishedGeneration,
                    ["layerTimeSpent"] = w.layerTimeSpent,
                    ["earthquakeTime"] = w.earthquakeTime,
                    ["realTimeElapsed"] = w.realTimeElapsed,
                    ["radiation_line"] = rad == null ? null : new JObject
                    {
                        ["active"] = rad.active,
                        ["y"] = rad.transform.position.y,
                    },
                },
                ["player"] = player == null ? null : new JObject
                {
                    ["object"] = player.gameObject.GetInstanceID(),
                    ["char_type"] = player.charType,
                    ["position"] = Json.V2(player.transform.position),
                },
                ["chip"] = chip == null ? null : new JObject
                {
                    ["object"] = chip.gameObject.GetInstanceID(),
                    ["position"] = Json.V2(chip.position),
                },
                ["camera"] = cam == null ? null : new JObject
                {
                    ["position"] = Json.V3(cam.transform.position),
                    ["orthographic_size"] = cam.orthographicSize,
                },
                ["sorting_layers"] = sortingLayers,
                ["world_tilemap"] = new JObject
                {
                    ["renderer"] = WorldTilemapRenderer(chunk0, ctx),
                    ["tile_anchor"] = Json.V3(chunk0.tileAnchor),
                    ["orientation"] = chunk0.orientation.ToString(),
                    ["cell_size"] = Json.V3(chunk0.layoutGrid != null ? chunk0.layoutGrid.cellSize : Vector3.one),
                },
                ["fluid_ids"] = fluidIds,
                ["liquid_registry"] = LiquidRegistry(ctx),
            };
            if (dumpFields)
            {
                result["fields"] = new JObject
                {
                    ["WorldGeneration"] = ctx.Fields.DumpFields(w),
                    ["FluidManager"] = ctx.Fields.DumpFields(FluidManager.main),
                };
            }
            return result;
        }

        private static JObject LiquidRegistry(ExportContext ctx)
        {
            var reg = new JObject();
            foreach (var kv in Liquids.Registry)
            {
                reg[kv.Key] = kv.Value == null ? null : ctx.Fields.DumpFields(kv.Value);
            }
            return reg;
        }

        private static JObject WorldTilemapRenderer(Tilemap chunk, ExportContext ctx)
        {
            var r = chunk.GetComponent<TilemapRenderer>();
            if (r == null)
            {
                return null;
            }
            return new JObject
            {
                ["sorting"] = ComponentWriter.Sorting(r),
                ["sort_order"] = r.sortOrder.ToString(),
                ["mode"] = r.mode.ToString(),
                ["material"] = ctx.Materials.Ref(r.sharedMaterial),
            };
        }

        internal JArray BlockDamageJson()
        {
            var arr = new JArray();
            if (World.blockDamages == null)
            {
                return arr;
            }
            foreach (var d in World.blockDamages)
            {
                if (d != null)
                {
                    arr.Add(new JObject { ["pos"] = Json.Arr(d.pos.x, d.pos.y), ["damage"] = d.damage });
                }
            }
            return arr;
        }
    }
}
