using System;
using System.IO;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>The campaign builder: the example description builds with no errors into the expected files (zones, locale,
    /// NPCs placed with dialog and store, dialogs, quests, store); broken descriptions fail with a message naming the spot.</summary>
    internal static class BuildTest
    {
        public static void Run(GameRuntime game, string scratch, string example, string sample)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            var campaign = Path.Combine(scratch, "Example");
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var issues = new CampaignBuilder(game, campaign, new[] { sample }, s => { }).Build(CampaignBuilder.Load(example));
            foreach (var i in issues) Console.WriteLine("     " + i);
            Check(!issues.Any(i => i.Severity != Severity.Info), "the example builds with no errors or warnings");
            Check(CampaignManifest.NeedsRuntime(campaign) && CampaignManifest.Read(campaign).TryGetValue("requires", out var req) && ((object[])req).Contains(CampaignManifest.RuntimeMod),
                "the example's stim (a buff) uses a campaign script: its mod.json requires " + CampaignManifest.RuntimeMod);

            var catalog = ZoneDocument.Catalog(game, new[] { campaign, sample });
            var own = catalog.Where(z => z.Source == "Example").Select(z => z.Name).ToList();
            Check(new[] { "ex_outpost", "ex_tunnel", "ex_den", "ce_hideout" }.All(own.Contains) && new World(game).ReadCampaignLocales(campaign).Count == 3,
                $"zones: {string.Join(", ", own)}; 3 locales");
            var outpost = ZoneDocument.Open(game, catalog.First(z => z.Name == "ex_outpost" && z.Source == "Example"));
            var marta = Zones.LayerEntities(outpost.Layer, outpost.Area(0)).Cast<object>().Single(e => (string)e.Get("E2:N") == "Marta");
            Check(new Characters(game).DialogOfEntity(marta) == @"example\marta" && Merchants.StoreOf(game, marta) == "ex_marta", "Marta placed with her dialog and store");
            var crates = Zones.LayerEntities(outpost.Layer, outpost.Area(0)).Cast<object>().Select(e => new PlacedObject(game, e)).Where(o => o.IsContainer).ToList();
            Check(crates.Count(c => c.Owner != null && c.OwnerList("PEA:PF").Contains("neutral") && c.HostilityMode == 1) == 2
                && crates.Count(c => c.Lock != null && c.Locked) == 2 && crates.Sum(c => c.Contents.Sum(i => i.Stacks)) == 6 && crates.Count(c => c.OnOpen.Count == 1) == 1
                && crates.Count(c => c.RandomLoot?.Count == 1) == 1,
                "outpost containers: 2 owned by neutral, 2 locked, 6 Health Hypos, 1 opening job, 1 with random ammo: "
                + string.Join("; ", crates.Where(c => c.RandomLoot?.Count > 0).SelectMany(c => c.RandomLoot.Cast<object>().Select(c.Describe))));
            var guard = new NpcBehaviour(game, Zones.LayerEntities(outpost.Layer, outpost.Area(0)).Cast<object>().Single(e => (string)e.Get("E2:N") == "Outpost Guard"));
            Check(guard.Route.SequenceEqual(new[] { "guard_gate", "guard_store" }) && guard.WaitSeconds == 8 && guard.FaceWaypoint, $"the guard patrols ({guard.Behaviour}): {string.Join(" > ", guard.Route)}");
            var hatchDown = Zones.LayerEntities(outpost.Layer, outpost.Area(0)).Cast<object>().Select(e => new Hatch(game, e)).SingleOrDefault(x => x.IsHatch);
            Check(hatchDown != null && hatchDown.Zone == "ex_den" && hatchDown.Waypoint == "from_tunnel" && new PlacedObject(game, hatchDown.Entity).Lock != null, "outpost: a locked hatch down to the den");
            var den = ZoneDocument.Open(game, catalog.First(z => z.Name == "ex_den" && z.Source == "Example"));
            var ladder = Zones.LayerEntities(den.Layer, den.Area(0)).Cast<object>().Select(e => new PlacedObject(game, e)).SingleOrDefault(o => o.UsableObject != null);
            Check(ladder != null && ladder.Name == "Climb up" && ladder.Cursor == 4 && ladder.OnUse.Count == 1, "den: a ladder to climb up to the outpost");
            var storeroom = outpost.Area(0).Prop("Triggers").Items().Select(new TriggerLogic(game).Guarded).SingleOrDefault(g => g != null);
            Check(storeroom != null && storeroom.Guards.Single() == "neutral" && storeroom.Targets.Single() == "player" && storeroom.Repeat, "outpost: a guarded storeroom");
            var tunnel = ZoneDocument.Open(game, catalog.First(z => z.Name == "ex_tunnel" && z.Source == "Example"));
            Check(Zones.LayerEntities(tunnel.Layer, tunnel.Area(0)).Cast<object>().Count(e => ((string)e.Get("E2:N") ?? "").IndexOf("Rathound", StringComparison.OrdinalIgnoreCase) >= 0) == 2
                && tunnel.Area(0).Prop("Triggers").Items().Count() == 3, "tunnel: 2 rathounds, 2 exits and a trigger");
            var dialog = DialogDocument.Open(game, Path.Combine(campaign, @"data\Dialogs\example\marta.udlg"));
            var words = dialog.Nodes().Where(n => n.Actions != null).SelectMany(n => n.Actions.Cast<object>()).Select(dialog.Logic.Describe).ToList();
            // The description names the quest plainly (ex_rathounds); the dialog names it as the game knows it (UnderRailWorks:
            // <mod id lower-cased>.<name>, the plugin registers the same).
            var questName = CampaignQuests.GameName(campaign, "ex_rathounds");
            Check(questName == "example.ex_rathounds" && words.Contains("start quest " + questName) && words.Contains("complete quest " + questName)
                && words.Contains("start trading (the NPC's store)") && dialog.Start.Next.Count == 3,
                $"Marta's dialog: 3 greetings, {words.Count} actions (quest {questName}, trade, reward)");
            Check(CampaignQuests.Load(campaign).Single().Name == "ex_rathounds" && StoreDocument.Open(game, StoreDocument.CampaignFile(campaign, "ex_marta")).Shipments.Count == 2,
                "quest and store (2 shipments)");

            foreach (var (json, expect) in new[]
            {
                (@"{""zones"":[{""name"":""z1"",""width"":10,""height"":10,""walls"":[{""wall"":""walls\\cavelux"",""rect"":[0,0,12,10]}]}]}", "zones[0].walls[0].rect"),
                (@"{""zones"":[{""name"":""z1"",""floor"":""walls\\cavelux""}]}", "is a wall, not a floor"),
                (@"{""npcs"":[{""id"":""x"",""from"":""nobody""}]}", "npcs[0].from"),
                (@"{""npcs"":[{""id"":""x"",""from"":""ezra"",""body"":""pl_rb""}]}", "npcs[0].body"),
                (@"{""dialogs"":[{""name"":""d"",""start"":[{""say"":""hi"",""answers"":[{""say"":""a"",""goto"":""nowhere""}]}]}]}", "goto 'nowhere'"),
                (@"{""stores"":[{""name"":""s"",""shipments"":[{""items"":[{""item"":""Pistol""}]}]}]}", "no item 'Pistol'"),
                (@"{""zones"":[{""name"":""z1"",""colour"":""red""}]}", "unknown key colour"),
                (@"{""zones"":[{""name"":""z1"",""objects"":[{""item"":""objects\\lightsources\\tablelamp"",""at"":[2,2],""owner"":{""protectors"":[""neutral""]}}]}]}", "zones[0].objects[0]: owner, lock"),
                (@"{""zones"":[{""name"":""z1"",""objects"":[{""item"":""objects\\containers\\footlocker-g-s"",""at"":[2,2],""owner"":{""react"":""seen""}}]}]}", "zones[0].objects[0].owner: name who protects it"),
                (@"{""zones"":[{""name"":""z1"",""guarded"":[{""rect"":[1,1,2,2]}]}]}", "zones[0].guarded[0].guards"),
                (@"{""zones"":[{""name"":""z1"",""objects"":[{""item"":""objects\\containers\\metalcrate-h"",""at"":[2,2],""use"":{""name"":""Climb""}}]}]}", "zones[0].objects[0].use.do"),
                (@"{""zones"":[{""name"":""z1"",""creatures"":[{""creature"":""creatures\\rathound"",""at"":[2,2],""patrol"":{""route"":[""Start"",""far""]}}]}]}", "no waypoint 'far'"),
                (@"{""zones"":[{""name"":""z1"",""objects"":[{""item"":""objects\\containers\\footlocker-g-s"",""at"":[2,2],""loot"":[{""category"":""Gold""}]}]}]}", "zones[0].objects[0].loot[0].category"),
            })
            {
                var file = Path.Combine(scratch, "bad.json");
                File.WriteAllText(file, json);
                string message = null;
                try { new CampaignBuilder(game, Path.Combine(scratch, "Bad"), null, s => { }).Build(CampaignBuilder.Load(file)); }
                catch (BuildException ex) { message = ex.Message; }
                Check(message != null && message.Contains(expect), "a broken description is refused: " + (message ?? "(no error)"));
            }

            // NPCs started from a prototype (the game's unique NPCs) and from a person placed only in a zone.
            var people = Path.Combine(scratch, "people.json");
            File.WriteAllText(people, @"{""npcs"":[{""id"":""seer"",""from"":""azif"",""name"":""Seer""},{""id"":""medic"",""from"":""zones\\cc10\\heidi"",""name"":""Medic""}]}");
            var peopleCampaign = Path.Combine(scratch, "People");
            if (Directory.Exists(peopleCampaign)) Directory.Delete(peopleCampaign, true);
            var peopleIssues = new CampaignBuilder(game, peopleCampaign, null, s => { }).Build(CampaignBuilder.Load(people));
            var chars = new Characters(game);
            var seer = chars.Read(Characters.DefinitionFile(peopleCampaign, "seer"));
            var medic = chars.Read(Characters.DefinitionFile(peopleCampaign, "medic"));
            Check(!peopleIssues.Any(i => i.Severity == Severity.Error) && seer.Name == "Seer" && seer.Model == "az" && medic.Name == "Medic" && medic.Model == "doc_f1",
                "NPCs from a prototype (\"azif\") and from a zone (\"zones\\cc10\\heidi\")");
        }
    }
}
