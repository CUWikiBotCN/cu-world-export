using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using Newtonsoft.Json.Linq;

namespace CuWorldExport.Compat
{
    // Mods are read by reflection instead of an assembly reference, so a changed or missing
    // member drops only the data that depends on it instead of breaking the plugin.
    internal sealed class ModReflection
    {
        internal static readonly Type AnyType = null;

        internal readonly string Version;
        internal readonly List<string> MissingMembers = new List<string>();
        private readonly Assembly _assembly;

        private ModReflection(Assembly assembly, string version)
        {
            _assembly = assembly;
            Version = version;
        }

        internal static ModReflection ForLoadedPlugin(string guid)
        {
            if (!Chainloader.PluginInfos.TryGetValue(guid, out var info) || info.Instance == null)
            {
                return null;
            }
            return new ModReflection(info.Instance.GetType().Assembly, info.Metadata.Version.ToString());
        }

        internal Type FindType(string name)
        {
            var type = _assembly.GetType(name, false);
            if (type == null)
            {
                MissingMembers.Add(name);
            }
            return type;
        }

        internal MethodInfo FindPublicStaticMethod(Type type, string name, params Type[] parameterTypes)
        {
            if (type == null)
            {
                return null;
            }
            var method = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == name && ParametersMatch(m.GetParameters(), parameterTypes));
            if (method == null)
            {
                MissingMembers.Add(type.FullName + "." + name);
            }
            return method;
        }

        internal FieldInfo FindStaticField(Type type, string name)
        {
            if (type == null)
            {
                return null;
            }
            var field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null)
            {
                MissingMembers.Add(type.FullName + "." + name);
            }
            return field;
        }

        internal PropertyInfo FindStaticProperty(Type type, string name)
        {
            if (type == null)
            {
                return null;
            }
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (property == null)
            {
                MissingMembers.Add(type.FullName + "." + name);
            }
            return property;
        }

        private static bool ParametersMatch(ParameterInfo[] actual, Type[] expected)
        {
            if (actual.Length != expected.Length)
            {
                return false;
            }
            for (var i = 0; i < actual.Length; i++)
            {
                var type = actual[i].ParameterType;
                var typeWithoutOut = type.IsByRef ? type.GetElementType() : type;
                if (expected[i] != AnyType && typeWithoutOut != expected[i])
                {
                    return false;
                }
            }
            return true;
        }

        internal static object[] ArgsIfFound(MethodInfo tryGetMethod, object key)
        {
            if (tryGetMethod == null)
            {
                return null;
            }
            var args = new object[tryGetMethod.GetParameters().Length];
            args[0] = key;
            return (bool)tryGetMethod.Invoke(null, args) ? args : null;
        }

        internal static IEnumerable List(MethodInfo method) =>
            method?.Invoke(null, null) as IEnumerable ?? Enumerable.Empty<object>();

        internal static object Member(object target, string name)
        {
            if (target == null)
            {
                return null;
            }
            var type = target.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var field = type.GetField(name, flags);
            if (field != null)
            {
                return field.GetValue(target);
            }
            var property = type.GetProperty(name, flags);
            return property != null && property.GetIndexParameters().Length == 0 ? property.GetValue(target) : null;
        }

        internal static JObject WidthAndHeight(object target) => new JObject
        {
            ["width"] = Member(target, "Width") is int w ? (JToken)w : null,
            ["height"] = Member(target, "Height") is int h ? (JToken)h : null,
        };

        internal static JToken ReadSection(ExportContext ctx, string source, string name, Func<JToken> read)
        {
            try
            {
                return read();
            }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                ctx.Error("mods.json/" + source + "/" + name, source, inner);
                return JValue.CreateNull();
            }
        }
    }
}
