using System;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Prints a zone and its layer as the game's runtime objects see them (for investigating the model).</summary>
    internal static class Explore
    {
        public static void Run(GameRuntime game, string zonePath, string layerPath)
        {
            var zone = game.Read(zonePath, "Z");
            Console.WriteLine($"zone {zone.Get("E2:N")} id {zone.Get("E2:I")} type {zone.GetType().Name}");
            foreach (var w in zone.Prop("Waypoints").Items())
                Console.WriteLine($"  waypoint {w.Prop("Name")} at {w.Prop("Location")} area {w.Prop("AreaName")} layer {w.Prop("Layer")} dir {w.Prop("Direction")}");
            foreach (var area in zone.Prop("Areas").Items())
            {
                Console.WriteLine($"  area {area.Get("E2:N")} size {area.Prop("Size")} entities {area.Prop("Entities").Items().Count()}");
                foreach (var t in area.Prop("Triggers").Items())
                    Console.WriteLine($"    trigger {Data.TagOf(game, t.GetType())} '{t.Prop("Name")}' at {t.Prop("Location")} size {t.Prop("Size")} layer {t.Prop("Layer")}");
            }
            if (layerPath == null)
                return;
            var layer = game.Read(layerPath, "ZL");
            Console.WriteLine($"layer zone id {layer.Get("ZL:ZI")}");
            foreach (var al in layer.Get("ZL:AL").Items())
            {
                Console.WriteLine($"  area layer {al.Prop("AreaId")} entities {al.Prop("Entities").Items().Count()} triggers {al.Prop("Triggers").Items().Count()}");
                foreach (var e in al.Prop("Entities").Items())
                {
                    var aspects = e.Prop("Aspects");
                    var tags = aspects.Items().Select(a => Data.TagOf(game, a.GetType())).ToList();
                    Console.WriteLine($"    {Data.TagOf(game, e.GetType())} '{e.Get("E2:N")}' at {e.Prop("Location")} [{string.Join(",", tags)}] aspects:{aspects.GetType().Name}");
                }
            }
        }
    }
}
