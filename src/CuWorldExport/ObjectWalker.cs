using System;
using System.Collections.Generic;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace CuWorldExport
{
    // Walks all root objects of the active scene, including inactive children.
    // DontDestroyOnLoad objects live in another scene and are not visited.
    internal sealed class ObjectWalker
    {
        private readonly ExportContext _ctx;
        private readonly WorldState _world;
        private readonly bool _dumpFields;
        private readonly List<ObjectSnapshot> _objects = new List<ObjectSnapshot>();
        private readonly Queue<(int Row, JObject Component, FieldDumper.CapturedFields Fields)> _buildingFields =
            new Queue<(int, JObject, FieldDumper.CapturedFields)>();
        private readonly List<JToken> _tilemaps = new List<JToken>();
        private readonly Compat.MultiplayerState _multiplayer;
        private readonly HashSet<Transform> _playerRoots = new HashSet<Transform>();
        private readonly Stopwatch _componentLookup = new Stopwatch();
        private readonly Stopwatch _objectHeader = new Stopwatch();
        private readonly Stopwatch _fieldDumps = new Stopwatch();
        private readonly Stopwatch _tilemapCapture = new Stopwatch();
        private Transform _cameraRoot;
        private Transform _gridRoot;

        internal ObjectWalker(ExportContext ctx, WorldState world, bool dumpFields, Compat.MultiplayerState multiplayer)
        {
            _ctx = ctx;
            _world = world;
            _dumpFields = dumpFields;
            _multiplayer = multiplayer;
        }

        // Consumed by the serial writer after the snapshot frame.
        internal IEnumerable<JToken> DrainObjectRows()
        {
            for (var i = 0; i < _objects.Count; i++)
            {
                while (_buildingFields.Count > 0 && _buildingFields.Peek().Row == i)
                {
                    var pending = _buildingFields.Dequeue();
                    pending.Component["fields"] = pending.Fields.ToJson();
                }
                var row = _objects[i].ToJson();
                // The attached component tokens now point back to this row.
                _objects[i] = null;
                if (_multiplayer?.Anonymized == true)
                {
                    _multiplayer.ReplaceNames(row);
                }
                yield return row;
            }
        }

        internal List<JToken> Tilemaps => _tilemaps;

        internal void Walk()
        {
            var player = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (player != null)
            {
                _playerRoots.Add(player.transform.root);
            }
            foreach (var other in _multiplayer?.Players ?? new List<Compat.MultiplayerPlayer>())
            {
                if (other.Body != null)
                {
                    _playerRoots.Add(other.Body.transform.root);
                }
            }
            _cameraRoot = Camera.main != null ? Camera.main.transform : null;
            _gridRoot = _world.World.worldGrid != null ? _world.World.worldGrid.transform : null;

            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                Visit(root.transform, null, null, null, null);
            }
            _ctx.Timings["object_header"] = _objectHeader.ElapsedMilliseconds;
            _ctx.Timings["object_lookup"] = _componentLookup.ElapsedMilliseconds;
            _ctx.Timings["object_fields"] = _fieldDumps.ElapsedMilliseconds;
            _ctx.Timings["object_tilemaps"] = _tilemapCapture.ElapsedMilliseconds;
        }

        private void Visit(Transform t, Transform parent, string parentPath, string parentCategory, int? container)
        {
            var go = t.gameObject;
            var name = go.name;
            var path = parentPath == null ? name : parentPath + "/" + name;
            _componentLookup.Start();
            var category = Classify(t, parent, parentCategory);
            _componentLookup.Stop();
            var id = go.GetInstanceID();

            _objectHeader.Start();
            var o = new ObjectSnapshot(go, t, parent, id, name, path, category, container);
            _objectHeader.Stop();
            if (_multiplayer != null)
            {
                var player = parent == null ? _multiplayer.PlayerWithRoot(t) : null;
                if (player != null)
                {
                    o.Player = new JObject { ["index"] = player.Index, ["local"] = player.Local };
                }
                if (_multiplayer.InactiveBy.TryGetValue(id, out var mark))
                {
                    o.InactiveBy = mark;
                }
                if (_multiplayer.NetSyncedObjectIds.Contains(id))
                {
                    o.NetSynced = true;
                }
            }

            o.Chunk = _world.ChunkAt(o.Position);
            if (o.Chunk.HasValue)
            {
                o.ChunkActive = _world.ChunkRendererEnabled(o.Chunk.Value);
            }

            int? ownContainer = null;
            _componentLookup.Start();
            var attached = go.GetComponents<Component>();
            _componentLookup.Stop();
            foreach (var c in attached)
            {
                if (c == null)
                {
                    o.Components.Add(new JObject { ["type"] = "<missing script>" });
                    continue;
                }
                if (c is Transform)
                {
                    continue;
                }
                if (o.NameRef == null)
                {
                    o.NameRef = NameRef(c, path);
                }
                if (c is Container)
                {
                    ownContainer = id;
                }
                o.Components.Add(DescribeComponent(c, path));
            }
            _objects.Add(o);

            var childContainer = ownContainer ?? container;
            for (var i = 0; i < t.childCount; i++)
            {
                Visit(t.GetChild(i), t, path, category, childContainer);
            }
        }

        private JObject NameRef(Component c, string path)
        {
            try
            {
                if (c is Item item)
                {
                    return _ctx.Names.ItemRef(item);
                }
                if (c is BuildingEntity building)
                {
                    return _ctx.Names.BuildingRef(building);
                }
            }
            catch (Exception e)
            {
                _ctx.Error(path, "name_ref", e);
            }
            return null;
        }

        private JObject DescribeComponent(Component c, string path)
        {
            var type = c.GetType();
            var o = new JObject { ["type"] = type.FullName };
            try
            {
                if (c is Tilemap tilemap)
                {
                    _tilemapCapture.Start();
                    try
                    {
                        o["tilemap"] = _world.IsWorldChunk(tilemap) ? JValue.CreateNull() : (JToken)AddTilemap(tilemap, path);
                    }
                    finally
                    {
                        _tilemapCapture.Stop();
                    }
                }
                if (c is LineRenderer && _ctx.ForcedIk.Contains(c.gameObject.GetInstanceID()))
                {
                    o["ik_forced"] = true;
                }
                if (c is WaterContainerItem container)
                {
                    o["derived"] = ContainerDerived(container);
                }
                if (!ComponentWriter.Write(c, o, _ctx))
                {
                    if (FieldDumper.IsGameType(type))
                    {
                        if (_dumpFields)
                        {
                            _fieldDumps.Start();
                            try
                            {
                                if (type == typeof(BuildingEntity))
                                {
                                    var fields = _ctx.Fields.CaptureBuildingFields((BuildingEntity)c);
                                    _buildingFields.Enqueue((_objects.Count, o, fields));
                                }
                                else
                                {
                                    o["fields"] = _ctx.Fields.DumpFields(c);
                                }
                            }
                            finally
                            {
                                _fieldDumps.Stop();
                            }
                        }
                    }
                    else
                    {
                        _ctx.Skip("component-type-only:" + type.FullName, path);
                    }
                }
            }
            catch (Exception e)
            {
                _ctx.Error(path, type.FullName, e);
                o["$error"] = e.GetType().Name + ": " + e.Message;
            }
            return o;
        }

        // Values the game computes in OnWillRenderObject, which never ran for far objects.
        // AverageColor, CurrentTotal and Capacity are pure reads of the liquid stack.
        private static JObject ContainerDerived(WaterContainerItem container)
        {
            var d = new JObject();
            try
            {
                var total = container.CurrentTotal;
                var capacity = container.Capacity;
                d["average_color"] = Json.C(container.AverageColor());
                d["current_total"] = total;
                d["capacity"] = capacity;
                d["fill_amount"] = capacity > 0 ? total / capacity : 0f;
            }
            catch (Exception e)
            {
                d["$error"] = e.GetType().Name + ": " + e.Message;
            }
            return d;
        }

        private int AddTilemap(Tilemap tilemap, string path)
        {
            var id = _tilemaps.Count + 1;
            var b = tilemap.cellBounds;
            var cells = new JArray();
            foreach (var pos in b.allPositionsWithin)
            {
                var tile = tilemap.GetTile(pos);
                if (tile == null)
                {
                    continue;
                }
                var m = tilemap.GetTransformMatrix(pos);
                var code = TileXform.Encode(m);
                var color = tilemap.GetColor(pos);
                var cell = new JArray(pos.x, pos.y, _ctx.TileAssets.Ref(tile), code,
                    color == Color.white ? JValue.CreateNull() : (JToken)Json.C(color));
                if ((code & TileXform.Nonstandard) != 0)
                {
                    cell.Add(Json.M(m));
                }
                cells.Add(cell);
            }
            var renderer = tilemap.GetComponent<TilemapRenderer>();
            var t = tilemap.transform;
            _tilemaps.Add(new JObject
            {
                ["id"] = id,
                ["object"] = tilemap.gameObject.GetInstanceID(),
                ["path"] = path,
                ["cell_bounds"] = new JObject
                {
                    ["min"] = Json.Arr(b.xMin, b.yMin, b.zMin),
                    ["size"] = Json.Arr(b.size.x, b.size.y, b.size.z),
                },
                ["tile_anchor"] = Json.V3(tilemap.tileAnchor),
                ["orientation"] = tilemap.orientation.ToString(),
                ["color"] = Json.C(tilemap.color),
                ["position"] = Json.V3(t.position),
                ["lossy_scale"] = Json.V3(t.lossyScale),
                ["rotation"] = Json.Q(t.rotation),
                ["renderer"] = renderer == null ? null : new JObject
                {
                    ["enabled"] = renderer.enabled,
                    ["sorting"] = ComponentWriter.Sorting(renderer),
                    ["material"] = _ctx.Materials.Ref(renderer.sharedMaterial),
                    ["mode"] = renderer.mode.ToString(),
                    ["sort_order"] = renderer.sortOrder.ToString(),
                },
                ["cells"] = cells,
            });
            return id;
        }

        private string Classify(Transform t, Transform parent, string parentCategory)
        {
            var go = t.gameObject;
            if (parentCategory == "ui" || go.GetComponent<Canvas>() != null)
            {
                return "ui";
            }
            if (parentCategory == "camera" || (_cameraRoot != null && t == _cameraRoot))
            {
                return "camera";
            }
            if (parentCategory == "player" || _playerRoots.Contains(t))
            {
                return "player";
            }
            if (parentCategory == "overlay" || go.GetComponent<VisionMask>() != null ||
                go.GetComponent<RadiationLine>() != null || go.name.IndexOf("LineOfSight", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "overlay";
            }
            if (parentCategory == "fx" || IsFx(BaseName(go.name)))
            {
                return "fx";
            }
            if (parent != null && parent == _gridRoot)
            {
                return go.GetComponent<Tilemap>() is Tilemap tm && _world.IsWorldChunk(tm) ? "terrain" : "world";
            }
            if (parent != null && parent.GetComponent<Tilemap>() is Tilemap ptm && _world.IsWorldChunk(ptm))
            {
                return go.name == "ChunkBack" ? "terrain" : "world";
            }
            if (parent == null)
            {
                return go.name.Contains("(Clone)") ? "world" : "scene";
            }
            return parentCategory;
        }

        private static bool IsFx(string baseName)
        {
            return baseName == "HitFlash" || baseName == "DamageText" || baseName == "blockbreak" ||
                   baseName.StartsWith("Dust", StringComparison.Ordinal) ||
                   baseName.StartsWith("Explosion", StringComparison.Ordinal);
        }

        internal static string BaseName(string name)
        {
            const string clone = "(Clone)";
            var n = name;
            while (n.EndsWith(clone, StringComparison.Ordinal))
            {
                n = n.Substring(0, n.Length - clone.Length).TrimEnd();
            }
            return n;
        }
    }
}
