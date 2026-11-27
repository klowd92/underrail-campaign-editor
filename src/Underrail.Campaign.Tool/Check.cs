using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Runs the editor's zone check on zones of a campaign (all of them by default) or of the game, by name.</summary>
    internal static class Check
    {
        /// <param name="args">Zone names, and <c>--requires &lt;folder&gt;</c> (repeatable) for campaigns this one is built on: their
        /// zones, locale definitions, dialogs and quests count as present, as in the package check.</param>
        public static int Run(GameRuntime game, string campaignFolder, string[] args)
        {
            var requires = new List<string>();
            var zoneNames = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--requires", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    requires.Add(Path.GetFullPath(args[++i]).TrimEnd('\\'));
                else
                    zoneNames.Add(args[i]);
            }
            var own = Directory.Exists(campaignFolder) ? new[] { Path.GetFullPath(campaignFolder).TrimEnd('\\') } : new string[0];
            var catalog = ZoneDocument.Catalog(game, own.Concat(requires));
            var ownSource = own.Length > 0 ? Path.GetFileName(own[0]) : null;
            var entries = zoneNames.Count > 0
                ? zoneNames.Select(n => catalog.FirstOrDefault(z => string.Equals(z.Name, n, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"No zone '{n}'.")).ToList()
                : catalog.Where(z => z.Source == ownSource).ToList();
            int errors = 0;
            var renderer = new Underrail.Campaign.Core.Rendering.ZoneRenderer(game, new Underrail.Campaign.Core.Rendering.SpriteLibrary(game));
            foreach (var entry in entries)
            {
                var doc = ZoneDocument.Open(game, entry);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var problems = ZoneCheck.Run(game, doc, catalog, campaignFolder, alsoInstalled: requires);
                // Things walls hide in the game's view: drawn as the game draws them.
                for (int a = 0; a < doc.Zone.Prop("Areas").Items().Count(); a++)
                    problems.AddRange(ZoneCheck.HiddenBehindWalls(game, renderer.BuildScene(doc.Zone, doc.Layer, a), a));
                Console.WriteLine($"{entry.Name} [{entry.Source}]: {(problems.Count == 0 ? "no problems" : $"{problems.Count} problems")} ({watch.ElapsedMilliseconds} ms)");
                foreach (var p in problems)
                    Console.WriteLine("  " + p);
                errors += problems.Count(p => p.Severity == Severity.Error);
            }
            return errors > 0 ? 3 : 0;
        }
    }
}

namespace Underrail.Campaign.Tool
{
    using System.Collections.Generic;
    using Microsoft.Xna.Framework;

