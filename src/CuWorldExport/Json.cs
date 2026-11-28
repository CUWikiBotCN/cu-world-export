using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuWorldExport
{
    internal static class Json
    {
        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        internal static JArray Arr(params float[] v)
        {
            var a = new JArray();
            foreach (var x in v)
            {
                a.Add(x);
            }
            return a;
        }

        internal static JArray Arr(params int[] v)
        {
            var a = new JArray();
            foreach (var x in v)
            {
                a.Add(x);
            }
            return a;
        }

        internal static JArray V2(Vector2 v) => Arr(v.x, v.y);
        internal static JArray V3(Vector3 v) => Arr(v.x, v.y, v.z);
        internal static JArray V4(Vector4 v) => Arr(v.x, v.y, v.z, v.w);
        internal static JArray Q(Quaternion q) => Arr(q.x, q.y, q.z, q.w);
        internal static JArray C(Color c) => Arr(c.r, c.g, c.b, c.a);

        internal static JArray M(Matrix4x4 m)
        {
            var a = new JArray();
            for (var i = 0; i < 16; i++)
            {
                a.Add(m[i]);
            }
            return a;
        }

        internal static JObject Bounds(Bounds b) => new JObject { ["min"] = V3(b.min), ["max"] = V3(b.max) };

        internal static byte[] Bytes(JToken token) => Utf8.GetBytes(token.ToString(Formatting.None));

        internal static string Line(JToken token) => token.ToString(Formatting.None);
    }
}
