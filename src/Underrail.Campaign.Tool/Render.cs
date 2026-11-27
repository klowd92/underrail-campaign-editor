using System;
using System.Diagnostics;
using System.Linq;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    internal static class Render
    {
        public static void Run(GameRuntime game, string[] args)
        {
            var files = args.Where((a, i) => !a.StartsWith("--") && (i == 0 || args[i - 1] != "--campaign")).ToList();
            string zonePath = files[0];
            string layerPath = files.FirstOrDefault(f => f.EndsWith(".uzl", StringComparison.OrdinalIgnoreCase));
            string output = files.First(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
            int area = files.Select(f => int.TryParse(f, out int n) ? n : -1).FirstOrDefault(n => n >= 0);
            var options = new RenderOptions { EditorOnlySprites = args.Contains("--editor"), Overlays = !args.Contains("--no-overlays") };

            var sw = Stopwatch.StartNew();
            var zones = new Zones(game);
            var zone = zones.ReadZone(zonePath);
            var layer = layerPath != null ? zones.ReadLayer(layerPath) : null;
            var sprites = new SpriteLibrary(game);
            // A campaign's zone (<campaign>\data\Maps\...) shows with that campaign's own art; --campaign adds others.
            var campaigns = args.SkipWhile(a => a != "--campaign").Skip(1).Take(1).ToList();
            int dataAt = zonePath.IndexOf(@"\data\Maps\", StringComparison.OrdinalIgnoreCase);
            if (dataAt > 0 && !System.IO.Path.GetFullPath(zonePath.Substring(0, dataAt + 5)).TrimEnd('\\').Equals(System.IO.Path.GetFullPath(game.DataDirectory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                campaigns.Insert(0, zonePath.Substring(0, dataAt));
            if (campaigns.Count > 0) sprites.SetCampaigns(campaigns);
            var renderer = new ZoneRenderer(game, sprites);
            var scene = renderer.Render(zone, layer, area, options);
            Console.WriteLine($"{Zones.Name(zone)} area {area}: {scene.SpriteCount} sprites, {scene.MissingModels} missing, " +
                $"{scene.Canvas.Width}x{scene.Canvas.Height}, {sw.ElapsedMilliseconds} ms");
            if (args.Contains("--timing"))
            {
                sw.Restart();
                scene.Draw(scene.Canvas.Bounds);
                long full = sw.ElapsedMilliseconds;
                var entity = scene.Entities.First(e => !(bool)e.Prop("IsFloor"));
                sw.Restart();
                var region = scene.Update(entity);
                Console.WriteLine($"full redraw {full} ms; one entity update {sw.ElapsedMilliseconds} ms (region {region.Width}x{region.Height})");
            }
            scene.Canvas.SavePng(output);
        }
    }
}
