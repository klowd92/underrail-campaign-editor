using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>The editor's document operations end to end, into a scratch campaign folder.</summary>
    internal static class DocTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var blueprints = new Blueprints(game);
            var renderer = new ZoneRenderer(game, new SpriteLibrary(game));

            var entry = ZoneDocument.Catalog(game, new[] { campaign }).Single(z => z.Name == "cc7");
            Check(entry.Source == "game" && entry.LayerPath != null && entry.DisplayName != null, $"catalog: {entry} ({entry.Source})");
            var doc = ZoneDocument.Open(game, entry);
            var area = doc.Area(0);
            var scene = renderer.BuildScene(doc.Zone, doc.Layer, 0);
            int before = scene.Entities.Count();

            var rock = blueprints.All.First(b => b.Model != null && b.Model.EndsWith("ClassicRock"));
            var placed = doc.Place(area, blueprints, rock, new Vector3(6, 9, 0));
            scene.Add(placed);
            Check(!doc.IsLayerEntity(area, placed) && doc.ZoneDirty && !doc.LayerDirty, "static blueprint goes into the zone");
            var locker = blueprints.All.First(b => b.Template == "CntT");
            var container = doc.Place(area, blueprints, locker, new Vector3(7, 9, 0));
            scene.Add(container);
            Check(doc.IsLayerEntity(area, container) && doc.LayerDirty, $"container blueprint ({locker.Path}) goes into the layer");
            doc.Move(area, placed, new Vector3(6, 10, 0));
            scene.Update(placed);
            Check((Vector3)placed.Prop("Location") == new Vector3(6, 10, 0), "move");
            var mac = Zones.FindEntity(doc.Layer, area, "Mac");
            doc.Delete(area, mac);
            scene.Remove(mac);
            Check(!doc.IsLayerEntity(area, mac), "delete a layer entity");
            Check(scene.Entities.Count() == before + 1, "scene follows the edits");

            doc.Save(campaign);
            var folder = Path.Combine(campaign, @"data\Maps\Locale\Static");
            Check(File.Exists(Path.Combine(folder, "cc7.uz")) && File.Exists(Path.Combine(folder, "cc7_L1.uzl")) && !doc.Dirty, "save writes zone and layer into the campaign");
            var reopened = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new[] { campaign }).Single(z => z.Name == "cc7"));
            Check(reopened.Entry.Source == Path.GetFileName(campaign), "catalog prefers the campaign's copy");
            Check(Zones.LayerEntities(reopened.Layer, reopened.Area(0)).Cast<object>().All(e => (string)e.Get("E2:N") != "Mac"), "reloaded layer has no Mac");

            // A zone edited only in its static part keeps the game's layer.
            var jy = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new[] { campaign }).Single(z => z.Name == "jy1"));
            var jyArea = jy.Area(0);
            jy.Place(jyArea, blueprints, rock, new Vector3(14, 14, 0));
            jy.Save(campaign);
            Check(File.Exists(Path.Combine(folder, "jy1.uz")) && !File.Exists(Path.Combine(folder, "jy1_L1.uzl")), "static-only edit leaves the game's layer alone");

            reopened.SaveAsNew(campaign, "test_newzone");
            var world = new World(game);
            world.SaveCampaignLocale(campaign, world.NewLocaleLike("test_newzone", "Test Zone", "cc7"));
            var locales = world.ReadCampaignLocales(campaign);
            Check(locales.Count == 1 && (string)locales[0].Prop("Id") == "test_newzone" && (string)locales[0].Prop("LocaleType") == "Shacks", "locale definition written");
            Check(File.Exists(Path.Combine(folder, "test_newzone.uz")) && Zones.Name(reopened.Zone) == "test_newzone", "save as new zone");
            Check(ZoneDocument.Catalog(game, new[] { campaign }).Any(z => z.Name == "test_newzone"), "new zone is in the catalog");
            var s2 = renderer.BuildScene(reopened.Zone, reopened.Layer, 0);
            s2.Draw(s2.Canvas.Bounds);
            s2.Canvas.SavePng(Path.Combine(campaign, "test_newzone.png"));
            Check(s2.SpriteCount > 200, $"new zone renders ({s2.SpriteCount} sprites)");
        }
    }
}

