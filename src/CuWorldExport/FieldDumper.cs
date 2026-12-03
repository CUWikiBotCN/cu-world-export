using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CuWorldExport
{
    // Reads fields only. Property getters and methods of game types may
    // trigger deferred generation (keypad codes, ePDA notes), so they are never called.
    internal sealed class FieldDumper
    {
        private const int MaxNodesPerRoot = 50000;

        private readonly int _maxItems;
        private readonly int _maxDepth;
        private readonly Dictionary<Type, FieldInfo[]> _fieldCache = new Dictionary<Type, FieldInfo[]>();
        private readonly Dictionary<Type, PropertyInfo> _countCache = new Dictionary<Type, PropertyInfo>();
        private readonly HashSet<object> _visiting = new HashSet<object>(ReferenceComparer.Instance);
        private int _nodes;

        internal FieldDumper(int maxItems, int maxDepth)
        {
            _maxItems = Math.Max(1, maxItems);
            _maxDepth = Math.Max(0, maxDepth);
        }

        internal static bool IsGameType(Type t)
        {
            var name = t.Assembly.GetName().Name;
            return name == "Assembly-CSharp" || name == "Assembly-CSharp-firstpass";
        }

        // Dumps the instance fields of a component or plain object.
        internal JObject DumpFields(object target)
        {
            _nodes = 0;
            _visiting.Clear();
            return FieldsOf(target, 0);
        }

        // Assembly and scalar JSON allocation can wait until the writer owns the row.
        // References and collections still use Value while the scene is on the snapshot frame.
        internal CapturedFields CaptureBuildingFields(BuildingEntity building)
        {
            _nodes = 0;
            _visiting.Clear();
            var fields = FieldsFor(building.GetType());
            var values = new object[fields.Length];
            for (var i = 0; i < fields.Length; i++)
            {
                try
                {
                    var v = fields[i].GetValue(building);
                    if (_nodes < MaxNodesPerRoot && (v == null || v is string || v is bool ||
                        v is float || v is int || v is ushort || v is Vector2Int))
                    {
                        _nodes++;
                        values[i] = v;
                    }
                    else
                    {
                        values[i] = Value(v, 0);
                    }
                }
                catch (Exception e)
                {
                    values[i] = FieldError(e);
                }
            }
            return new CapturedFields(fields, values);
        }

        internal sealed class CapturedFields
        {
            private readonly FieldInfo[] _fields;
            private readonly object[] _values;

            internal CapturedFields(FieldInfo[] fields, object[] values)
            {
                _fields = fields;
                _values = values;
            }

            internal JObject ToJson()
            {
                var row = new JObject();
                for (var i = 0; i < _fields.Length; i++)
                {
                    var v = _values[i];
                    row[FieldKey(row, _fields[i])] = v is Vector2Int cell ? Json.Arr(cell.x, cell.y) :
                        v as JToken ?? new JValue(v);
                }
                return row;
            }
        }

        private static string FieldKey(JObject row, FieldInfo field) =>
            row.ContainsKey(field.Name) ? field.DeclaringType.Name + "." + field.Name : field.Name;

        private static JObject FieldError(Exception e) =>
            new JObject { ["$error"] = e.GetType().Name + ": " + e.Message };

        // Converts one value, for callers that dump a static or a single field.
        internal JToken DumpValue(object value)
        {
            _nodes = 0;
            _visiting.Clear();
            return Value(value, 0);
        }

        private JObject FieldsOf(object target, int depth)
        {
            var result = new JObject();
            foreach (var f in FieldsFor(target.GetType()))
            {
                var key = FieldKey(result, f);
                try
                {
                    result[key] = Value(f.GetValue(target), depth);
                }
                catch (Exception e)
                {
                    result[key] = FieldError(e);
                }
            }
            return result;
        }

        private FieldInfo[] FieldsFor(Type type)
        {
            if (_fieldCache.TryGetValue(type, out var cached))
            {
                return cached;
            }
            var list = new List<FieldInfo>();
            for (var t = type; t != null && t != typeof(object) && !IsUnityBase(t); t = t.BaseType)
            {
                list.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            }
            var arr = list.ToArray();
            _fieldCache[type] = arr;
            return arr;
        }

        private static bool IsUnityBase(Type t) =>
            t == typeof(MonoBehaviour) || t == typeof(Behaviour) || t == typeof(Component) ||
            t == typeof(Object) || t == typeof(ScriptableObject);

        private JToken Value(object v, int depth)
        {
            if (++_nodes > MaxNodesPerRoot)
            {
                return new JObject { ["$truncated"] = "node limit" };
            }
            if (v == null)
            {
                return JValue.CreateNull();
            }
            if (v is Object uo)
            {
                // Unity's == detects destroyed objects whose C# wrapper is still alive.
                if (uo == null)
                {
                    return new JObject { ["$ref"] = null, ["destroyed"] = true, ["type"] = v.GetType().FullName };
                }
                return new JObject { ["$ref"] = uo.GetInstanceID(), ["name"] = uo.name, ["type"] = v.GetType().FullName };
            }

            var type = v.GetType();
            switch (v)
            {
                case string s: return s;
                case bool b: return b;
                case char c: return c.ToString();
                case float f: return f;
                case double d: return d;
                case decimal m: return m;
                case Enum e: return e.ToString();
                case Vector2 a: return Json.V2(a);
                case Vector3 a: return Json.V3(a);
                case Vector4 a: return Json.V4(a);
                case Vector2Int a: return Json.Arr(a.x, a.y);
                case Vector3Int a: return Json.Arr(a.x, a.y, a.z);
                case Quaternion a: return Json.Q(a);
                case Color a: return Json.C(a);
                case Color32 a: return Json.Arr(a.r, a.g, a.b, a.a);
                case Rect a: return new JObject { ["x"] = a.x, ["y"] = a.y, ["w"] = a.width, ["h"] = a.height };
                case RectInt a: return new JObject { ["x"] = a.x, ["y"] = a.y, ["w"] = a.width, ["h"] = a.height };
                case Bounds a: return new JObject { ["center"] = Json.V3(a.center), ["size"] = Json.V3(a.size) };
                case BoundsInt a: return new JObject { ["min"] = Json.Arr(a.xMin, a.yMin, a.zMin), ["size"] = Json.Arr(a.size.x, a.size.y, a.size.z) };
                case Matrix4x4 a: return Json.M(a);
                case LayerMask a: return a.value;
                case IntPtr _: return TypeOnly(type);
                case UIntPtr _: return TypeOnly(type);
            }
            if (type.IsPrimitive)
            {
                return JToken.FromObject(v);
            }
            if (v is Delegate || v is IEnumerator || v is YieldInstruction || v is Type || v is MemberInfo ||
                type.IsPointer || v is AnimationCurve || v is Gradient)
            {
                return TypeOnly(type);
            }

            if (v is Array array)
            {
                if (array.Rank > 1)
                {
                    var lengths = new JArray();
                    for (var i = 0; i < array.Rank; i++)
                    {
                        lengths.Add(array.GetLength(i));
                    }
                    return new JObject { ["$multidim"] = lengths };
                }
                return Sequence(array, array.Length, depth);
            }
            if (v is IDictionary dict)
            {
                return Pairs(dict, depth);
            }
            if (v is ICollection collection)
            {
                return Sequence(collection, collection.Count, depth);
            }
            var countProp = GenericCollectionCount(type);
            if (countProp != null)
            {
                return Sequence((IEnumerable)v, (int)countProp.GetValue(v), depth);
            }

            if (depth >= _maxDepth)
            {
                return TypeOnly(type);
            }
            if (!type.IsValueType && !_visiting.Add(v))
            {
                return new JObject { ["$type"] = type.FullName, ["$cycle"] = true };
            }
            try
            {
                return new JObject { ["$type"] = type.FullName, ["fields"] = FieldsOf(v, depth + 1) };
            }
            finally
            {
                if (!type.IsValueType)
                {
                    _visiting.Remove(v);
                }
            }
        }

        private JToken Sequence(IEnumerable items, int length, int depth)
        {
            var arr = new JArray();
            var limit = Math.Min(length, _maxItems);
            var i = 0;
            foreach (var item in items)
            {
                if (i++ >= limit)
                {
                    break;
                }
                arr.Add(Value(item, depth));
            }
            if (length > _maxItems)
            {
                return new JObject { ["$truncated"] = length, ["items"] = arr };
            }
            return arr;
        }

        private JToken Pairs(IDictionary dict, int depth)
        {
            var arr = new JArray();
            var i = 0;
            foreach (DictionaryEntry kv in dict)
            {
                if (i++ >= _maxItems)
                {
                    return new JObject { ["$truncated"] = dict.Count, ["items"] = arr };
                }
                arr.Add(new JArray(Value(kv.Key, depth), Value(kv.Value, depth)));
            }
            return arr;
        }

        // HashSet<T> and similar implement only the generic ICollection<T>.
        // Lazy IEnumerable sequences are not enumerated because they can run code.
        private PropertyInfo GenericCollectionCount(Type type)
        {
            if (_countCache.TryGetValue(type, out var cached))
            {
                return cached;
            }
            var iface = type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICollection<>));
            var prop = iface?.GetProperty("Count");
            _countCache[type] = prop;
            return prop;
        }

        private static JObject TypeOnly(Type type) => new JObject { ["$type"] = type.FullName };

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
