using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// Prototype: a top-down area picture → a floor item with one frame per tile → a zone with each tile's floor placed
    /// (tiles under <c>min</c> coverage left empty), optionally walls on the empty tiles along the edge. Writes into a
    /// scratch campaign and renders the zone (floor-map.png).
    /// </summary>
    internal static class FloorMap
    {
        public static void Run(GameRuntime game, string picture, int tilesX, int tilesY, string campaign, float min, string wall)
        {
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var image = CampaignAssets.LoadImage(picture);
            var tiles = CampaignAssets.MapToIsometric(image, tilesX, tilesY, out var coverage);
            for (int y = 0; y < tilesY; y++)
                Console.WriteLine(string.Join(" ", Enumerable.Range(0, tilesX).Select(x => $"{coverage[x, y] * 100,3:0}%")));
            var assets = new CampaignAssets(game, campaign);
            var name = Path.GetFileNameWithoutExtension(picture);
            assets.Save(new Asset { Id = name, Name = name, Kind = AssetKind.Floor, Image = tiles, Columns = tilesX, Rows = tilesY });

            var blueprints = new Blueprints(game);
            var floor = blueprints.Campaign(campaign).Single();
            var doc = ZoneDocument.New(game, "floor_map", tilesX + 2, tilesY + 2, blueprints, null, null);
            var area = doc.Area(0);
            var filled = new bool[tilesX + 2, tilesY + 2];
            for (int y = 0; y < tilesY; y++)
                for (int x = 0; x < tilesX; x++)
                    if (coverage[x, y] >= min)
                    {
                        var e = doc.Place(area, blueprints, floor, new Vector3(x + 1, y + 1, 0));
                        e.Prop("Aspects").Items().First(a => { try { a.Get("SEA:M"); return true; } catch (MissingMemberException) { return false; } }).Set("SEA:F", new Point(x, y));
                        filled[x + 1, y + 1] = true;
                    }
            if (wall != null)
            {
                var wallBlueprint = blueprints.All.First(b => string.Equals(b.Path, wall, StringComparison.OrdinalIgnoreCase));
                var walls = new System.Collections.Generic.List<object>();
                for (int y = 0; y < tilesY + 2; y++)
                    for (int x = 0; x < tilesX + 2; x++)
                        if (!filled[x, y] && new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) }
                                .Any(d => x + d.Item1 >= 0 && y + d.Item2 >= 0 && x + d.Item1 < tilesX + 2 && y + d.Item2 < tilesY + 2 && filled[x + d.Item1, y + d.Item2]))
                            walls.Add(doc.Place(area, blueprints, wallBlueprint, new Vector3(x, y, 0)));
                doc.ConnectWalls(area, walls);
                Console.WriteLine($"{walls.Count} walls");
            }
            foreach (var wp in doc.Waypoints(area).ToList()) doc.DeleteWaypoint(wp);
            var sprites = new SpriteLibrary(game);
            sprites.SetCampaigns(new[] { campaign });
            var scene = new ZoneRenderer(game, sprites).Render(doc.Zone, doc.Layer, 0, new RenderOptions { Overlays = false });
            var output = Path.Combine(campaign, $"floor-map-{tilesX}x{tilesY}{(wall != null ? "-walls" : "")}.png");
            scene.Canvas.SavePng(output);
            Console.WriteLine($"{scene.SpriteCount} sprites, {scene.MissingModels} missing → {output}");
        }
    }
}
