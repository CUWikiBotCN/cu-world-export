using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuWorldExport
{
    // Filled on the main thread. Only value types, strings and captured JSON reach the worker.
    internal sealed class ObjectSnapshot
    {
        private readonly int _id;
        private readonly int? _parent;
        private readonly string _path;
        private readonly string _name;
        private readonly bool _activeSelf;
        private readonly bool _activeInHierarchy;
        private readonly string _tag;
        private readonly int _layer;
        internal readonly Vector3 Position;
        private readonly Quaternion _rotation;
        private readonly float _eulerZ;
        private readonly Vector3 _lossyScale;
        private readonly Vector3 _localPosition;
        private readonly Quaternion _localRotation;
        private readonly Vector3 _localScale;
        private readonly string _category;
        private readonly int? _container;

        internal JObject Player;
        internal string InactiveBy;
        internal bool NetSynced;
        internal Vector2Int? Chunk;
        internal bool ChunkActive;
        internal JObject NameRef;
        internal readonly JArray Components = new JArray();

        internal ObjectSnapshot(GameObject go, Transform t, Transform parent, int id, string name,
            string path, string category, int? container)
        {
            _id = id;
            _parent = parent != null ? parent.gameObject.GetInstanceID() : (int?)null;
            _path = path;
            _name = name;
            _activeSelf = go.activeSelf;
            _activeInHierarchy = go.activeInHierarchy;
            _tag = SafeTag(go);
            _layer = go.layer;
            Position = t.position;
            _rotation = t.rotation;
            _eulerZ = t.eulerAngles.z;
            _lossyScale = t.lossyScale;
            _localPosition = t.localPosition;
            _localRotation = t.localRotation;
            _localScale = t.localScale;
            _category = category;
            _container = container;
        }

        internal JObject ToJson()
        {
            var row = new JObject
            {
                ["id"] = _id,
                ["parent"] = _parent,
                ["path"] = _path,
                ["name"] = _name,
                ["base_name"] = ObjectWalker.BaseName(_name),
                ["active_self"] = _activeSelf,
                ["active_in_hierarchy"] = _activeInHierarchy,
                ["tag"] = _tag,
                ["layer"] = _layer,
                ["position"] = Json.V3(Position),
                ["rotation"] = Json.Q(_rotation),
                ["euler_z"] = _eulerZ,
                ["lossy_scale"] = Json.V3(_lossyScale),
                ["local"] = new JObject
                {
                    ["position"] = Json.V3(_localPosition),
                    ["rotation"] = Json.Q(_localRotation),
                    ["scale"] = Json.V3(_localScale),
                },
                ["category"] = _category,
            };
            if (Player != null)
            {
                row["player"] = Player;
            }
            if (InactiveBy != null)
            {
                row["inactive_by"] = InactiveBy;
            }
            if (NetSynced)
            {
                row["net_synced"] = true;
            }
            row["chunk"] = Chunk.HasValue ? Json.Arr(Chunk.Value.x, Chunk.Value.y) : null;
            row["chunk_active"] = Chunk.HasValue ? (bool?)ChunkActive : null;
            row["in_container"] = _container;
            if (NameRef != null)
            {
                row["name_ref"] = NameRef;
            }
            row["components"] = Components;
            return row;
        }

        private static string SafeTag(GameObject go)
        {
            try
            {
                return go.tag;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
