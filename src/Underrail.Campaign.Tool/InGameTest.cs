using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// Prepares an in-game check of campaign art: a test campaign holding a two-frame pillar (made as in asset-test), and
    /// pillars placed on every few free tiles of a zone of another campaign. Back up that zone first; restore it after.
    /// </summary>
    internal static class InGameTest
    {
        public static void Run(GameRuntime game, string testCampaign, string zoneCampaign, string zoneName, int every)
        {
            AssetTest.MakeTestAssets(game, testCampaign);
            var blueprints = new Blueprints(game);
            var pillar = blueprints.Campaign(testCampaign).Single(b => b.Path.EndsWith("pillar"));
            var entry = ZoneDocument.Catalog(game, new[] { zoneCampaign }).Single(z => z.Name == zoneName);
            var doc = ZoneDocument.Open(game, entry);
            var area = doc.Area(0);
            var size = area.Prop("Size");
            int w = size.Get<int>("W"), h = size.Get<int>("H");
            var blocked = ZoneCheck.BlockedTiles(area, w, h);
            int placed = 0;
            for (int x = 1; x < w; x += every)
                for (int y = 1; y < h; y += every)
                    if (blocked[x, y] == null)
                    {
                        var e = doc.Place(area, blueprints, pillar, new Vector3(x, y, 0));
                        e.Set("E2:N", $"pillar {x},{y}");
                        placed++;
                    }
            doc.Save(zoneCampaign);
            Console.WriteLine($"placed {placed} pillars in {zoneName} ({w}x{h}), saved to {doc.Entry.ZonePath}");
        }
    }
}
