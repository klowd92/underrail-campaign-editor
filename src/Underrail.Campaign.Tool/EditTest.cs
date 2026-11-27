using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>Exercises entity editing on a copy of cc7: place blueprints, move, remove, save, reload, render.</summary>
    internal static class EditTest
    {
        public static void Run(GameRuntime game, string outDir)
        {
            var sw = Stopwatch.StartNew();
            var blueprints = new Blueprints(game);
            Console.WriteLine($"templates: {blueprints.TemplateIds.Count} ({string.Join(" ", blueprints.TemplateIds.OrderBy(x => x))})");
            var all = blueprints.All;
            Console.WriteLine($"blueprints: {all.Count} in {sw.ElapsedMilliseconds} ms");
            foreach (var g in all.GroupBy(b => b.Template).OrderByDescending(g => g.Count()).Take(12))
                Console.WriteLine($"  {g.Key,-8} {g.Count(),5}  e.g. {g.First().Path} ({g.First().Model})");

            var zones = new Zones(game);
            var entities = new Entities(game);
            var source = Path.Combine(game.DataDirectory, @"Maps\Locale\Static");
            var zone = zones.ReadZone(Path.Combine(source, "cc7.uz"));
            var layer = zones.ReadLayer(Path.Combine(source, "cc7_L1.uzl"));
            var area = Zones.Area(zone);

            var rock = all.First(b => b.Model != null && b.Model.EndsWith("ClassicRock", StringComparison.OrdinalIgnoreCase));
            foreach (var (x, y) in new[] { (6, 9), (8, 10), (10, 8) })
            {
                var e = blueprints.Create(rock);
                e.SetProp("Location", new Vector3(x, y, 0));
                entities.Add(area, e);
            }
            Console.WriteLine($"placed 3 x {rock.Path}");

            var barrel = Zones.FindEntity(layer, area, "Barrel");
            Zones.LayerEntities(layer, area).Remove(barrel);
            Console.WriteLine("removed the layer's Barrel");

            var crate = area.Prop("Entities").Items().First(e => e.Prop("Aspects").Items().Any(a =>
                (a.GetType().GetField("a")?.GetValue(a) as string ?? "").Length >= 0) && ((Vector3)e.Prop("Location")).X == 9 && !(bool)e.Prop("IsFloor"));
            var before = (Vector3)crate.Prop("Location");
            entities.Move(crate, before + new Vector3(0, 2, 0));
            Console.WriteLine($"moved an object from {before} to {crate.Prop("Location")}");

            Directory.CreateDirectory(outDir);
            var zonePath = Path.Combine(outDir, "edit_test.uz");
            var layerPath = Path.Combine(outDir, "edit_test_L1.uzl");
            zones.WriteZone(zonePath, zone);
            zones.WriteLayer(layerPath, layer);
            var reread = zones.ReadZone(zonePath);
            int rocks = Zones.Area(reread).Prop("Entities").Items().Count(e => e.Prop("Aspects").Items().Any(a =>
            { try { return (a.Get("SEA:M") as string ?? "").EndsWith("ClassicRock"); } catch (MissingMemberException) { return false; } }));
            Console.WriteLine($"saved and reloaded: {rocks} rocks");

            var renderer = new ZoneRenderer(game, new SpriteLibrary(game));
            renderer.Render(reread, zones.ReadLayer(layerPath), 0).Canvas.SavePng(Path.Combine(outDir, "edit_test.png"));
            Console.WriteLine($"rendered edit_test.png ({sw.ElapsedMilliseconds} ms total)");
        }
    }
}
