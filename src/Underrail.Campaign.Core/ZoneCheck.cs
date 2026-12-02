using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Core
{
    public enum Severity { Error, Warning, Info }

    /// <summary>Something in a zone that will not work in the game, or probably not as meant.</summary>
    public sealed class Problem
    {
        public Severity Severity;
        public string Message;
        public int Area = -1;           // index of the area it is in, -1 for the whole zone
        public object Subject;          // the exit, waypoint or entity, if any
        public (int X, int Y)? Tile;    // where to look

        public override string ToString() => $"{Severity}: {Message}" + (Tile is (int, int) t ? $" (area {Area}, tile {t.X},{t.Y})" : "");
    }

    /// <summary>
    /// Finds what would break in the game: exits to zones, waypoints or locale definitions that don't exist, exits and arrival
    /// points the player can't walk to, duplicate waypoint names, things outside their area, and exits of other campaign zones
    /// that lead to waypoints this zone no longer has.
    /// </summary>
    public static class ZoneCheck
    {
        /// <summary>
        /// Whether a tile with these formation codes stops walking, as the game's movement and path code test it: code 2 (solid),
        /// 5, 17 (impassable for the pathfinder), or 1 (obstacle) unless 7 lifts it. A tile with no entity at all is impassable too.
        /// </summary>
        public static bool BlocksWalking(ICollection<int> codes)
            => codes.Contains(2) || codes.Contains(5) || codes.Contains(17) || (codes.Contains(1) && !codes.Contains(7));

        /// <summary>A start-dialog job (SIJ) with no NPC (SIJ:O) and no speaker name (SIJ:OIAN). The game's job then takes the
        /// speaker from the second thing it is handed: a script trigger hands nothing, and the game crashes; a usable object
        /// hands itself, a layer entity, which works (its name is the speaker).</summary>
        public static bool NoSpeaker(object job) => job.Get("SIJ:O") == null && string.IsNullOrEmpty(job.Get("SIJ:OIAN") as string);

        /// <summary>An entity's tile formation codes (E4:TFM, a capability set).</summary>
        public static HashSet<int> FormationCodes(object entity)
        {
            var tfm = entity.Prop("TileFormationModifiers");
            var codes = tfm?.Get("CS:C") as System.Collections.IEnumerable;
            return codes == null ? new HashSet<int>() : new HashSet<int>(codes.Cast<object>().Select(Convert.ToInt32));
        }

        /// <summary>What the check needs of another zone: its waypoint names and its exits.</summary>
        private sealed class Summary
        {
            public DateTime Written;
            public HashSet<string> Waypoints;
            public List<(string Name, string Zone, string Waypoint)> Exits;
        }

        /// <summary>Summaries of zone files read before, by path; a file written since is read again.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Summary> Summaries
            = new System.Collections.Concurrent.ConcurrentDictionary<string, Summary>(StringComparer.OrdinalIgnoreCase);

        private static Summary Summarize(GameRuntime game, string path)
        {
            var written = File.GetLastWriteTimeUtc(path);
            if (Summaries.TryGetValue(path, out var known) && known.Written == written)
                return known;
            var zone = new Zones(game).ReadZone(path);
            var transition = game.TypeForTag("ZTT");
            var summary = new Summary
            {
                Written = written,
                Waypoints = WaypointNames(zone),
                Exits = zone.Prop("Areas").Items().SelectMany(a => a.Prop("Triggers").Items()).Where(transition.IsInstanceOfType)
                    .Select(t => ((string)t.Prop("Name"), (string)t.Get("ZTT:D")?.Get("LR:LI"), (string)t.Get("ZTT:D")?.Get("LR:EI"))).ToList(),
            };
            Summaries[path] = summary;
            return summary;
        }

        private static (string Path, DateTime Written, HashSet<string> Ids) _official;

        /// <summary>The ids of the game's locale definitions (read once).</summary>
        private static HashSet<string> OfficialLocales(GameRuntime game)
        {
            var path = Path.Combine(game.DataDirectory, World.OfficialWorld);
            var written = File.GetLastWriteTimeUtc(path);
            if (_official.Path != path || _official.Written != written)
                _official = (path, written, new HashSet<string>(new World(game).ReadOfficialLocales().Cast<object>().Select(l => (string)l.Prop("Id")), StringComparer.OrdinalIgnoreCase));
            return _official.Ids;
        }

        /// <summary>
        /// Reads the other zones a check of a zone with exits to <paramref name="destinations"/> needs (those and the campaign's
        /// zones), so that <see cref="Run"/> finds them read. Touches no open document: safe on a worker thread.
        /// </summary>
        public static void Prefetch(GameRuntime game, IEnumerable<string> destinations, IList<ZoneEntry> catalog)
        {
            var zones = catalog.ToDictionary(z => z.Name, StringComparer.OrdinalIgnoreCase);
            OfficialLocales(game);
            var paths = destinations.Where(z => !string.IsNullOrEmpty(z) && zones.ContainsKey(z)).Select(z => zones[z].ZonePath)
                .Concat(catalog.Where(z => z.Source != "game").Select(z => z.ZonePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            System.Threading.Tasks.Parallel.ForEach(paths, path =>
            {
                try { Summarize(game, path); }
                catch (Exception) { }
            });
        }

        /// <summary>
        /// Exits into <paramref name="zone"/> from the other zones a check has read (the campaign's zones and the zones this zone's
        /// exits lead to): from which zone, the exit's name, the waypoint it arrives at. Reads no file.
        /// </summary>
        public static List<(string From, string Exit, string Waypoint)> KnownExitsInto(string zone, IEnumerable<ZoneEntry> catalog)
            => catalog.Where(z => !string.Equals(z.Name, zone, StringComparison.OrdinalIgnoreCase) && z.ZonePath != null)
                .Select(z => (z.Name, Summary: Summaries.TryGetValue(z.ZonePath, out var s) ? s : null)).Where(z => z.Summary != null)
                .SelectMany(z => z.Summary.Exits.Where(e => string.Equals(e.Zone, zone, StringComparison.OrdinalIgnoreCase)).Select(e => (z.Name, e.Name, e.Waypoint)))
                .Distinct().ToList();

        /// <summary>The zones this zone's exits lead to.</summary>
        public static List<string> Destinations(ZoneDocument doc)
            => doc.Zone.Prop("Areas").Items().SelectMany(a => a.Prop("Triggers").Items()).Where(doc.IsExit)
                .Select(t => doc.ExitDestination(t).Zone).Concat(Hatches(doc).Select(h => h.Zone)).Concat(ObjectTravel(doc).Select(x => x.Zone))
                .Where(z => !string.IsNullOrEmpty(z)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Travel jobs (ZTJ) of the objects in a zone's layer (usable objects, doors, containers): their zone and waypoint.</summary>
        private static IEnumerable<(string Zone, string Waypoint)> ObjectTravel(ZoneDocument doc)
        {
            if (doc.Layer == null) yield break;
            var travel = doc.Game.TypeForTag("ZTJ");
            foreach (var area in doc.Zone.Prop("Areas").Items())
            {
                System.Collections.IList entities;
                try { entities = Zones.LayerEntities(doc.Layer, area); }
                catch (InvalidOperationException) { continue; }
                foreach (var job in entities.Cast<object>().SelectMany(PlacedObject.AllJobs).Where(travel.IsInstanceOfType))
                    yield return (job.Get("ZTJ:D")?.Get("LR:LI") as string, job.Get("ZTJ:D")?.Get("LR:EI") as string);
            }
        }

        /// <summary>The hatches in a zone's layer (they lead to another zone or a waypoint of this one).</summary>
        private static IEnumerable<Hatch> Hatches(ZoneDocument doc)
        {
            if (doc.Layer == null) yield break;
            foreach (var area in doc.Zone.Prop("Areas").Items())
            {
                System.Collections.IList entities;
                try { entities = Zones.LayerEntities(doc.Layer, area); }
                catch (InvalidOperationException) { continue; }
                foreach (var e in entities.Cast<object>())
                {
                    var h = new Hatch(doc.Game, e);
                    if (h.IsHatch) yield return h;
                }
            }
        }

        /// <param name="catalog">Every zone that can be opened (<see cref="ZoneDocument.Catalog"/>).</param>
        /// <param name="campaignFolder">The campaign the zone is saved in: its locale definitions and its other zones.</param>
        /// <param name="pendingLocale">A locale definition that will be written with the next save (a new zone), or null.</param>
        /// <param name="alsoInstalled">Campaigns the player will have installed too (a campaign built on another): their
        /// locales count as present (put their zones in <paramref name="catalog"/> as well).</param>
        public static List<Problem> Run(GameRuntime game, ZoneDocument doc, IList<ZoneEntry> catalog, string campaignFolder, string pendingLocale = null,
            IEnumerable<string> alsoInstalled = null)
        {
            var problems = new List<Problem>();
            var world = new World(game);
            var locales = new HashSet<string>(OfficialLocales(game), StringComparer.OrdinalIgnoreCase);
            foreach (var folder in new[] { campaignFolder }.Concat(alsoInstalled ?? Enumerable.Empty<string>()))
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    foreach (var l in world.ReadCampaignLocales(folder))
                        locales.Add((string)l.Prop("Id"));
            if (pendingLocale != null) locales.Add(pendingLocale);

            bool IsSelf(string zone) => string.Equals(zone, doc.Name, StringComparison.OrdinalIgnoreCase);
            var zones = catalog.ToDictionary(z => z.Name, StringComparer.OrdinalIgnoreCase);
            var areas = doc.Zone.Prop("Areas").Items().ToList();
            var areaNames = areas.Select(a => (string)a.Get("E2:N")).ToList();
            var own = WaypointNames(doc.Zone);

            // Read what is needed of other zones, in parallel: the destinations of this zone's exits, and the campaign's other
            // zones (their exits into this one).
            var ownExits = areas.SelectMany(a => a.Prop("Triggers").Items()).Where(doc.IsExit).ToList();
            var needed = ownExits.Select(t => doc.ExitDestination(t).Zone).Concat(Hatches(doc).Select(h => h.Zone)).Concat(ObjectTravel(doc).Select(x => x.Zone))
                .Where(z => !string.IsNullOrEmpty(z) && !IsSelf(z) && zones.ContainsKey(z))
                .Concat(catalog.Where(z => z.Source != "game" && !IsSelf(z.Name)).Select(z => z.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var summaries = new System.Collections.Concurrent.ConcurrentDictionary<string, Summary>(StringComparer.OrdinalIgnoreCase);
            System.Threading.Tasks.Parallel.ForEach(needed, z =>
            {
                try { summaries[z] = Summarize(game, zones[z].ZonePath); }
                catch (Exception) { } // unreadable: its exits and waypoints aren't checked
            });
            var incoming = catalog.Where(z => z.Source != "game" && summaries.ContainsKey(z.Name))
                .SelectMany(z => summaries[z.Name].Exits.Where(e => IsSelf(e.Zone)).Select(e => (From: z.Name, e.Name, e.Waypoint))).ToList();
            // Where players arrive: waypoints that exits of this zone or of the campaign's other zones lead to.
            var arrivals = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var t in ownExits)
            {
                var (z, w) = doc.ExitDestination(t);
                if (IsSelf(z) && !string.IsNullOrEmpty(w) && !arrivals.ContainsKey(w)) arrivals[w] = $"exit '{t.Prop("Name")}'";
            }
            foreach (var e in incoming)
                if (!string.IsNullOrEmpty(e.Waypoint) && !arrivals.ContainsKey(e.Waypoint)) arrivals[e.Waypoint] = $"exit '{e.Name}' in {e.From}";

            if (!locales.Contains(doc.Name))
                problems.Add(new Problem { Severity = Severity.Warning, Message = $"{doc.Name} has no locale definition, so exits of other zones can't lead here. Save as new zone registers one." });

            // Waypoints: unique names, in an area.
            foreach (var group in doc.Zone.Prop("Waypoints").Items().GroupBy(w => (string)w.Prop("Name"), StringComparer.Ordinal).Where(g => g.Count() > 1))
                foreach (var w in group.Skip(1))
                    problems.Add(new Problem
                    {
                        Severity = Severity.Error, Message = $"Two waypoints are named '{group.Key}': exits arriving there pick the first one.",
                        Area = areaNames.IndexOf((string)w.Prop("AreaName")), Subject = w, Tile = TileOf((Vector3)w.Prop("Location")),
                    });
            foreach (var w in doc.Zone.Prop("Waypoints").Items())
                if (!areaNames.Contains((string)w.Prop("AreaName")))
                    problems.Add(new Problem { Severity = Severity.Warning, Subject = w, Message = $"Waypoint '{w.Prop("Name")}' belongs to an area '{w.Prop("AreaName")}' this zone doesn't have." });

            for (int index = 0; index < areas.Count; index++)
            {
                var area = areas[index];
                var size = area.Prop("Size");
                int width = size.Get<int>("W"), height = size.Get<int>("H");
                bool Inside(int x, int y) => x >= 0 && y >= 0 && x < width && y < height;
                string where = areas.Count > 1 ? $" (area {areaNames[index]})" : "";
                // Walking: the zone's entities and its layer 1, as the game puts them together on entering.
                var walkEntities = area.Prop("Entities").Items().Select(e => (e, "zone")).Concat(SafeLayer(doc, area).Select(e => (e, "layer"))).ToList();
                var walk = WalkMap.Build(game, width, height, walkEntities);
                var walkProblems = WalkProblems(doc, area, index, where, walk, arrivals);
                problems.AddRange(walkProblems);
                // The game's story layers of this zone (<zone>_l2.uzl...): its scripts import them into layer 1 when the story
                // gets there, and a save keeps them in its own copy of the zone. What they break is reported once per layer.
                var seen = new HashSet<string>(walkProblems.Select(q => q.Message));
                foreach (var (layerName, layer) in ZoneLayers.ReadStoryLayers(game, doc.Entry?.ZonePath != null ? Path.GetFileNameWithoutExtension(doc.Entry.ZonePath) : doc.Name))
                {
                    var story = ZoneLayers.AreaEntities(layer, area);
                    if (story.Count == 0) continue;
                    var with = WalkMap.Build(game, width, height, walkEntities.Concat(story.Select(e => (e, layerName))));
                    foreach (var q in WalkProblems(doc, area, index, where, with, arrivals).Where(q => !seen.Contains(q.Message)))
                    {
                        q.Severity = Severity.Warning;
                        q.Message = $"In saves the story has taken past the point where the game adds {layerName}.uzl to {doc.Name} (its scripts "
                            + $"do; the save keeps it in its own copy of the zone): {q.Message} See: ctool cells <zone> <layer> --story --tile x,y.";
                        problems.Add(q);
                    }
                }

                foreach (var w in doc.Waypoints(area))
                {
                    var name = (string)w.Prop("Name");
                    var t = TileOf((Vector3)w.Prop("Location"));
                    if (!walk.Inside(t.X, t.Y))
                        problems.Add(new Problem { Severity = Severity.Error, Area = index, Subject = w, Message = $"Waypoint '{name}' is outside the area{where}." });
                }

                foreach (var trigger in area.Prop("Triggers").Items().Where(doc.IsExit))
                {
                    var name = (string)trigger.Prop("Name");
                    var p = (Point)trigger.Prop("Location");
                    void Add(Severity severity, string message)
                        => problems.Add(new Problem { Severity = severity, Message = message, Area = index, Subject = trigger, Tile = (p.X, p.Y) });

                    var (zone, waypoint) = doc.ExitDestination(trigger);
                    if (string.IsNullOrEmpty(zone))
                        Add(Severity.Error, $"Exit '{name}' leads nowhere: pick a zone and a waypoint in the inspector.");
                    else if (!zones.ContainsKey(zone) && !IsSelf(zone))
                        Add(Severity.Error, $"Exit '{name}' leads to zone '{zone}', which doesn't exist in the game or the campaign.");
                    else
                    {
                        if (!locales.Contains(zone))
                            Add(Severity.Error, $"Exit '{name}' leads to '{zone}', which has no locale definition: the game won't load it. Save that zone with Save as new zone to register it.");
                        var names = IsSelf(zone) ? own : summaries.TryGetValue(zone, out var summary) ? summary.Waypoints : null;
                        if (string.IsNullOrEmpty(waypoint))
                            Add(Severity.Error, $"Exit '{name}' has no arrival waypoint in '{zone}'.");
                        else if (names != null && !names.Contains(waypoint))
                            Add(Severity.Error, $"Exit '{name}' arrives at waypoint '{waypoint}', which '{zone}' doesn't have.");
                    }
                }

                // Script triggers: dialogs they start must exist; the NPC they talk with must be in this area.
                var dialogs = Path.Combine(game.DataDirectory, "Dialogs");
                var campaignDialogs = string.IsNullOrEmpty(campaignFolder) ? null : Path.Combine(campaignFolder, "data", "Dialogs");
                var ids = new HashSet<Guid>(area.Prop("Entities").Items().Concat(doc.Layer == null ? Enumerable.Empty<object>() : SafeLayer(doc, area))
                    .Select(e => e.Get("E2:I")).OfType<Guid>());
                foreach (var trigger in area.Prop("Triggers").Items().Where(game.TypeForTag("JTR").IsInstanceOfType))
                {
                    var name = (string)trigger.Prop("Name");
                    var p = (Point)trigger.Prop("Location");
                    foreach (var job in new[] { "JTR:EJ", "JTR:XJ" }.SelectMany(k => ((System.Collections.IEnumerable)trigger.Get(k) ?? new object[0]).Cast<object>())
                        .Where(game.TypeForTag("SIJ").IsInstanceOfType))
                    {
                        var dialog = job.Get("SIJ:D") as string;
                        if (string.IsNullOrEmpty(dialog) || !(File.Exists(Path.Combine(dialogs, dialog + ".udlg")) || (campaignDialogs != null && File.Exists(Path.Combine(campaignDialogs, dialog + ".udlg")))))
                            problems.Add(new Problem { Severity = Severity.Error, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' starts dialog '{dialog}', which doesn't exist." });
                        if (job.Get("SIJ:O") is Guid npc && !ids.Contains(npc))
                            problems.Add(new Problem { Severity = Severity.Warning, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' starts a dialog with an NPC that isn't in this area." });
                        if (NoSpeaker(job))
                            problems.Add(new Problem { Severity = Severity.Error, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' starts dialog '{dialog}' with no NPC and no speaker name: the game crashes when it runs. Pick an NPC, or narration." });
                    }
                    // A once trigger switches itself off after the first jobs it runs: with jobs on entering, those on leaving never run.
                    if (!(bool)trigger.Get("JTR:R") && ((System.Collections.ICollection)trigger.Get("JTR:EJ"))?.Count > 0 && ((System.Collections.ICollection)trigger.Get("JTR:XJ"))?.Count > 0)
                        problems.Add(new Problem { Severity = Severity.Warning, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' runs only the first time, so its jobs on leaving never run (it switches off after those on entering). Tick Every time." });
                    // Travel jobs: the zone must exist and have a locale definition.
                    foreach (var job in new[] { "JTR:EJ", "JTR:XJ" }.SelectMany(k => ((System.Collections.IEnumerable)trigger.Get(k) ?? new object[0]).Cast<object>())
                        .Where(game.TypeForTag("ZTJ").IsInstanceOfType))
                    {
                        var to = job.Get("ZTJ:D")?.Get("LR:LI") as string;
                        if (string.IsNullOrEmpty(to) || (!zones.ContainsKey(to) && !IsSelf(to)))
                            problems.Add(new Problem { Severity = Severity.Error, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' takes players to zone '{to}', which doesn't exist." });
                        else if (!locales.Contains(to))
                            problems.Add(new Problem { Severity = Severity.Error, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' takes players to '{to}', which has no locale definition: the game won't load it." });
                    }
                    // Quest jobs: the quest must be the campaign's or the game's (otherwise the game does nothing).
                    foreach (var job in new[] { "JTR:EJ", "JTR:XJ" }.SelectMany(k => ((System.Collections.IEnumerable)trigger.Get(k) ?? new object[0]).Cast<object>()))
                    {
                        var tag = Data.TagOf(game, job.GetType());
                        if (tag != "SQJ0" && tag != "CQJ0" && tag != "FQJ0") continue;
                        var quest = job.Get(tag + ":QN") as string;
                        if (CampaignQuests.IsPlainName(campaignFolder, quest))
                            problems.Add(new Problem { Severity = Severity.Info, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' names the campaign's quest by its plain name '{quest}'; {CampaignQuests.GameName(campaignFolder, quest)} is safer (UnderRailWorks: a plain name that is also a game quest's acts on the game's). Pick it again to change it." });
                        if (!CampaignQuests.Exists(game, campaignFolder, quest))
                            problems.Add(new Problem { Severity = Severity.Error, Area = index, Subject = trigger, Tile = (p.X, p.Y), Message = $"Trigger '{name}' uses quest '{quest}', which doesn't exist (add it in the Quests window)." });
                    }
                }

                var entities = area.Prop("Entities").Items().ToList();
                if (doc.Layer != null)
                {
                    try { entities.AddRange(Zones.LayerEntities(doc.Layer, area).Cast<object>()); }
                    catch (InvalidOperationException) { }
                }
                // Tiles with a wall: a flat thing (a hatch) one or two tiles in front of one is hidden behind it in the game's view.
                var wallType = game.TypeForTag("WEA");
                var wallTiles = new HashSet<(int, int)>(area.Prop("Entities").Items().Where(x => x.Prop("Aspects").Items().Any(wallType.IsInstanceOfType))
                    .Select(x => TileOf((Vector3)x.Prop("Location"))));
                foreach (var e in entities)
                {
                    var t = TileOf((Vector3)e.Prop("Location"));
                    // Hatches: like exits, a zone with a locale definition and a waypoint there (or a waypoint of this zone).
                    var hatch = new Hatch(game, e);
                    if (hatch.IsHatch)
                    {
                        var to = hatch.Zone;
                        void Hatched(Severity sv, string m) => problems.Add(new Problem { Severity = sv, Area = index, Subject = e, Tile = Inside(t.X, t.Y) ? t : ((int, int)?)null, Message = m });
                        var hiding = new[] { (1, 0), (0, 1), (1, 1), (2, 0), (0, 2), (2, 1), (1, 2), (2, 2) }.Select(o => (t.X + o.Item1, t.Y + o.Item2)).Where(wallTiles.Contains).ToList();
                        if (hiding.Count > 0)
                            Hatched(Severity.Warning, $"A hatch at {t.X},{t.Y} lies flat just behind the wall at {hiding[0].Item1},{hiding[0].Item2}: in the game the wall hides it (seen in play). Move it 3 or more tiles away from walls on its south and east.");
                        if (string.IsNullOrEmpty(hatch.Waypoint))
                            Hatched(Severity.Error, "A hatch leads nowhere: pick the waypoint it takes the player to (and the zone, if another).");
                        else if (string.IsNullOrEmpty(to) || IsSelf(to))
                        {
                            if (!own.Contains(hatch.Waypoint)) Hatched(Severity.Error, $"A hatch leads to waypoint '{hatch.Waypoint}', which this zone doesn't have.");
                        }
                        else if (!zones.ContainsKey(to))
                            Hatched(Severity.Error, $"A hatch leads to zone '{to}', which doesn't exist in the game or the campaign.");
                        else
                        {
                            if (!locales.Contains(to)) Hatched(Severity.Error, $"A hatch leads to '{to}', which has no locale definition: the game won't load it.");
                            if (summaries.TryGetValue(to, out var hs) && !hs.Waypoints.Contains(hatch.Waypoint))
                                Hatched(Severity.Error, $"A hatch leads to waypoint '{hatch.Waypoint}', which '{to}' doesn't have.");
                        }
                    }
                    // Jobs of objects (used, opened, closed, unlocked): travel to a zone and waypoint that exist, dialogs and quests that exist.
                    var thing = e.Get("E2:N") as string is string en && en.Length > 0 ? $"'{en}'" : "An object";
                    void ObjectProblem(Severity sv, string m) => problems.Add(new Problem { Severity = sv, Area = index, Subject = e, Tile = Inside(t.X, t.Y) ? t : ((int, int)?)null, Message = m });
                    foreach (var job in PlacedObject.AllJobs(e))
                    {
                        var tag = Data.TagOf(game, job.GetType());
                        if (tag == "ZTJ")
                        {
                            var to = job.Get("ZTJ:D")?.Get("LR:LI") as string;
                            var wp = job.Get("ZTJ:D")?.Get("LR:EI") as string;
                            if (string.IsNullOrEmpty(to) || (!zones.ContainsKey(to) && !IsSelf(to)))
                                ObjectProblem(Severity.Error, $"{thing} takes players to zone '{to}', which doesn't exist.");
                            else
                            {
                                if (!locales.Contains(to) && !IsSelf(to)) ObjectProblem(Severity.Error, $"{thing} takes players to '{to}', which has no locale definition: the game won't load it.");
                                var names = IsSelf(to) ? own : summaries.TryGetValue(to, out var ts) ? ts.Waypoints : null;
                                if (names != null && !string.IsNullOrEmpty(wp) && !names.Contains(wp)) ObjectProblem(Severity.Error, $"{thing} takes players to waypoint '{wp}', which '{to}' doesn't have.");
                            }
                        }
                        else if (tag == "SIJ" && job.Get("SIJ:D") as string is string dlg && !(File.Exists(Path.Combine(dialogs, dlg + ".udlg")) || (campaignDialogs != null && File.Exists(Path.Combine(campaignDialogs, dlg + ".udlg")))))
                            ObjectProblem(Severity.Error, $"{thing} starts dialog '{dlg}', which doesn't exist.");
                        else if ((tag == "SQJ0" || tag == "CQJ0" || tag == "FQJ0") && !CampaignQuests.Exists(game, campaignFolder, job.Get(tag + ":QN") as string))
                            ObjectProblem(Severity.Error, $"{thing} uses quest '{job.Get(tag + ":QN")}', which doesn't exist (add it in the Quests window).");
                    }
                    // Patrols: every waypoint of the route must be in this zone (the game looks them up by name).
                    var ai = new NpcBehaviour(game, e);
                    var route = ai.Exists ? ai.Route : new List<string>();
                    if (route.Count > 0)
                    {
                        var who = e.Get("E2:N") as string ?? "An NPC";
                        var missing = route.Where(r => !own.Contains(r)).Distinct().ToList();
                        if (missing.Count > 0)
                            problems.Add(new Problem { Severity = Severity.Warning, Area = index, Subject = e, Tile = Inside(t.X, t.Y) ? t : ((int, int)?)null,
                                Message = $"{who} patrols to waypoint{(missing.Count > 1 ? "s" : "")} {string.Join(", ", missing)}, which this zone doesn't have." });
                        else if (!ai.CanPatrol)
                            problems.Add(new Problem { Severity = Severity.Info, Area = index, Subject = e, Tile = Inside(t.X, t.Y) ? t : ((int, int)?)null,
                                Message = $"{who} has a patrol route, but its behaviour ({ai.Behaviour}) isn't one the game's patrolling NPCs use ({string.Join(", ", NpcBehaviour.PatrollingBehaviours.Take(2))}): it may stand still." });
                    }
                    if (!Inside(t.X, t.Y))
                    {
                        var model = e.Prop("Aspects").Items().Where(a => ZoneRenderer.IsSpriteAspect(a.GetType())).Select(a => a.Get("SEA:M") as string).FirstOrDefault(m => !string.IsNullOrEmpty(m));
                        var what = e.Get("E2:N") as string is string n && n.Length > 0 ? $"'{n}'" : (bool)e.Prop("IsFloor") ? "A floor tile" : "An object";
                        problems.Add(new Problem
                        {
                            Severity = Severity.Warning, Area = index, Subject = e,
                            Message = $"{what}{(model != null ? $" ({model})" : "")} is outside the area{where}, at {t.X},{t.Y} (the area is {width}×{height}, tiles 0 to {width - 1}): "
                                + "a leftover nothing can reach. Some of the game's own zones have them; in yours, erase it.",
                        });
                    }
                }
            }

            foreach (var e in incoming.Where(e => !string.IsNullOrEmpty(e.Waypoint) && !own.Contains(e.Waypoint)))
                problems.Add(new Problem { Severity = Severity.Error, Message = $"Exit '{e.Name}' in {e.From} arrives at waypoint '{e.Waypoint}', which this zone doesn't have." });

            return problems.OrderBy(p => p.Severity).ToList();
        }

        /// <summary>
        /// Things players click (containers, usable objects, NPCs who talk) that walls in front hide in the game's view: the
        /// share of their sprite covered by walls drawn after them (<see cref="Scene.CoveredByWalls"/>). Hatches have their
        /// own check (flat on the floor, tile-based). A note (Info) from <paramref name="threshold"/> on: the game's own zones
        /// have containers that far behind walls (cc_tm, cc1, jy2), so the game lets players reach some of them; a hatch so
        /// placed was invisible in play.
        /// </summary>
        public static List<Problem> HiddenBehindWalls(GameRuntime game, Scene scene, int areaIndex, double threshold = 0.9)
        {
            var problems = new List<Problem>();
            var usable = game.TypeForTag("UEA");
            var door = game.TypeForTag("DEA");
            var hatch = game.TypeForTag("TDEA");
            var talk = game.TypeForTag("LCAEA");
            // Walls a trigger hides when the player walks in (a building's front walls and roof: SGV/SGV2 jobs) don't count.
            var hideable = HideableIds(game, scene.Zone);
            bool Counts(object wall) => !hideable.Contains(wall.Get("E2:I")?.ToString() ?? "");
            foreach (var e in scene.Entities.ToList())
            {
                var kind = scene.KindOf(e);
                if (kind != SceneKind.Object && kind != SceneKind.Creature) continue;
                var aspects = e.Prop("Aspects").Items().ToList();
                bool clickable = kind == SceneKind.Creature ? aspects.Any(talk.IsInstanceOfType)
                    : aspects.Any(usable.IsInstanceOfType) && !aspects.Any(a => door.IsInstanceOfType(a) || hatch.IsInstanceOfType(a));
                if (!clickable) continue;
                double covered = scene.CoveredByWalls(e, out var wall, Counts);
                if (covered < threshold) continue;
                var t = TileOf((Vector3)e.Prop("Location"));
                var w = wall != null ? TileOf((Vector3)wall.Prop("Location")) : t;
                var what = kind == SceneKind.Creature ? (e.Get("E2:N") as string ?? "An NPC")
                    : aspects.Any(game.TypeForTag("CEA3").IsInstanceOfType) ? "A container" : "A usable object";
                problems.Add(new Problem
                {
                    Severity = Severity.Info, Area = areaIndex, Subject = e, Tile = t,
                    Message = $"{what} at {t.X},{t.Y} is {covered * 100:0}% hidden behind the wall at {w.X},{w.Y} (walls hide what lies north and west "
                        + "of them). Players may not notice it: check it in the game, or move it. The Walls button (V) shows it in the editor.",
                });
            }
            return problems;
        }

        /// <summary>Ids of the entities the zone's triggers show or hide (SGV:E, SGV2:E: roofs, a building's front walls).</summary>
        public static HashSet<string> HideableIds(GameRuntime game, object zone)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var area in zone.Prop("Areas").Items())
                foreach (var trigger in area.Prop("Triggers").Items())
                    foreach (var key in new[] { "JTR:EJ", "JTR:XJ" })
                    {
                        object jobs;
                        try { jobs = trigger.Get(key); } catch (Exception) { continue; }   // exits have no jobs
                        foreach (var job in ((System.Collections.IEnumerable)jobs ?? new object[0]).Cast<object>())
                        {
                            var tag = Data.TagOf(game, job.GetType());
                            if ((tag == "SGV" || tag == "SGV2") && job.Get(tag + ":E") is System.Collections.IEnumerable list)
                                foreach (var id in list) if (id != null) ids.Add(id.ToString());
                        }
                    }
            return ids;
        }

        /// <summary>
        /// Tiles the player can't stand on (what is there) or null, from the zone's own entities only (see <see cref="WalkMap"/>
        /// for the zone with its layers).
        /// </summary>
        public static string[,] BlockedTiles(object area, int width, int height)
        {
            var walk = WalkMap.Build(null, width, height, area.Prop("Entities").Items(), "zone");
            var blocked = new string[width, height];
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    blocked[x, y] = walk.Blocked(x, y);
            return blocked;
        }

        /// <summary>
        /// What stops players walking in an area: an arrival waypoint nobody can stand on, an exit covering only blocked tiles,
        /// and exits no path leads to from where players arrive. <paramref name="arrivals"/>: waypoint name → which exit arrives.
        /// </summary>
        private static List<Problem> WalkProblems(ZoneDocument doc, object area, int index, string where, WalkMap walk, Dictionary<string, string> arrivals)
        {
            var problems = new List<Problem>();
            var starts = new List<(string Name, string By, (int X, int Y) Tile, object Waypoint)>();
            foreach (var w in doc.Waypoints(area))
            {
                var name = (string)w.Prop("Name");
                var t = TileOf((Vector3)w.Prop("Location"));
                if (!walk.Inside(t.X, t.Y) || !arrivals.TryGetValue(name, out var by)) continue;
                var why = walk.Blocked(t.X, t.Y);
                if (why != null)
                    problems.Add(new Problem { Severity = Severity.Warning, Area = index, Subject = w, Tile = t, Message = $"Players arrive at waypoint '{name}' ({by}), but nobody can stand there: {why}." });
                else
                    starts.Add((name, by, t, w));
            }
            foreach (var trigger in area.Prop("Triggers").Items().Where(doc.IsExit))
            {
                var name = (string)trigger.Prop("Name");
                var p = (Point)trigger.Prop("Location");
                var s = trigger.Prop("Size");
                int w = s.Get<int>("W"), h = s.Get<int>("H");
                var tiles = new List<(int X, int Y)>();
                int cells = 0, outside = 0, walls = 0;
                for (int x = p.X; x < p.X + w; x++)
                    for (int y = p.Y; y < p.Y + h; y++)
                    {
                        cells++;
                        if (!walk.Inside(x, y)) outside++;
                        else if (walk.Blocked(x, y) != null) walls++;
                        else tiles.Add((x, y));
                    }
                void Add(Severity severity, string message)
                    => problems.Add(new Problem { Severity = severity, Message = message, Area = index, Subject = trigger, Tile = (p.X, p.Y) });
                if (outside == cells)
                    Add(Severity.Error, $"Exit '{name}' is outside the area{where}.");
                else if (outside + walls == cells)
                    Add(Severity.Warning, $"Exit '{name}' covers only tiles nobody can walk on, so the player can't step into it.");
                else
                {
                    if (outside > 0)
                        Add(Severity.Warning, $"Exit '{name}' reaches outside the area{where}.");
                    // A path from each arrival waypoint of this area to the exit.
                    var cut = starts.Where(st => walk.Path(st.Tile, tiles) == null).ToList();
                    if (cut.Count > 0)
                        Add(Severity.Warning, $"No path leads to exit '{name}' from " + string.Join(", ", cut.Select(st => $"waypoint '{st.Name}' at {st.Tile.X},{st.Tile.Y} ({st.By})"))
                            + ": walls or obstacles are in the way.");
                }
            }
            return problems;
        }

        private static IEnumerable<object> SafeLayer(ZoneDocument doc, object area)
        {
            if (doc.Layer == null) return Enumerable.Empty<object>();
            try { return Zones.LayerEntities(doc.Layer, area).Cast<object>().ToList(); }
            catch (InvalidOperationException) { return Enumerable.Empty<object>(); }
        }

        private static (int X, int Y) TileOf(Vector3 l) => ((int)Math.Floor(l.X), (int)Math.Floor(l.Y));

        private static HashSet<string> WaypointNames(object zone)
            => new HashSet<string>(zone.Prop("Waypoints").Items().Select(w => (string)w.Prop("Name")), StringComparer.Ordinal);
    }
}
