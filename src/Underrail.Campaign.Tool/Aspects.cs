using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Prints the aspects of layer entities (by name, or all characters with a dialog) and their simple values, to
    /// compare a campaign entity with the game's.</summary>
    internal static class Aspects
    {
        public static void Run(GameRuntime game, string layerPath, string name)
        {
            var layer = new Zones(game).ReadLayer(layerPath);
            foreach (var areaLayer in layer.Get("ZL:AL").Items())
                foreach (var e in ((IEnumerable)areaLayer.Prop("Entities")).Cast<object>())
                {
                    var aspects = e.Prop("Aspects").Items().ToList();
                    bool talks = aspects.Any(a => Data.TagOf(game, a.GetType()) == "LCAEA");
                    if (name != null ? (string)e.Get("E2:N") != name : !talks) continue;
                    Console.WriteLine($"{e.Get("E2:N")} ({Data.TagOf(game, e.GetType())})");
                    foreach (var a in aspects)
                        Console.WriteLine($"  {Data.TagOf(game, a.GetType()),-8} {Values(a)}");
                    if (name == null) return;
                }
        }

        private static string Values(object o)
        {
            var parts = new System.Collections.Generic.List<string>();
            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var v = f.GetValue(o);
                    if (v == null || v is string || v.GetType().IsPrimitive || v.GetType().IsEnum)
                        parts.Add($"{t.Name}.{f.Name}={(v == null ? "null" : v is string s ? "\"" + s + "\"" : v)}");
                }
            return string.Join(" ", parts);
        }
    }
}