namespace Underrail.Campaign.Tool
{
    /// <summary>Blank zones, walls, exits and waypoints.</summary>
    internal static class NewZoneTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { System.Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) System.Environment.ExitCode = 1; }
            var blueprints = new Blueprints(game);
            var floor = blueprints.All.First(b => b.Path == @"floor\cavelux");
            var wall = blueprints.All.First(b => b.Path == @"walls\cavelux");
            var lighting = Zones.Area(new Zones(game).ReadZone(Path.Combine(game.DataDirectory, @"Maps\Locale\Static\cc7.uz")));
            var doc = ZoneDocument.New(game, "test_blank", 14, 10, blueprints, floor, lighting);
            var area = doc.Area(0);
            Check(area.Prop("Entities").Items().Count() == 140 && doc.Layer != null, "blank 14x10 zone with floor and a layer");
            Check(doc.Waypoints(area).Any(w => (string)w.Prop("Name") == "Start"), "Start waypoint");

            var probe = doc.Place(area, blueprints, wall, new Vector3(11, 8, 0));
            Check(new Entities(game).OnTile(area, 11, 8).Contains(probe), "placed entity is registered on its tile");
            doc.Delete(area, probe);
            Check(!new Entities(game).OnTile(area, 11, 8).Contains(probe), "deleted entity is unregistered");
            var walls = new System.Collections.Generic.List<object>();
            for (int x = 2; x <= 8; x++) walls.Add(doc.Place(area, blueprints, wall, new Vector3(x, 2, 0)));
            for (int y = 3; y <= 6; y++) walls.Add(doc.Place(area, blueprints, wall, new Vector3(8, y, 0)));
            var changed = doc.ConnectWalls(area, walls);
            var frames = walls.Select(w => (Point)w.Prop("Aspects").Items().First(a => { try { a.Get("SEA:M"); return true; } catch (MissingMemberException) { return false; } }).Get("SEA:F")).Distinct().Count();
            Check(changed.Count > 0 && frames >= 3, $"walls connect ({changed.Count} frames changed, {frames} distinct frames)");

            var exit = doc.AddExit(area, "GoCity", new Point(0, 4), 1, 3, "cc10", "FromHideout");
            doc.SetTriggerBounds(exit, new Point(0, 5), 1, 4);
            Check(doc.ExitDestination(exit) == ("cc10", "FromHideout") && ((Point)exit.Prop("Location")).Y == 5, "exit added and moved");
            var wp = doc.AddWaypoint(area, "FromCity", new Vector3(1, 6, 0), "East");
            doc.SetWaypoint(wp, "FromTheCity", new Vector3(1, 7, 0), "Southeast");
            doc.DeleteWaypoint(wp);
            Check(!doc.Waypoints(area).Contains(wp), "waypoint deleted");
            doc.RestoreWaypoint(wp);
            Check(doc.Waypoints(area).Any(w => (string)w.Prop("Name") == "FromTheCity"), "waypoint restored");
            doc.DeleteTrigger(area, exit);
            doc.RestoreTrigger(area, exit);
            var victim = walls[0];
            doc.Delete(area, victim);
            doc.Restore(area, victim, false);
            Check(area.Prop("Entities").Items().Contains(victim), "entity restored");

            doc.Save(campaign);
            var entry = ZoneDocument.Catalog(game, new[] { campaign }).Single(z => z.Name == "test_blank");
            var reopened = ZoneDocument.Open(game, entry);
            var a2 = reopened.Area(0);
            Check(a2.Prop("Triggers").Items().Count() == 1 && reopened.Waypoints(a2).Count() == 2 && entry.LayerPath != null, "saved and reloaded: 1 exit, 2 waypoints, layer file");
            var renderer = new ZoneRenderer(game, new SpriteLibrary(game));
            var scene = renderer.Render(reopened.Zone, reopened.Layer, 0);
            scene.Canvas.SavePng(Path.Combine(campaign, "test_blank.png"));
            Check(scene.MissingModels == 0, $"renders ({scene.SpriteCount} sprites)");
        }
    }
}
