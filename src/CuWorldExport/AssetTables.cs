using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace CuWorldExport
{
    internal static class Keys
    {
        internal static string Of(Object o) => o.GetInstanceID().ToString(CultureInfo.InvariantCulture);
    }

    internal sealed class SpriteTable
    {
        private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>();

        internal JToken Ref(Sprite sprite)
        {
            if (sprite == null)
            {
                return JValue.CreateNull();
            }
            var key = Keys.Of(sprite);
            _sprites[key] = sprite;
            return key;
        }

        internal int Count => _sprites.Count;

        // Sprite pixels are static game assets, so they are read from the GPU once and kept
        // in a cache keyed by game version, loaded plugins, texture and crop. Textures
        // created at runtime are read every time (see SpriteCache.IsAsset). Readback is
        // slow in this game: in round 4 a whole export ran in one 75 s frame, with 29
        // AsyncGPUReadback requests failing and falling back to ReadPixels. The wait below
        // therefore always yields a few frames and the counts go to the manifest.
        private const long FrameBudgetMs = 100;
        private const int MinWaitFrames = 3;
        private const int MaxWaitFrames = 600;

        internal IEnumerator Write(ExportSink sink, ExportContext ctx, bool includePixels, SpriteCache cache)
        {
            var table = new JObject();
            var pngByContent = new HashSet<string>();
            var todo = new List<Candidate>();
            var needed = new HashSet<Texture>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var hits = 0;
            var candidates = new List<Candidate>();

            foreach (var kv in _sprites)
            {
                var sprite = kv.Value;
                JObject entry;
                RectInt crop;
                try
                {
                    if (sprite == null)
                    {
                        throw new InvalidOperationException("sprite was destroyed");
                    }
                    entry = Describe(sprite, out crop);
                }
                catch (Exception e)
                {
                    ctx.Error("sprite:" + kv.Key, "SpriteTable", e);
                    table[kv.Key] = new JObject { ["png"] = null, ["$error"] = e.GetType().Name + ": " + e.Message };
                    continue;
                }
                entry["png"] = null;
                table[kv.Key] = entry;
                var tex = sprite.texture;
                if (!includePixels || tex == null || crop.width <= 0 || crop.height <= 0)
                {
                    continue;
                }
                candidates.Add(new Candidate
                {
                    CacheKeyOrNull = SpriteCache.IsAsset(tex) ? cache.Key(tex, crop) : null,
                    Entry = entry,
                    Texture = tex,
                    Crop = crop,
                });
            }

            // Reading about 160 cached files took 2.3 s in one frame (about 14 ms per file on
            // the test machine); file reads need no Unity API, so they run on a worker thread.
            var keys = candidates.Where(c => c.CacheKeyOrNull != null).Select(c => c.CacheKeyOrNull).ToList();
            var read = System.Threading.Tasks.Task.Run(() =>
            {
                var found = new Dictionary<string, byte[]>();
                foreach (var key in keys)
                {
                    if (cache.TryGet(key, out var png))
                    {
                        found[key] = png;
                    }
                }
                return found;
            });
            while (!read.IsCompleted)
            {
                yield return null;
            }
            var cachedPngs = read.IsFaulted ? new Dictionary<string, byte[]>() : read.Result;
            if (read.IsFaulted)
            {
                ctx.Warnings.Add("Reading the sprite cache failed: " + read.Exception?.GetBaseException().Message);
            }
            foreach (var c in candidates)
            {
                if (c.CacheKeyOrNull != null && cachedPngs.TryGetValue(c.CacheKeyOrNull, out var cached))
                {
                    c.Entry["png"] = AddPng(sink, pngByContent, cached);
                    hits++;
                    continue;
                }
                todo.Add(c);
                needed.Add(c.Texture);
            }
            ctx.Stats["sprites_total"] = _sprites.Count;
            ctx.Stats["sprites_cache_hits"] = hits;
            ctx.Stats["textures_to_read"] = needed.Count;

            var pixels = new Dictionary<Texture, Color32[]>();
            var pending = new List<KeyValuePair<Texture, KeyValuePair<RenderTexture, AsyncGPUReadbackRequest>>>();
            foreach (var tex in needed)
            {
                if (tex is Texture2D t2 && t2.isReadable && t2.format == TextureFormat.RGBA32)
                {
                    pixels[tex] = t2.GetPixels32();
                    continue;
                }
                try
                {
                    var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(tex, rt);
                    pending.Add(new KeyValuePair<Texture, KeyValuePair<RenderTexture, AsyncGPUReadbackRequest>>(
                        tex, new KeyValuePair<RenderTexture, AsyncGPUReadbackRequest>(rt, AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32))));
                }
                catch (Exception e)
                {
                    ctx.Error("texture:" + tex.name, "SpriteTable", e);
                }
            }
            var frames = 0;
            while (pending.Count > 0 && frames < MaxWaitFrames &&
                   (frames < MinWaitFrames || pending.Any(p => !p.Value.Value.done)))
            {
                yield return null;
                frames++;
            }
            ctx.Stats["readback_wait_frames"] = frames;
            int asyncOk = 0, asyncError = 0, asyncNotDone = 0, fallback = 0;
            var fallbackWatch = new System.Diagnostics.Stopwatch();
            foreach (var p in pending)
            {
                var tex = p.Key;
                var request = p.Value.Value;
                try
                {
                    if (request.done && !request.hasError)
                    {
                        pixels[tex] = request.GetData<Color32>().ToArray();
                        asyncOk++;
                        continue;
                    }
                    if (request.done)
                    {
                        asyncError++;
                    }
                    else
                    {
                        asyncNotDone++;
                    }
                    fallbackWatch.Start();
                    var readable = PixelReader.ReadableCopy(tex);
                    pixels[tex] = readable.GetPixels32();
                    if (readable != tex)
                    {
                        Object.Destroy(readable);
                    }
                    fallbackWatch.Stop();
                    fallback++;
                    ctx.Warnings.Add($"Async readback {(request.done ? "failed" : "did not finish")} for {tex.name}; used ReadPixels.");
                }
                catch (Exception e)
                {
                    ctx.Error("texture:" + tex.name, "SpriteTable", e);
                }
                finally
                {
                    RenderTexture.ReleaseTemporary(p.Value.Key);
                }
            }
            ctx.Stats["readback_async_ok"] = asyncOk;
            ctx.Stats["readback_async_error"] = asyncError;
            ctx.Stats["readback_async_not_done"] = asyncNotDone;
            ctx.Stats["readback_fallback"] = fallback;
            ctx.Stats["readback_fallback_ms"] = fallbackWatch.ElapsedMilliseconds;
            ctx.Timings["sprites_readback"] = watch.ElapsedMilliseconds;
            watch.Restart();

            var budget = System.Diagnostics.Stopwatch.StartNew();
            foreach (var item in todo)
            {
                if (!pixels.TryGetValue(item.Texture, out var texPixels))
                {
                    continue;
                }
                try
                {
                    var png = PixelReader.CropPng(texPixels, item.Texture.width, item.Crop);
                    if (item.CacheKeyOrNull != null)
                    {
                        cache.Put(item.CacheKeyOrNull, png);
                    }
                    item.Entry["png"] = AddPng(sink, pngByContent, png);
                }
                catch (Exception e)
                {
                    ctx.Error("sprite:" + (string)item.Entry["name"], "SpriteTable", e);
                }
                if (budget.ElapsedMilliseconds >= FrameBudgetMs)
                {
                    yield return null;
                    budget.Restart();
                }
            }
            ctx.Timings["sprites_encode"] = watch.ElapsedMilliseconds;
            sink.AddJson("sprites.json", table, table.Count);
        }

        private sealed class Candidate
        {
            internal string CacheKeyOrNull;
            internal JObject Entry;
            internal Texture Texture;
            internal RectInt Crop;
        }

        private static string AddPng(ExportSink sink, HashSet<string> written, byte[] png)
        {
            var name = "sprites/" + ExportSink.Sha1Hex(png) + ".png";
            if (written.Add(name))
            {
                sink.Add(name, png);
            }
            return name;
        }

        private static JObject Describe(Sprite s, out RectInt crop)
        {
            var tex = s.texture;
            var rect = s.rect;
            var entry = new JObject
            {
                ["name"] = s.name,
                ["texture"] = tex != null ? tex.name : null,
                ["texture_size"] = tex != null ? Json.Arr(tex.width, tex.height) : null,
                ["texture_runtime"] = tex != null && !SpriteCache.IsAsset(tex),
                ["rect"] = Json.Arr(rect.x, rect.y, rect.width, rect.height),
                ["pivot"] = Json.V2(s.pivot),
                ["pixels_per_unit"] = s.pixelsPerUnit,
                ["border"] = Json.V4(s.border),
                ["packed"] = s.packed,
            };
            var source = rect;
            // textureRect throws for tightly packed atlas sprites.
            try
            {
                var tr = s.textureRect;
                entry["texture_rect"] = Json.Arr(tr.x, tr.y, tr.width, tr.height);
                entry["texture_rect_offset"] = Json.V2(s.textureRectOffset);
                source = tr;
            }
            catch (Exception)
            {
                entry["texture_rect"] = null;
                entry["texture_rect_offset"] = null;
                // For tightly packed atlas sprites, rect is in source-texture space;
                // the UV bounds give the region inside the atlas.
                if (s.packed && tex != null)
                {
                    var uv = s.uv;
                    if (uv != null && uv.Length > 0)
                    {
                        float minU = 1, minV = 1, maxU = 0, maxV = 0;
                        foreach (var p in uv)
                        {
                            minU = Mathf.Min(minU, p.x);
                            minV = Mathf.Min(minV, p.y);
                            maxU = Mathf.Max(maxU, p.x);
                            maxV = Mathf.Max(maxV, p.y);
                        }
                        source = new Rect(minU * tex.width, minV * tex.height, (maxU - minU) * tex.width, (maxV - minV) * tex.height);
                        entry["uv_rect"] = Json.Arr(source.x, source.y, source.width, source.height);
                    }
                }
            }
            var xMin = Mathf.FloorToInt(source.xMin);
            var yMin = Mathf.FloorToInt(source.yMin);
            var xMax = Mathf.CeilToInt(source.xMax);
            var yMax = Mathf.CeilToInt(source.yMax);
            if (tex != null)
            {
                xMin = Mathf.Clamp(xMin, 0, tex.width);
                yMin = Mathf.Clamp(yMin, 0, tex.height);
                xMax = Mathf.Clamp(xMax, 0, tex.width);
                yMax = Mathf.Clamp(yMax, 0, tex.height);
            }
            crop = new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
            entry["png_rect"] = Json.Arr(crop.x, crop.y, crop.width, crop.height);
            return entry;
        }
    }

    internal static class PixelReader
    {
        // The project uses linear colour space. Blitting an sRGB texture into an sRGB
        // render texture and reading into an sRGB Texture2D keeps the stored values; a
        // linear texture goes through linear ones instead, so it is not encoded.
        internal static Texture2D ReadableCopy(Texture texture)
        {
            if (texture is Texture2D t2 && t2.isReadable && t2.format == TextureFormat.RGBA32)
            {
                return t2;
            }
            return Render(texture, null, texture.width, texture.height, !IsSrgb(texture));
        }

        internal static bool IsSrgb(Texture texture)
        {
            return UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
        }

        internal static Texture2D Render(Texture source, Material material, int width, int height, bool linear = false)
        {
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                GL.Clear(true, true, Color.clear);
                if (material != null)
                {
                    Graphics.Blit(source, rt, material);
                }
                else
                {
                    Graphics.Blit(source, rt);
                }
                RenderTexture.active = rt;
                var copy = new Texture2D(width, height, TextureFormat.RGBA32, false, linear);
                copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                copy.Apply();
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        internal static byte[] CropPng(Color32[] pixels, int w, RectInt crop)
        {
            var bytes = new byte[crop.width * crop.height * 4];
            var i = 0;
            for (var y = 0; y < crop.height; y++)
            {
                var row = (crop.y + y) * w + crop.x;
                for (var x = 0; x < crop.width; x++)
                {
                    var c = pixels[row + x];
                    bytes[i++] = c.r;
                    bytes[i++] = c.g;
                    bytes[i++] = c.b;
                    bytes[i++] = c.a;
                }
            }
            return EncodeRgba(bytes, crop.width, crop.height, ArrayRowsTopDown());
        }

        private static byte[] EncodeRgba(byte[] pixels, int width, int height, bool flip)
        {
            if (flip)
            {
                FlipRows(pixels, width * 4, height);
            }
            return ImageConversion.EncodeArrayToPNG(pixels, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                (uint)width, (uint)height);
        }

        private static bool? _arrayRowsTopDown;

        // Pixel rows here run bottom to top, as in Texture2D. Checks once whether
        // EncodeArrayToPNG reads its array the same way, by round-tripping a 1x2 image.
        private static bool ArrayRowsTopDown()
        {
            if (_arrayRowsTopDown.HasValue)
            {
                return _arrayRowsTopDown.Value;
            }
            var probe = new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }; // row 0 red, row 1 blue
            var png = ImageConversion.EncodeArrayToPNG(probe, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, 1, 2);
            var tex = new Texture2D(1, 2, TextureFormat.RGBA32, false);
            try
            {
                ImageConversion.LoadImage(tex, png);
                // LoadImage puts the bottom PNG row at y = 0.
                _arrayRowsTopDown = tex.GetPixel(0, 0).b > 0.5f;
            }
            finally
            {
                Object.Destroy(tex);
            }
            return _arrayRowsTopDown.Value;
        }

        private static void FlipRows(byte[] bytes, int stride, int rows)
        {
            var tmp = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(bytes, top * stride, tmp, 0, stride);
                Buffer.BlockCopy(bytes, bottom * stride, bytes, top * stride, stride);
                Buffer.BlockCopy(tmp, 0, bytes, bottom * stride, stride);
            }
        }

        // A private copy of mip zero. Its worker owns the buffer, including any row reversal.
        internal sealed class CapturedPixels
        {
            private readonly int _width;
            private readonly int _height;
            private readonly bool _flip;
            private readonly byte[] _pixels;

            internal CapturedPixels(Texture2D readable)
            {
                _width = readable.width;
                _height = readable.height;
                _flip = ArrayRowsTopDown();
                _pixels = readable.GetPixelData<byte>(0).ToArray();
            }

            internal byte[] Encode() => EncodeRgba(_pixels, _width, _height, _flip);
        }

        internal static CapturedPixels Capture(Texture texture, Stopwatch copy)
        {
            var readable = ReadableCopy(texture);
            try
            {
                copy.Start();
                return new CapturedPixels(readable);
            }
            finally
            {
                copy.Stop();
                if (readable != texture)
                {
                    Object.Destroy(readable);
                }
            }
        }

        internal static byte[] Png(Texture texture)
        {
            var readable = ReadableCopy(texture);
            try
            {
                return readable.EncodeToPNG();
            }
            finally
            {
                if (readable != texture)
                {
                    Object.Destroy(readable);
                }
            }
        }
    }

    internal sealed class MaterialTable
    {
        private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();

        internal JToken Ref(Material m)
        {
            if (m == null)
            {
                return JValue.CreateNull();
            }
            var key = Keys.Of(m);
            _materials[key] = m;
            return key;
        }

        internal JArray Refs(Material[] ms)
        {
            var arr = new JArray();
            if (ms != null)
            {
                foreach (var m in ms)
                {
                    arr.Add(Ref(m));
                }
            }
            return arr;
        }

        internal JObject ToJson(ExportContext ctx)
        {
            var table = new JObject();
            foreach (var kv in _materials)
            {
                try
                {
                    table[kv.Key] = Describe(kv.Value, ctx);
                }
                catch (Exception e)
                {
                    ctx.Error("material:" + kv.Value.name, "MaterialTable", e);
                }
            }
            return table;
        }

        // URP 2D lit shaders have shape-light keywords; unlit ones do not.
        private static JObject ShaderInfo(Shader shader)
        {
            if (ShaderInfoCache.ById.TryGetValue(shader.GetInstanceID(), out var cached))
            {
                return cached;
            }
            var modes = new JArray();
            var lightMode = new ShaderTagId("LightMode");
            var passes = shader.GetPassCountInSubshader(0);
            for (var i = 0; i < passes; i++)
            {
                modes.Add(shader.FindPassTagValue(0, i, lightMode).name);
            }
            var lightKeywords = new JArray();
            foreach (var k in shader.keywordSpace.keywordNames)
            {
                if (k.IndexOf("LIGHT", StringComparison.Ordinal) >= 0)
                {
                    lightKeywords.Add(k);
                }
            }
            var info = new JObject
            {
                ["light_modes"] = modes,
                ["light_keywords"] = lightKeywords,
                ["lit_2d"] = lightKeywords.Any(k => ((string)k).StartsWith("USE_SHAPE_LIGHT_TYPE_", StringComparison.Ordinal)),
            };
            ShaderInfoCache.ById[shader.GetInstanceID()] = info;
            return info;
        }

        private static JObject Describe(Material m, ExportContext ctx)
        {
            var shader = m.shader;
            var props = new JObject();
            if (shader != null)
            {
                var n = shader.GetPropertyCount();
                for (var i = 0; i < n; i++)
                {
                    var name = shader.GetPropertyName(i);
                    var type = shader.GetPropertyType(i);
                    JToken value;
                    switch (type)
                    {
                        case ShaderPropertyType.Color:
                            value = Json.C(m.GetColor(name));
                            break;
                        case ShaderPropertyType.Vector:
                            value = Json.V4(m.GetVector(name));
                            break;
                        case ShaderPropertyType.Float:
                        case ShaderPropertyType.Range:
                            value = m.GetFloat(name);
                            break;
                        case ShaderPropertyType.Texture:
                            var t = m.GetTexture(name);
                            // From 0.2.0 every material texture is exported; key points into textures.json.
                            value = t == null ? JValue.CreateNull() : new JObject
                            {
                                ["name"] = t.name, ["width"] = t.width, ["height"] = t.height, ["key"] = ctx.Textures.Ref(t),
                            };
                            break;
                        default:
                            value = m.GetInt(name);
                            break;
                    }
                    props[name] = new JObject { ["type"] = type.ToString(), ["value"] = value };
                }
            }
            return new JObject
            {
                ["name"] = m.name,
                ["shader"] = shader != null ? shader.name : null,
                ["shader_info"] = shader != null ? ShaderInfo(shader) : null,
                ["render_queue"] = m.renderQueue,
                ["keywords"] = new JArray(m.shaderKeywords ?? new string[0]),
                ["properties"] = props,
            };
        }
    }

    // Whole textures: LineRenderer materials, material texture properties (0.2.0) and
    // the rendering textures in world.json "render".
    internal sealed class TextureTable
    {
        private readonly Dictionary<string, Texture> _textures = new Dictionary<string, Texture>();

        internal JToken Ref(Texture texture)
        {
            if (texture == null)
            {
                return JValue.CreateNull();
            }
            var key = Keys.Of(texture);
            _textures[key] = texture;
            return key;
        }

        internal void Write(ExportSink sink, ExportContext ctx, bool includePixels)
        {
            var table = new JObject();
            var read = new Stopwatch();
            var copy = new Stopwatch();
            var images = new Queue<(JObject Entry, PixelReader.CapturedPixels Pixels)>();
            foreach (var kv in _textures)
            {
                var t = kv.Value;
                var entry = new JObject
                {
                    ["name"] = t.name,
                    ["size"] = Json.Arr(t.width, t.height),
                    ["wrap_mode"] = t.wrapMode.ToString(),
                    ["wrap_u"] = t.wrapModeU.ToString(),
                    ["wrap_v"] = t.wrapModeV.ToString(),
                    ["filter_mode"] = t.filterMode.ToString(),
                    ["srgb"] = PixelReader.IsSrgb(t),
                    ["graphics_format"] = t.graphicsFormat.ToString(),
                    ["png"] = null,
                };
                if (includePixels)
                {
                    try
                    {
                        read.Start();
                        images.Enqueue((entry, PixelReader.Capture(t, copy)));
                    }
                    catch (Exception e)
                    {
                        ctx.Error("texture:" + t.name, "TextureTable", e);
                    }
                    finally
                    {
                        read.Stop();
                    }
                }
                table[kv.Key] = entry;
            }
            ctx.Timings["textures_read"] = read.ElapsedMilliseconds - copy.ElapsedMilliseconds;
            ctx.Timings["textures_copy"] = copy.ElapsedMilliseconds;
            ctx.Deferred.Insert(0, () => WriteImages(sink, ctx, table, images));
        }

        private static void WriteImages(ExportSink sink, ExportContext ctx, JObject table,
            Queue<(JObject Entry, PixelReader.CapturedPixels Pixels)> images)
        {
            var total = Stopwatch.StartNew();
            var encode = new Stopwatch();
            var written = new HashSet<string>();
            while (images.Count > 0)
            {
                var image = images.Dequeue();
                try
                {
                    encode.Start();
                    var png = image.Pixels.Encode();
                    encode.Stop();
                    var path = "textures/" + ExportSink.Sha1Hex(png) + ".png";
                    if (!written.Contains(path))
                    {
                        sink.Add(path, png);
                        written.Add(path);
                    }
                    image.Entry["png"] = path;
                }
                catch (Exception e)
                {
                    encode.Stop();
                    ctx.Error("texture:" + (string)image.Entry["name"], "TextureTable", e);
                }
            }
            ctx.Timings["textures_encode"] = encode.ElapsedMilliseconds;
            ctx.Timings["textures_pack"] = total.ElapsedMilliseconds - encode.ElapsedMilliseconds;
            sink.AddJson("textures.json", table, table.Count);
        }
    }

    // Sprite PNGs on disk, shared by all exports of one game version and plugin set.
    internal sealed class SpriteCache
    {
        private readonly string _dir;

        internal SpriteCache(string dir)
        {
            _dir = dir;
            if (_dir != null)
            {
                System.IO.Directory.CreateDirectory(_dir);
            }
        }

        // Unity gives objects loaded from game files positive instance IDs and objects
        // created at runtime negative ones. Runtime textures (mod content, multiplayer
        // skins) can share a name and size with other textures, so they skip the cache.
        internal static bool IsAsset(Texture tex) => tex.GetInstanceID() > 0;

        internal string Key(Texture tex, RectInt crop) =>
            $"{tex.name}|{tex.width}x{tex.height}|{crop.x},{crop.y},{crop.width},{crop.height}";

        private string PathOf(string key) =>
            System.IO.Path.Combine(_dir, ExportSink.Sha1Hex(Json.Utf8.GetBytes(key)) + ".png");

        internal bool TryGet(string key, out byte[] png)
        {
            png = null;
            if (_dir == null)
            {
                return false;
            }
            var path = PathOf(key);
            if (!System.IO.File.Exists(path))
            {
                return false;
            }
            png = System.IO.File.ReadAllBytes(path);
            return png.Length > 0;
        }

        internal void Put(string key, byte[] png)
        {
            if (_dir != null)
            {
                System.IO.File.WriteAllBytes(PathOf(key), png);
            }
        }
    }

    internal static class ShaderInfoCache
    {
        internal static readonly Dictionary<int, JObject> ById = new Dictionary<int, JObject>();
    }

    internal sealed class TileAssetTable
    {
        private readonly SpriteTable _sprites;
        private readonly Dictionary<string, TileBase> _tiles = new Dictionary<string, TileBase>();

        internal TileAssetTable(SpriteTable sprites)
        {
            _sprites = sprites;
        }

        internal JToken Ref(TileBase tile)
        {
            if (tile == null)
            {
                return JValue.CreateNull();
            }
            var key = Keys.Of(tile);
            _tiles[key] = tile;
            return key;
        }

        internal JObject ToJson()
        {
            var table = new JObject();
            foreach (var kv in _tiles)
            {
                var entry = new JObject
                {
                    ["name"] = kv.Value.name,
                    ["type"] = kv.Value.GetType().FullName,
                };
                if (kv.Value is Tile t)
                {
                    entry["sprite"] = _sprites.Ref(t.sprite);
                    entry["color"] = Json.C(t.color);
                    entry["flags"] = t.flags.ToString();
                    entry["collider_type"] = t.colliderType.ToString();
                    entry["transform"] = Json.M(t.transform);
                }
                table[kv.Key] = entry;
            }
            return table;
        }
    }
}
