using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Finds the first object with a serialization tag inside a data file and prints its fields in depth (to copy
    /// the game's own use of a condition, action or job).</summary>
    internal static class Tree
    {
        public static void Run(GameRuntime game, string file, string rootTag, string tag, int skip)
        {
            var root = game.Read(file, rootTag);
            var target = game.TypeForTag(tag);
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            object found = null;
            void Find(object o, int depth)
            {
                if (found != null || o == null || depth > 40 || o is string || o.GetType().IsPrimitive || o.GetType().IsEnum || !seen.Add(o)) return;
                if (target.IsInstanceOfType(o)) { if (skip-- <= 0) { found = o; return; } }
                if (o is IEnumerable e && !(o is string)) foreach (var x in e) Find(x is DictionaryEntry de ? de.Value : x, depth + 1);
                foreach (var f in Fields(o.GetType())) Find(f.GetValue(o), depth + 1);
            }
            Find(root, 0);
            if (found == null) { Console.WriteLine($"no {tag} in {file}"); return; }
            seen.Clear();
            Print(game, found, "", 0, seen);
        }

        private static IEnumerable<FieldInfo> Fields(Type t)
        {
            for (; t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!f.FieldType.IsPointer) yield return f;
        }

        private static void Print(GameRuntime game, object o, string indent, int depth, HashSet<object> seen)
        {
            var tag = Data.TagOf(game, o.GetType());
            Console.WriteLine($"{indent}{o.GetType().Name}{(tag != null ? $" [{tag}]" : "")}");
            if (depth > 8 || !seen.Add(o)) return;
            if (o is IEnumerable e && !(o is string))
            {
                int i = 0;
                foreach (var x in e) { if (i++ > 20) break; Value(game, $"[{i - 1}]", x is DictionaryEntry de ? de.Value : x, indent + "  ", depth, seen); }
            }
            foreach (var f in Fields(o.GetType()))
                Value(game, f.DeclaringType.Name + "." + f.Name, f.GetValue(o), indent + "  ", depth, seen);
        }

        private static void Value(GameRuntime game, string name, object v, string indent, int depth, HashSet<object> seen)
        {
            if (v == null) { Console.WriteLine($"{indent}{name} = null"); return; }
            var t = v.GetType();
            if (v is string || t.IsPrimitive || t.IsEnum || v is Guid || v is decimal) { Console.WriteLine($"{indent}{name} = {(v is string ? "\"" + v + "\"" : v)}"); return; }
            if (t.Namespace != null && (t.Namespace.StartsWith("System.Reflection") || t.Namespace.StartsWith("System.Runtime"))) return;
            Console.Write($"{indent}{name}: ");
            Print(game, v, indent, depth + 1, seen);
        }

        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }
    }
}