    /// <summary>The zone check finds each kind of mistake, and nothing in a clean zone.</summary>
    internal static class ZoneCheckTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Expect(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            var blueprints = new Blueprints(game);
            var floor = blueprints.All.First(b => b.Path == @"floor\cavelux");
            var wall = blueprints.All.First(b => b.Path == @"walls\cavelux");
            var catalog = ZoneDocument.Catalog(game, new[] { campaign });
            var doc = ZoneDocument.New(game, "test_check", 12, 8, blueprints, floor, null);
            var area = doc.Area(0);

            Expect(ZoneCheck.Run(game, doc, catalog, campaign, "test_check").Count == 0, "a new zone (locale pending) has no problems");
            var noLocale = ZoneCheck.Run(game, doc, catalog, campaign);
            Expect(noLocale.Count == 1 && noLocale[0].Message.Contains("no locale definition"), "a zone without a locale definition");

            foreach (var x in new[] { 3, 4, 5 }) doc.Place(area, blueprints, wall, new Vector3(x, 1, 0));
            doc.AddExit(area, "Nowhere", new Point(0, 0), 1, 1, "", "");
            doc.AddExit(area, "NoZone", new Point(0, 1), 1, 1, "no_such_zone", "Start");
            doc.AddExit(area, "NoWaypoint", new Point(0, 2), 1, 1, "cc7", "NoSuchWaypoint");
            doc.AddExit(area, "Outside", new Point(20, 20), 2, 2, "cc7", "FromWest");
            doc.AddExit(area, "Walled", new Point(3, 1), 2, 1, "cc7", "FromWest");
            doc.AddExit(area, "ToPit", new Point(0, 3), 1, 1, "test_check", "Pit");
            doc.AddWaypoint(area, "Pit", new Vector3(5, 1, 0), "South");
            doc.AddWaypoint(area, "Start", new Vector3(2, 2, 0), "South");
            doc.AddWaypoint(area, "Far", new Vector3(30, 30, 0), "South");

            var problems = ZoneCheck.Run(game, doc, catalog, campaign, "test_check");
            foreach (var p in problems) Console.WriteLine("     " + p);
            bool Has(Severity s, string subject, string phrase)
                => problems.Any(p => p.Severity == s && p.Message.Contains(subject) && p.Message.Contains(phrase));
            Expect(Has(Severity.Error, "'Nowhere'", "leads nowhere"), "exit without a destination");
            Expect(Has(Severity.Error, "'NoZone'", "doesn't exist"), "exit to a missing zone");
            Expect(Has(Severity.Error, "'NoWaypoint'", "doesn't have"), "exit to a missing waypoint");
            Expect(Has(Severity.Error, "'Outside'", "outside the area"), "exit outside the area");
            Expect(Has(Severity.Warning, "'Walled'", "nobody can walk on"), "exit covered by walls");
            Expect(Has(Severity.Warning, "'Pit'", "nobody can stand there"), "arrival waypoint in a wall");
            Expect(Has(Severity.Error, "'Start'", "Two waypoints"), "duplicate waypoint name");
            Expect(Has(Severity.Error, "'Far'", "outside the area"), "waypoint outside the area");
            Expect(problems.Count == 8, $"nothing else ({problems.Count} problems)");

            // Paths: a wall across the zone cuts the arrival waypoint off from one exit, not from the other.
            var cut = ZoneDocument.New(game, "test_path", 12, 8, blueprints, floor, null);
            var cutArea = cut.Area(0);
            for (int y = 0; y < 8; y++) cut.Place(cutArea, blueprints, wall, new Vector3(6, y, 0));
            cut.AddWaypoint(cutArea, "Arrive", new Vector3(2, 3, 0), "South");
            cut.AddExit(cutArea, "Cut", new Point(10, 3), 1, 1, "test_path", "Arrive");
            cut.AddExit(cutArea, "Near", new Point(1, 5), 1, 1, "test_path", "Arrive");
            var paths = ZoneCheck.Run(game, cut, catalog, campaign, "test_path");
            foreach (var p in paths) Console.WriteLine("     " + p);
            Expect(paths.Count == 1 && paths[0].Message.Contains("No path leads to exit 'Cut'") && paths[0].Message.Contains("'Arrive'"),
                "an exit no path leads to from the arrival waypoint (and none for the reachable one)");

            // Story layers: cc_FLCave's tunnel mouth is open in its _L1, and filled with rocks by cc_flcave_l2 (in saves past that point).
            var cave = ZoneDocument.Open(game, catalog.Single(z => z.Name.Equals("cc_FLCave", StringComparison.OrdinalIgnoreCase)));
            var caveArea = cave.Area(0);
            cave.AddWaypoint(caveArea, "Mouth", new Vector3(3, 9, 0), "South");
            cave.AddExit(caveArea, "ToMouth", new Point(15, 3), 1, 1, cave.Name, "Mouth");
            cave.AddExit(caveArea, "Tunnel", new Point(2, 7), 3, 1, "cc7", "FromWest");
            var story = ZoneCheck.Run(game, cave, catalog, campaign);
            foreach (var p in story) Console.WriteLine("     " + p);
            Expect(story.Any(p => p.Message.Contains("cc_flcave_l2") && p.Message.Contains("'Mouth'") && p.Message.Contains("nobody can stand there")),
                "a story layer covering the arrival waypoint");
            Expect(story.Any(p => p.Message.Contains("cc_flcave_l2") && p.Message.Contains("'Tunnel'")), "a story layer covering an exit");
            Expect(!story.Any(p => !p.Message.Contains("cc_flcave_l2") && (p.Message.Contains("'Mouth'") || p.Message.Contains("'Tunnel'"))),
                "nothing about them without the story layer");
        }
    }
}
