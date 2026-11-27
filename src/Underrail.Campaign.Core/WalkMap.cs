using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Which tiles of an area people can walk on, by the game's rules, from the entities given (the zone's, its layer 1, a
    /// story layer, a save's layer): a tile's formation is the union of the codes of every entity on it
    /// (<see cref="ZoneCheck.BlocksWalking"/>); a tile with no entity at all is not walkable. Doors count as walkable (people
    /// open them). Paths go to the 8 neighbours; a diagonal step needs one of the two tiles beside it free (the lenient
    /// reading: a path the check reports missing is missing in the game too).
    /// </summary>
    public sealed class WalkMap
    {
        public readonly int Width, Height;
        public readonly HashSet<int>[,] Codes;   // null: nothing on the tile, not even floor
        public readonly bool[,] Floor, Wall, Thing, Door;
        /// <summary>Every entity on each tile, with where it comes from (zone, layer, a story layer's name, the save).</summary>
        public readonly List<(object Entity, string Source)>[,] On;

        public WalkMap(int width, int height)
        {
            Width = width; Height = height;
            Codes = new HashSet<int>[width, height];
            Floor = new bool[width, height]; Wall = new bool[width, height]; Thing = new bool[width, height]; Door = new bool[width, height];
            On = new List<(object, string)>[width, height];
        }

        /// <summary>A map of the entities, each with its source. <paramref name="game"/> (null: no door or wall detection) tells
        /// doors and walls by their aspects.</summary>
        public static WalkMap Build(GameRuntime game, int width, int height, IEnumerable<(object Entity, string Source)> entities)
        {
            var map = new WalkMap(width, height);
            foreach (var e in entities) map.Add(game, e.Entity, e.Source);
            return map;
        }

        public static WalkMap Build(GameRuntime game, int width, int height, IEnumerable<object> entities, string source)
            => Build(game, width, height, entities.Select(e => (e, source)));

        /// <summary>Adds an entity (e.g. those of a layer the game imports later).</summary>
        public void Add(GameRuntime game, object entity, string source)
        {
            bool floor = (bool)entity.Prop("IsFloor");
            var aspects = entity.Prop("Aspects").Items().ToList();
            bool wall = game != null && aspects.Any(game.TypeForTag("WEA").IsInstanceOfType);
            bool door = game != null && aspects.Any(game.TypeForTag("DEA").IsInstanceOfType);
            var codes = ZoneCheck.FormationCodes(entity);
            foreach (var (x, y) in Tiles(entity))
            {
                if (x < 0 || y < 0 || x >= Width || y >= Height) continue;
                if (Codes[x, y] == null) Codes[x, y] = new HashSet<int>();
                if (door) Door[x, y] = true; else Codes[x, y].UnionWith(codes);
                if (floor) Floor[x, y] = true; else if (wall) Wall[x, y] = true; else if (!door) Thing[x, y] = true;
                (On[x, y] ?? (On[x, y] = new List<(object, string)>())).Add((entity, source));
            }
        }

        /// <summary>The tiles an entity stands on, by the game's rule (see Entities.Add): from (int)(L + padding) to
        /// (int)(L + S − padding − 1e-5).</summary>
        public static IEnumerable<(int X, int Y)> Tiles(object entity)
        {
            var l = (Vector3)entity.Prop("Location");
            var s = (Vector3)entity.Prop("Size");
            for (int x = (int)(l.X + 0.05f); x <= (int)(l.X + s.X - 0.05001f); x++)
                for (int y = (int)(l.Y + 0.05f); y <= (int)(l.Y + s.Y - 0.05001f); y++)
                    yield return (x, y);
        }

        public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        /// <summary>Why nobody can stand on the tile, or null if people can.</summary>
        public string Blocked(int x, int y)
        {
            var c = Codes[x, y];
            return c == null ? "nothing, not even floor"
                : ZoneCheck.BlocksWalking(c) ? "a wall or an obstacle (codes " + string.Join(",", c.OrderBy(k => k)) + ")" : null;
        }

        public bool Walkable(int x, int y) => Inside(x, y) && Blocked(x, y) == null;

        /// <summary>The tiles people can walk to from <paramref name="from"/> (walkable starting tiles only).</summary>
        public bool[,] Reach(IEnumerable<(int X, int Y)> from)
        {
            var seen = new bool[Width, Height];
            var queue = new Queue<(int X, int Y)>();
            foreach (var t in from)
                if (Walkable(t.X, t.Y) && !seen[t.X, t.Y]) { seen[t.X, t.Y] = true; queue.Enqueue(t); }
            while (queue.Count > 0)
            {
                var (x, y) = queue.Dequeue();
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((dx == 0 && dy == 0) || !Walkable(nx, ny) || seen[nx, ny]) continue;
                        if (dx != 0 && dy != 0 && !Walkable(x + dx, y) && !Walkable(x, y + dy)) continue;
                        seen[nx, ny] = true;
                        queue.Enqueue((nx, ny));
                    }
            }
            return seen;
        }

        /// <summary>A shortest walk from one tile to any of the targets (both ends included), or null if there is none.</summary>
        public List<(int X, int Y)> Path((int X, int Y) from, ICollection<(int X, int Y)> to)
        {
            if (!Walkable(from.X, from.Y)) return null;
            var back = new Dictionary<(int, int), (int, int)> { [from] = from };
            var queue = new Queue<(int X, int Y)>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (to.Contains(cur))
                {
                    var path = new List<(int, int)> { cur };
                    while (!cur.Equals(from)) { cur = back[cur]; path.Add(cur); }
                    path.Reverse();
                    return path;
                }
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var n = (X: cur.X + dx, Y: cur.Y + dy);
                        if ((dx == 0 && dy == 0) || !Walkable(n.X, n.Y) || back.ContainsKey(n)) continue;
                        if (dx != 0 && dy != 0 && !Walkable(cur.X + dx, cur.Y) && !Walkable(cur.X, cur.Y + dy)) continue;
                        back[n] = cur;
                        queue.Enqueue(n);
                    }
            }
            return null;
        }

        /// <summary>What a tile holds, entity by entity, and whether people can stand there: for <c>ctool cells --tile</c>.</summary>
        public IEnumerable<string> Explain(GameRuntime game, int x, int y)
        {
            if (!Inside(x, y)) { yield return $"{x},{y} is outside the area ({Width}×{Height})."; yield break; }
            var verdict = Blocked(x, y);
            yield return $"tile {x},{y}: {(verdict == null ? (Door[x, y] ? "walkable (a door: people open it)" : "walkable") : "blocked: " + verdict)}";
            foreach (var (e, source) in On[x, y] ?? new List<(object, string)>())
            {
                var l = (Vector3)e.Prop("Location");
                var s = (Vector3)e.Prop("Size");
                var codes = ZoneCheck.FormationCodes(e);
                var aspects = e.Prop("Aspects").Items().Select(a => Data.TagOf(game, a.GetType())).Where(t => t != null).ToList();
                var model = e.Prop("Aspects").Items().Where(a => Rendering.ZoneRenderer.IsSpriteAspect(a.GetType())).Select(a => a.Get("SEA:M") as string).FirstOrDefault(m => !string.IsNullOrEmpty(m));
                var name = e.Get("E2:N") as string;
                string kind = (bool)e.Prop("IsFloor") ? "floor" : (bool)e.Prop("IsGround") ? "ground" : aspects.Contains("WEA") ? "wall" : aspects.Contains("DEA") ? "door" : "object";
                string effect = codes.Count == 0 ? "no codes" : $"codes {string.Join(",", codes.OrderBy(c => c))}" + (aspects.Contains("DEA") ? " (while closed)" : ZoneCheck.BlocksWalking(codes) ? ": blocks walking" : "");
                yield return $"  [{source}] {kind} {(string.IsNullOrEmpty(name) ? "" : $"'{name}' ")}{model ?? "(no sprite)"} at {l.X},{l.Y},{l.Z} size {s.X}×{s.Y}×{s.Z}: {effect}"
                    + (aspects.Count > 0 ? $"   [{string.Join(",", aspects)}]" : "");
            }
        }
    }
}
