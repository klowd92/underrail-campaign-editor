using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Reads and writes members of game objects without obfuscated names: by serialization key ("E2:N") or by a property
    /// name that survived obfuscation ("Location"). Never hard-code obfuscated names; they change with every game build.
    /// </summary>
    public static class Data
    {
        private static readonly ConcurrentDictionary<(Type, string), FieldInfo> KeyFields = new ConcurrentDictionary<(Type, string), FieldInfo>();

        /// <summary>The field the object's GetObjectData writes under <paramref name="key"/> (searching base types).</summary>
        public static FieldInfo Field(Type type, string key) => KeyFields.GetOrAdd((type, key), k => Il.FieldForKeyInHierarchy(k.Item1, k.Item2));

        public static object Get(this object obj, string key) => Field(obj.GetType(), key).GetValue(obj);

        private static readonly ConcurrentDictionary<(Type, string), (MethodInfo, MethodInfo)> KeyAccessors = new ConcurrentDictionary<(Type, string), (MethodInfo, MethodInfo)>();

        /// <summary>A value by key for types that serialize through methods rather than fields (Il.AccessorsForKey).</summary>
        public static object GetVia(this object obj, string key)
        {
            var (get, _) = KeyAccessors.GetOrAdd((obj.GetType(), key), k => Il.AccessorsForKey(k.Item1, k.Item2));
            return (get ?? throw new MissingMemberException($"{obj.GetType().Name}: no getter for '{key}'")).Invoke(obj, null);
        }

        public static void SetVia(this object obj, string key, object value)
        {
            var (_, set) = KeyAccessors.GetOrAdd((obj.GetType(), key), k => Il.AccessorsForKey(k.Item1, k.Item2));
            (set ?? throw new MissingMemberException($"{obj.GetType().Name}: no setter for '{key}'")).Invoke(obj, new[] { value });
        }
        public static T Get<T>(this object obj, string key) => (T)obj.Get(key);
        public static void Set(this object obj, string key, object value) => Field(obj.GetType(), key).SetValue(obj, value);

        /// <summary>
        /// A public property by its real name, declared anywhere in the hierarchy. Obfuscated overrides are renamed,
        /// so the base declaration's PropertyInfo is used (it dispatches virtually).
        /// </summary>
        public static PropertyInfo Property(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (p != null)
                    return p;
            }
            foreach (var i in type.GetInterfaces())
            {
                var p = i.GetProperty(name);
                if (p != null)
                    return p;
            }
            throw new MissingMemberException(type.Name, name);
        }

        public static object Prop(this object obj, string name) => Property(obj.GetType(), name).GetValue(obj, null);
        public static T Prop<T>(this object obj, string name) => (T)obj.Prop(name);
        public static void SetProp(this object obj, string name, object value) => Property(obj.GetType(), name).SetValue(obj, value, null);

        /// <summary>The serialization tag of a game type ([eiz("TAG")]), found as the type's attribute with one string argument
        /// that the binder resolves back to the type.</summary>
        public static string TagOf(GameRuntime game, Type type)
        {
            foreach (var a in type.GetCustomAttributesData())
            {
                if (a.ConstructorArguments.Count == 1 && a.ConstructorArguments[0].Value is string s)
                {
                    try { if (game.TypeForTag(s) == type) return s; }
                    catch (Exception) { } // another single-string attribute ([cnn("editor form")], ...)
                }
            }
            return null;
        }

        public static IEnumerable<object> Items(this object list)
        {
            foreach (var x in (System.Collections.IEnumerable)list)
                yield return x;
        }
    }
}
