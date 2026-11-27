using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// ASCII map of one area, to pick free cells for triggers and entities, by the game's walking rules (<see cref="WalkMap"/>).
    /// . free floor   , something walked over (rubble, a rug)   x floor nobody can walk on (a pit, a ledge, the dark past a
    /// map's edge)   # wall   o object in the way (static or layer)   d door   % blocked only once a story layer is added (--story)
    /// - walkable but not reachable (--from)   T trigger   W waypoint   (blank) nothing: no floor
    /// </summary>
    internal static class Cells
    {
        public const string Usage = "ctool cells <zone.uz> [<layer.uzl>] [area] [--story] [--save <save folder>] [--tile x,y]... [--from x,y|waypoint]";

        public static void Run(GameRuntime game, string[] args)
        {
            string zonePath = args[1], layerPath = null, savePath = null, from = null;
            int areaIndex = 0;
            bool story = false;
            var explain = new List<(int X, int Y)>();
            (int X, int Y) ParseTile(string s)
            {
                var p = s.Split(',');
                if (p.Length != 2 || !int.TryParse(p[0], out int x) || !int.TryParse(p[1], out int y)) throw new ArgumentException($"'{s}' is not a tile x,y.");
                return (x, y);
            }
            for (int i = 2; i < args.Length; i++)
            {
                var a = args[i];
                if (a == "--story") story = true;
                else if (a == "--save" && i + 1 < args.Length) savePath = args[++i];
                else if (a == "--tile" && i + 1 < args.Length) explain.Add(ParseTile(args[++i]));
                else if (a == "--from" && i + 1 < args.Length) from = args[++i];
                else if (a.EndsWith(".uzl", StringComparison.OrdinalIgnoreCase)) layerPath = a;
                else if (int.TryParse(a, out int n)) areaIndex = n;
                else throw new ArgumentException($"Unknown argument '{a}'. {Usage}");
            }

            var zone = game.Read(zonePath, "Z");
            var zoneName = System.IO.Path.GetFileNameWithoutExtension(zonePath); // the file name: what the game's layer files are named after
            var area = zone.Prop("Areas").Items().ElementAt(areaIndex);
            var size = area.Prop("Size");
            int w = size.Get<int>("W"), h = size.Get<int>("H");

            var entities = area.Prop("Entities").Items().Select(e => (e, "zone")).ToList();
            if (savePath != null)
            {
                // The save's own copy of layer 1 replaces the zone's _L1 file once the save has visited the zone.
                var saved = ZoneLayers.ReadSaveLayer(game, savePath, zoneName);
                if (saved == null)
                    Console.WriteLine($"layer: the save hasn't visited {zoneName}; it will start from the zone's _L1 file" + (layerPath != null ? "" : " (none given)"));
                else
                {
                    Console.WriteLine($"layer: the save's own copy of {zoneName}'s layer 1 (lmaps\\{zoneName}_l1.uzl in {savePath})");
                    entities.AddRange(ZoneLayers.AreaEntities(saved, area).Select(e => (e, "save")));
                    layerPath = null;
                }
            }
            if (layerPath != null)
                entities.AddRange(ZoneLayers.AreaEntities(game.Read(layerPath, "ZL"), area).Select(e => (e, "layer")));
            var walk = WalkMap.Build(game, w, h, entities);

            // Story layers: what each would block that isn't blocked yet.
            WalkMap withStory = null;
            var storyLayers = ZoneLayers.ReadStoryLayers(game, zoneName);
            if (storyLayers.Count > 0)
                Console.WriteLine($"story layers the game can add to {zoneName}'s layer 1: {string.Join(", ", storyLayers.Select(l => l.Name))}" + (story ? "" : " (see them with --story)"));
            if (story && storyLayers.Count > 0)
            {
                withStory = WalkMap.Build(game, w, h, entities);
                foreach (var (name, layer) in storyLayers)
                {
                    var added = ZoneLayers.AreaEntities(layer, area);
                    var alone = WalkMap.Build(game, w, h, entities);
                    foreach (var e in added) { withStory.Add(game, e, name); alone.Add(game, e, name); }
                    var newly = added.SelectMany(WalkMap.Tiles).Distinct()
                        .Where(t => walk.Inside(t.X, t.Y) && walk.Blocked(t.X, t.Y) == null && alone.Blocked(t.X, t.Y) != null).ToList();
                    Console.WriteLine($"  {name}: {added.Count} entities" + (newly.Count == 0 ? ", blocks nothing more" : $", blocks {newly.Count} more tiles: {string.Join(" ", newly.OrderBy(t => t.Y).ThenBy(t => t.X).Select(t => $"{t.X},{t.Y}"))}"));
                }
            }

            var map = new char[w, h];
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                {
                    if (walk.Codes[x, y] == null) continue;
                    bool blocks = walk.Blocked(x, y) != null;
                    map[x, y] = walk.Door[x, y] && !blocks ? 'd'
                        : !blocks ? (withStory != null && withStory.Blocked(x, y) != null ? '%' : walk.Thing[x, y] || walk.Wall[x, y] ? ',' : '.')
                        : walk.Wall[x, y] ? '#' : walk.Thing[x, y] ? 'o' : 'x';
                }
            void Mark(int x, int y, char c)
            {
                if (x >= 0 && y >= 0 && x < w && y < h) map[x, y] = c;
            }

            var exits = new List<(string Name, List<(int X, int Y)> Tiles)>();
            var transition = game.TypeForTag("ZTT");
            foreach (var t in area.Prop("Triggers").Items())
            {
                var p = (Point)t.Prop("Location");
                var s = t.Prop("Size");
                var tiles = new List<(int X, int Y)>();
                for (int dx = 0; dx < s.Get<int>("W"); dx++)
                    for (int dy = 0; dy < s.Get<int>("H"); dy++)
                        tiles.Add((p.X + dx, p.Y + dy));
                if (transition.IsInstanceOfType(t)) exits.Add(((string)t.Prop("Name"), tiles));
                Console.WriteLine($"trigger {Data.TagOf(game, t.GetType())} '{t.Prop("Name")}' at {p.X},{p.Y} size {s.Get<int>("W")}x{s.Get<int>("H")}");
            }
            var areaName = (string)area.Get("E2:N");
            var waypoints = zone.Prop("Waypoints").Items().Where(x => (string)x.Prop("AreaName") == areaName)
                .Select(x => (Name: (string)x.Prop("Name"), Tile: ((int)Math.Floor(((Vector3)x.Prop("Location")).X), (int)Math.Floor(((Vector3)x.Prop("Location")).Y)))).ToList();
            foreach (var wp in waypoints)
                Console.WriteLine($"waypoint '{wp.Name}' at {wp.Tile.Item1},{wp.Tile.Item2}" + (walk.Inside(wp.Tile.Item1, wp.Tile.Item2) && walk.Blocked(wp.Tile.Item1, wp.Tile.Item2) != null ? $": nobody can stand there ({walk.Blocked(wp.Tile.Item1, wp.Tile.Item2)})" : ""));

            // Paths from a tile or waypoint: tiles it can't reach are marked, and each exit gets its shortest walk or "no path".
            if (from != null)
            {
                var wp = waypoints.FirstOrDefault(x => x.Name == from);
                var start = wp.Name != null ? wp.Tile : ParseTile(from);
                foreach (var (label, m) in new[] { ("now", walk), ("with the story layers", withStory) }.Where(x => x.Item2 != null))
                {
                    if (!m.Walkable(start.Item1, start.Item2)) { Console.WriteLine($"from {start.Item1},{start.Item2} ({label}): nobody can stand there ({m.Blocked(start.Item1, start.Item2) ?? "outside"})"); continue; }
                    var reach = m.Reach(new[] { start });
                    if (m == walk)
                        for (int x = 0; x < w; x++)
                            for (int y = 0; y < h; y++)
                                if (m.Walkable(x, y) && !reach[x, y] && (map[x, y] == '.' || map[x, y] == ',' || map[x, y] == 'd' || map[x, y] == '%')) map[x, y] = '-';
                    foreach (var (name, tiles) in exits)
                    {
                        var path = m.Path(start, tiles.Where(t => m.Walkable(t.X, t.Y)).ToList());
                        Console.WriteLine($"from {start.Item1},{start.Item2} to exit '{name}' ({label}): " + (path == null ? "no path" : $"{path.Count - 1} steps: {string.Join(" ", path.Select(t => $"{t.X},{t.Y}"))}"));
                    }
                }
            }

            foreach (var (name, tiles) in exits) foreach (var t in tiles) Mark(t.X, t.Y, 'T');
            foreach (var t in area.Prop("Triggers").Items().Where(t => !transition.IsInstanceOfType(t)))
            {
                var p = (Point)t.Prop("Location");
                var s = t.Prop("Size");
                for (int dx = 0; dx < s.Get<int>("W"); dx++)
                    for (int dy = 0; dy < s.Get<int>("H"); dy++)
                        Mark(p.X + dx, p.Y + dy, 'T');
            }
            foreach (var wp in waypoints) Mark(wp.Tile.Item1, wp.Tile.Item2, 'W');

            Console.WriteLine("    " + string.Concat(Enumerable.Range(0, w).Select(x => (x % 10).ToString())));
            for (int y = 0; y < h; y++)
                Console.WriteLine($"{y,3} " + string.Concat(Enumerable.Range(0, w).Select(x => map[x, y] == '\0' ? ' ' : map[x, y])));

            foreach (var (x, y) in explain)
            {
                foreach (var line in (withStory ?? walk).Explain(game, x, y)) Console.WriteLine(line);
                if (withStory != null && walk.Inside(x, y) && (walk.Blocked(x, y) == null) != (withStory.Blocked(x, y) == null))
                    Console.WriteLine($"  without the story layers: {(walk.Blocked(x, y) == null ? "walkable" : "blocked: " + walk.Blocked(x, y))}");
            }
        }
    }
}
