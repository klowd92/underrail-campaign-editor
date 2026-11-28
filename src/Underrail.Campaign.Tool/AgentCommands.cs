using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// Commands for building a campaign from a description (AGENT-GUIDE.md): build, and the lookups an author needs to name
    /// things (palette items, characters, items, stores, zones, dialogs, factions) and to look at them (preview).
    /// </summary>
    internal static class AgentCommands
    {
        /// <summary>ctool build &lt;campaign folder&gt; &lt;description.json&gt; [--requires &lt;campaign folder&gt;]...</summary>
        public static int Build(GameRuntime game, string[] args)
        {
            Dictionary<string, object> spec;
            try { spec = CampaignBuilder.Load(args[2]); }
            catch (BuildException ex) { Console.WriteLine("ERROR in the description: " + ex.Message); return 3; }
            var requires = args.Select((a, i) => (a, i)).Where(x => x.a == "--requires" && x.i + 1 < args.Length).Select(x => args[x.i + 1]).ToList();
            if (spec.TryGetValue("requires", out var r) && r is object[] names)
            {
                // A name: next to the campaign, else in the game's Campaigns folder.
                var campaigns = Path.GetDirectoryName(Path.GetFullPath(args[1]).TrimEnd('\\'));
                foreach (var n in names.Select(Convert.ToString))
                {
                    var near = Path.Combine(campaigns, n);
                    var inGame = Path.Combine(game.GameDirectory, "Campaigns", n);
                    var found = Directory.Exists(near) ? near : Directory.Exists(inGame) ? inGame : null;
                    if (found == null) { Console.WriteLine($"ERROR in the description: requires '{n}': no such campaign next to this one or in {Path.Combine(game.GameDirectory, "Campaigns")}"); return 3; }
                    if (!requires.Any(r => string.Equals(Path.GetFullPath(r).TrimEnd('\\'), found, StringComparison.OrdinalIgnoreCase))) requires.Add(found);
                }
            }
            var builder = new CampaignBuilder(game, args[1], requires, Console.WriteLine) { BaseFolder = Path.GetDirectoryName(Path.GetFullPath(args[2])) };
            try
            {
                var issues = builder.Build(spec);
                foreach (var i in issues) Console.WriteLine(i);
                int errors = issues.Count(i => i.Severity == Severity.Error);
                Console.WriteLine($"built {builder.CampaignName}: {errors} errors, {issues.Count(i => i.Severity == Severity.Warning)} warnings");
                return errors == 0 ? 0 : 2;
            }
            catch (BuildException ex)
            {
                Console.WriteLine("ERROR in the description: " + ex.Message);
                return 3;
            }
        }

        /// <summary>ctool palette [filter] [--kind floor|wall|object|creature]: palette items (the game's and a campaign's).</summary>
        public static void Palette(GameRuntime game, string[] args)
        {
            var filter = Filter(args);
            var kind = Option(args, "--kind");
            var campaign = Option(args, "--campaign");
            var blueprints = new Blueprints(game);
            var all = (campaign != null ? blueprints.Campaign(campaign) : new List<Blueprint>()).Concat(blueprints.All);
            int n = 0;
            foreach (var b in all)
            {
                // Doors and containers are objects that take an owner, a lock, contents and jobs (AGENT-GUIDE.md).
                var k = b.Template == "TrT" ? "floor" : b.Template == "WlT" ? "wall" : b.Template == "ChT" ? "creature"
                    : b.Template == "CntT" ? "container" : b.Template == "DrT" ? "door" : "object";
                if (kind != null && k != kind && !(kind == "object" && (k == "container" || k == "door"))) continue;
                if (filter != null && !Contains(b.Path, filter) && !Contains(b.Name, filter)) continue;
                Console.WriteLine($"{k,-9} {b.Path,-60} {b.Name}");
                n++;
            }
            Console.WriteLine($"{n} items");
        }

        /// <summary>ctool characters [filter]: the game's character definitions (people and creatures) to make NPCs from.</summary>
        public static void Characters(GameRuntime game, string[] args)
        {
            var filter = Filter(args);
            var characters = new Characters(game);
            int n = 0;
            var catalog = characters.GameCatalog();
            if (args.Contains("--zones"))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                catalog.AddRange(characters.ZoneCharacters(characters.Describe(catalog)));
                Console.Error.WriteLine($"zones read in {watch.Elapsed.TotalSeconds:0} s");
            }
            foreach (var c in catalog)
            {
                if (filter != null && !Contains(c.Definition, filter) && !Contains(c.Name ?? "", filter)) continue;
                try
                {
                    var npc = characters.Read(c);
                    Console.WriteLine($"{c.Definition,-45} {npc.Name,-28} level {npc.Level,-3} {npc.Faction,-20} body {npc.Model}");
                    n++;
                }
                catch (Exception ex)
                {
                    while (ex.InnerException != null) ex = ex.InnerException;
                    Console.WriteLine($"{c.Definition,-45} CANNOT READ: {ex.GetType().Name}: {ex.Message}");
                }
            }
            Console.WriteLine($"{n} characters");
        }

        /// <summary>ctool items [filter] [--campaign folder]: the campaign's items (first) and the game's (name, code, file path).</summary>
        public static void ItemList(GameRuntime game, string[] args)
        {
            var filter = Filter(args);
            if (Option(args, "--campaign") is string campaign) Items.UseCampaigns(game, new[] { campaign });
            var list = new Items(game).All().Where(i => filter == null || Contains(i.Name, filter) || Contains(i.Code, filter) || Contains(i.Path, filter)).ToList();
            foreach (var i in list) Console.WriteLine($"{i.Name,-40} {i.Code,-35} {i.Path}");
            Console.WriteLine($"{list.Count} items");
        }

        /// <summary>ctool item &lt;path|code|name&gt; [--campaign folder]: one item's numbers in words (what a new item "like" it starts with).</summary>
        public static int ItemShow(GameRuntime game, string[] args)
        {
            if (Option(args, "--campaign") is string campaign) Items.UseCampaigns(game, new[] { campaign });
            var text = Filter(args);
            var items = new Items(game);
            var info = items.Resolve(text) ?? items.All().FirstOrDefault(i => string.Equals(i.Name, text, StringComparison.OrdinalIgnoreCase));
            if (info == null) { Console.WriteLine($"no item '{text}' (ctool items <filter>)"); return 1; }
            var item = ItemDefinition.Open(game, Items.DefinitionFile(game, info.Path));
            Console.WriteLine(info.Path);
            foreach (var line in item.Describe()) Console.WriteLine("  " + line);
            return 0;
        }

        /// <summary>ctool hit-effects: the on-hit effect names the game's weapons use, with weapons that have each.</summary>
        public static void HitEffects(GameRuntime game)
        {
            var all = ItemCatalog.HitEffects(game);
            foreach (var kv in all) Console.WriteLine($"{kv.Key,-28} {string.Join(", ", kv.Value.Take(4))}{(kv.Value.Count > 4 ? $" (+{kv.Value.Count - 4})" : "")}");
            Console.WriteLine($"{all.Count} on-hit effects; damage types: {string.Join(", ", ItemDefinition.DamageTypes(game))}; impact speeds: {string.Join(", ", ItemDefinition.ImpactSpeeds(game))}");
            Console.WriteLine($"weapon special attacks (\"specialAttack\"): {string.Join(", ", ItemDefinition.WeaponAttacks(game))}");
        }

        /// <summary>ctool effects [filter] [--all]: kinds of static effects (what equipping an item does), their parameters, and the
        /// game's items' uses in its own words; --all adds kinds no game item uses.</summary>
        public static void Effects(GameRuntime game, string[] args)
        {
            var filter = Filter(args);
            var kinds = StaticEffects.Kinds(game).Values.Where(k => k.Uses > 0 || args.Contains("--all"))
                .Where(k => filter == null || Contains(k.Tag, filter) || k.Examples.Any(e => Contains(e, filter)) || k.Parameters.Any(p => Contains(p.Name, filter)))
                .OrderByDescending(k => k.Uses).ToList();
            foreach (var k in kinds)
            {
                Console.WriteLine($"{k.Tag}  ({k.Uses} uses)  {string.Join(", ", k.Parameters.Select(p => p.ToString()))}");
                foreach (var e in k.Examples) Console.WriteLine("    " + e);
            }
            Console.WriteLine($"{kinds.Count} kinds{(args.Contains("--all") ? "" : " used by the game's items (--all: every kind)")}");
        }

        /// <summary>ctool abilities [filter] [--all]: abilities items grant (special attacks, uses), with the game's items granting each;
        /// --all adds the ones no game item grants (creatures' attacks, such as ThreadBotFlamethrowerAttack).</summary>
        public static void Abilities(GameRuntime game, string[] args)
        {
            var filter = Filter(args);
            var all = ItemAbilities.All(game).Values.Where(a => a.GrantedBy.Count > 0 || args.Contains("--all"))
                .Where(a => filter == null || Contains(a.Name, filter) || Contains(a.Title ?? "", filter)).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var a in all) Console.WriteLine($"{a,-60} {(a.GrantedBy.Count > 0 ? "on " + string.Join(", ", a.GrantedBy.Take(3)) + (a.GrantedBy.Count > 3 ? $" (+{a.GrantedBy.Count - 3})" : "") : "(no game item)")}");
            Console.WriteLine($"{all.Count} abilities{(args.Contains("--all") ? "" : " game items grant (--all: every one, creatures' too)")}");
        }

        /// <summary>ctool stores [name]: the game's stores, or one store in words.</summary>
        public static void Stores(GameRuntime game, string[] args)
        {
            var name = Filter(args);
            if (name != null && StoreDocument.FileOf(game, Option(args, "--campaign"), name) is string file)
            {
                var store = StoreDocument.Open(game, file);
                Console.WriteLine($"{name}: takes {string.Join(", ", store.Currencies)}; restocks every {store.RestockMinutes?.ToString() ?? "-"} game minutes; buys {store.Buys.Count} kinds of items");
                foreach (var s in store.Shipments)
                {
                    Console.WriteLine($"  shipment '{s.Name}'{(s.Condition != null ? " when " + new DialogLogic(game).Describe(s.Condition) : "")}:");
                    foreach (var i in s.Items) Console.WriteLine($"    {i.Stacks} x {i.Name} ({i.Path})");
                    foreach (var r in s.Random) Console.WriteLine($"    random: {r.Words}");
                }
                return;
            }
            foreach (var s in StoreDocument.Names(game, Option(args, "--campaign")).Where(s => name == null || Contains(s, name))) Console.WriteLine(s);
        }

        /// <summary>ctool zones [filter]: zones (game and campaigns) with their waypoints, to connect exits.</summary>
        public static void ZoneList(GameRuntime game, string[] args)
        {
            var filter = Filter(args);
            var campaign = Option(args, "--campaign");
            foreach (var z in ZoneDocument.Catalog(game, campaign != null ? new[] { campaign } : new string[0]))
            {
                if (filter != null && !Contains(z.Name, filter) && !Contains(z.DisplayName, filter)) continue;
                var waypoints = filter != null ? string.Join(", ", ZoneDocument.WaypointNames(game, z)) : "";
                if (args.Contains("--light"))
                {
                    // The first area's light, as "like" copies it: min, max, start (r g b a each).
                    try
                    {
                        var area = Zones.Area(new Zones(game).ReadZone(z.ZonePath));
                        waypoints = string.Join("  ", new[] { "MinimalLightning", "MaximalLightning", "StartingLightning" }
                            .Select(p => p.Substring(0, p.Length - 9).ToLowerInvariant() + " " + Light.Format(area.Prop(p))));
                    }
                    catch (Exception e) { waypoints = "(unreadable: " + e.Message + ")"; }
                }
                Console.WriteLine($"{z.Name,-24} {z.DisplayName ?? "",-32} [{z.Source}] {waypoints}");
            }
        }

        /// <summary>ctool dialogs [filter]: the game's dialogs (names to reuse), or one dialog in words.</summary>
        public static void Dialogs(GameRuntime game, string[] args)
        {
            var filter = Filter(args);
            var campaign = Option(args, "--campaign");
            var roots = new[] { campaign == null ? null : Path.Combine(campaign, "data", "Dialogs"), Path.Combine(game.DataDirectory, "Dialogs") }.Where(r => r != null && Directory.Exists(r));
            var exact = roots.Select(r => Path.Combine(r, (filter ?? "") + ".udlg")).FirstOrDefault(File.Exists);
            if (exact != null)
            {
                var doc = DialogDocument.Open(game, exact);
                var parents = new HashSet<object>();
                void Walk(DialogNode n, string indent, HashSet<object> seen)
                {
                    var logic = (n.Condition != null ? $" [if {doc.Logic.Describe(n.Condition)}]" : "") + (n.Actions?.Count > 0 ? " → " + string.Join("; ", n.Actions.Cast<object>().Select(doc.Logic.Describe)) : "");
                    if (n.Kind != DialogNodeKind.Start) Console.WriteLine($"{indent}{(n.Kind == DialogNodeKind.Npc ? "NPC" : "PLAYER")}: {n.Title}{logic}");
                    if (!seen.Add(n.Element)) { Console.WriteLine($"{indent}  (back to the line above)"); return; }
                    foreach (var a in n.Answers) Walk(a, indent + "  ", seen);
                    foreach (var x in n.Next) Walk(x, indent + "  ", seen);
                }
                Walk(doc.Start, "", new HashSet<object>());
                return;
            }
            foreach (var r in roots)
                foreach (var f in Directory.GetFiles(r, "*.udlg", SearchOption.AllDirectories))
                {
                    var name = Path.ChangeExtension(f.Substring(r.Length + 1), null);
                    if (filter == null || Contains(name, filter)) Console.WriteLine(name);
                }
        }

        /// <summary>ctool names: the words conditions and placements accept (skills, attributes, genders, facings, comparisons).</summary>
        public static void Names(GameRuntime game)
        {
            var logic = new DialogLogic(game);
            Console.WriteLine("skills:      " + string.Join(", ", logic.Skills));
            Console.WriteLine("attributes:  " + string.Join(", ", logic.Attributes));
            Console.WriteLine("genders:     " + string.Join(", ", logic.Genders));
            Console.WriteLine("facings:     " + string.Join(", ", new Zones(game).Directions));
            Console.WriteLine("comparisons: " + string.Join(" ", DialogLogic.Comparisons));
            Console.WriteLine("loot categories (containers' \"loot\"): " + string.Join(", ", PlacedObject.LootCategories(game)));
            var npc = new Characters(game).Read(new Characters(game).GameCatalog().First(c => c.Definition == "ezra").File);
            Console.WriteLine("NPC attributes (as \"attributes\" keys): " + string.Join(", ", npc.Attributes.Select(a => a.Name)));
            Console.WriteLine("NPC skills (as \"skills\" keys): " + string.Join(", ", npc.Skills.Select(a => a.Name)));
        }

        /// <summary>ctool factions: faction ids the game's characters use.</summary>
        public static void Factions(GameRuntime game)
        {
            foreach (var f in new Characters(game).Factions()) Console.WriteLine(f);
        }

        /// <summary>ctool preview &lt;palette path&gt; &lt;out.png&gt; [--campaign folder]: what a palette item looks like.</summary>
        public static int Preview(GameRuntime game, string[] args)
        {
            var campaign = Option(args, "--campaign");
            var blueprints = new Blueprints(game);
            var all = (campaign != null ? blueprints.Campaign(campaign) : new List<Blueprint>()).Concat(blueprints.All);
            var bp = all.FirstOrDefault(b => string.Equals(b.Path, args[1], StringComparison.OrdinalIgnoreCase));
            if (bp == null) { Console.WriteLine($"no palette item {args[1]} (ctool palette <filter>)"); return 1; }
            var picture = new ZoneRenderer(game, new SpriteLibrary(game)).Preview(blueprints.Create(bp));
            if (!(picture is var (texture, source))) { Console.WriteLine("no picture for it (its look is chosen at run time)"); return 1; }
            CampaignAssets.SavePng(texture, source, args[2]);
            Console.WriteLine($"{bp.Path}: {source.Width}x{source.Height} px → {args[2]}");
            return 0;
        }

        private static string Filter(string[] args)
        {
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i].StartsWith("--", StringComparison.Ordinal)) { i++; continue; }
                return args[i];
            }
            return null;
        }

        private static string Option(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i > 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private static bool Contains(string text, string part) => text != null && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
