using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Campaign quests: the quest file saved and read back, bad quests refused, the game's quests listed, a quest
    /// registered the way the plugin does it and looked up through the game's own lookup, quest actions in a dialog and a
    /// trigger read back, and the zone check finding a trigger's unknown quest.</summary>
    internal static class QuestTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);

            var quests = new List<Quest>
            {
                new Quest { Name = "test_findRing", Group = "Test campaign", ClassicXp = 750, OddityXp = 2, Journal = "Find Marta's ring in the \"flooded\" well, north of the bar." },
                new Quest { Name = "test_payDebt", Group = "Test campaign", ClassicXp = 100, OddityXp = 0, Journal = "Pay Marta's debt to Old Ezra." },
            };
            CampaignQuests.Save(campaign, quests);
            Console.WriteLine(File.ReadAllText(CampaignQuests.FileOf(campaign)).TrimEnd());
            var back = CampaignQuests.Load(campaign);
            Check(back.Count == 2 && back[0].Name == "test_findRing" && back[0].ClassicXp == 750 && back[0].OddityXp == 2 && back[0].Journal == quests[0].Journal
                && back[1].Group == "Test campaign", "quest file saved and read back");
            var written = File.ReadAllText(CampaignQuests.FileOf(campaign));
            Check(CampaignQuests.FileOf(campaign).EndsWith(@"\content\quests.json") && written.TrimStart().StartsWith("{") && written.Contains("\"quests\": [")
                && written.Contains("{\"id\": \"test_findRing\", \"group\": \"Test campaign\", \"xp\": 750, \"oddityXp\": 2, \"text\": "),
                "written as an UnderRailWorks content pack (content\\quests.json: id, group, xp, oddityXp, text)");

            // A campaign from before the content-pack format: its old file is read, and saving moves it.
            var old = campaign + "_old";
            if (Directory.Exists(old)) Directory.Delete(old, true);
            Directory.CreateDirectory(Path.GetDirectoryName(CampaignQuests.LegacyFileOf(old)));
            File.WriteAllText(CampaignQuests.LegacyFileOf(old), "[\r\n  {\"Name\": \"old_quest\", \"Group\": \"Old\", \"ClassicXp\": 50, \"OddityXp\": 1, \"Journal\": \"Do the old thing.\"}\r\n]\r\n");
            var oldBack = CampaignQuests.Load(old);
            Check(CampaignQuests.SourceOf(old) == CampaignQuests.LegacyFileOf(old) && oldBack.Count == 1 && oldBack[0].Name == "old_quest" && oldBack[0].ClassicXp == 50
                && oldBack[0].OddityXp == 1 && oldBack[0].Journal == "Do the old thing.", "an old campaign's data\\Quests\\quests.json is read");
            CampaignQuests.Save(old, oldBack);
            Check(!File.Exists(CampaignQuests.LegacyFileOf(old)) && !Directory.Exists(Path.GetDirectoryName(CampaignQuests.LegacyFileOf(old)))
                && CampaignQuests.SourceOf(old) == CampaignQuests.FileOf(old) && CampaignQuests.Load(old).Single().Name == "old_quest",
                "saving moves it to content\\quests.json (the old file and its empty folder removed)");
            Check(CampaignQuests.Parse("{ \"text\": { \"quests/x\": \"y\" } }").Count == 0, "a content pack without quests has none");
            Directory.Delete(old, true);

            bool Refused(params Quest[] list) { try { CampaignQuests.Save(campaign + "_bad", list); return false; } catch (ArgumentException) { return true; } }
            Check(Refused(new Quest { Name = "two words", Journal = "x" }) && Refused(new Quest { Name = "noText" })
                && Refused(new Quest { Name = "a", Journal = "x" }, new Quest { Name = "A", Journal = "y" }) && !Directory.Exists(campaign + "_bad"),
                "bad names, missing journal text and duplicates refused");

            var gameQuests = CampaignQuests.GameQuests(game);
            var names = CampaignQuests.Names(game, campaign);
            var id = CampaignQuests.ModIdOf(campaign).ToLowerInvariant();
            Check(gameQuests.Count > 250 && gameQuests.ContainsKey("DutyCalls") && names.Take(2).SequenceEqual(new[] { id + ".test_findRing", id + ".test_payDebt" })
                && CampaignQuests.Exists(game, campaign, "dutycalls") && !CampaignQuests.Exists(game, campaign, "nope")
                && CampaignQuests.Exists(game, campaign, "test_findRing") && CampaignQuests.IsPlainName(campaign, "test_findRing") && !CampaignQuests.IsPlainName(campaign, id + ".test_findRing")
                && CampaignQuests.Resolve(new[] { campaign }, "TEST_FINDRING") == id + ".test_findRing" && CampaignQuests.Resolve(new[] { campaign }, "DutyCalls") == "DutyCalls",
                $"{gameQuests.Count} game quests; pickers list the campaign's first by their names in the game ({id}.test_findRing: mod id lower-cased, the quest's own case); plain names still count; Resolve turns a plain one into the full name, a game quest's stays");

            // As the plugin does it: the quest type (real names), its lookup, the static dictionary, the constructor.
            const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var types = game.Assembly.GetTypes();
            var questType = types.Single(t => new[] { "Name", "Group", "DisplayText", "ClassicExperience", "OddityExperience" }.All(p => t.GetProperty(p) != null));
            var lookup = types.SelectMany(t => t.GetMethods(all)).Single(m => m.ReturnType == questType && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string) }));
            var dictionary = (IDictionary)lookup.DeclaringType.GetFields(all).Single(f => f.FieldType == typeof(Dictionary<,>).MakeGenericType(typeof(string), questType)).GetValue(null);
            // As the plugin does it: by its name in the game, and by its plain name for campaigns made before.
            var q0 = back[0];
            var full = CampaignQuests.GameName(campaign, q0.Name);
            var make = questType.GetConstructor(new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(string) });
            dictionary[full.ToLowerInvariant()] = make.Invoke(new object[] { q0.Group, full, q0.ClassicXp, q0.OddityXp, q0.Journal });
            dictionary[q0.Name.ToLowerInvariant()] = make.Invoke(new object[] { q0.Group, q0.Name, q0.ClassicXp, q0.OddityXp, q0.Journal });
            var found = lookup.Invoke(null, new object[] { full.ToUpperInvariant() });
            var plainFound = lookup.Invoke(null, new object[] { "TEST_FINDRING" });
            Check(found != null && (string)found.Prop("Name") == full && (string)found.Prop("Group") == "Test campaign"
                && (int)found.Prop("ClassicExperience") == 750 && (int)found.Prop("OddityExperience") == 2 && (string)found.Prop("DisplayText") == q0.Journal
                && plainFound != null && (string)plainFound.Prop("Name") == "test_findRing",
                $"registered as the plugin does: the game's lookup finds {full} (any case, a '.' in the name) with name, group, experience, text; and the plain name");
            dictionary.Remove(full.ToLowerInvariant());
            dictionary.Remove(q0.Name.ToLowerInvariant());

            // Dialog actions.
            var dialog = DialogDocument.New(game, @"campaign\quest_test", "marta", "Have you found my ring?");
            var line = dialog.Start.Next[0];
            line.Actions.Add(dialog.Logic.StartQuest("test_findRing"));
            line.Actions.Add(dialog.Logic.CompleteQuest("test_findRing"));
            line.Actions.Add(dialog.Logic.FailQuest("test_payDebt"));
            var file = Path.Combine(campaign, @"data\Dialogs\campaign\quest_test.udlg");
            dialog.Save(file);
            var dback = DialogDocument.Open(game, file);
            var words = dback.Start.Next[0].Actions.Cast<object>().Select(dback.Logic.Describe).ToList();
            Check(words.SequenceEqual(new[] { "start quest test_findRing", "complete quest test_findRing", "fail quest test_payDebt" })
                && dback.Start.Next[0].Actions.Cast<object>().All(dback.Logic.IsEditable), "dialog quest actions read back: " + string.Join("; ", words));

            // Trigger jobs and the zone check.
            var blueprints = new Blueprints(game);
            var logic = new TriggerLogic(game);
            var doc = ZoneDocument.New(game, "quest_test", 8, 8, blueprints, blueprints.All.First(b => b.Path == @"floor\cavelux"), null);
            var t = doc.AddScriptTrigger(doc.Area(0), "ring_found", new Point(1, 1), 2, 2);
            t.OnEnter.Add(logic.CompleteQuest("test_findRing"));
            t.OnEnter.Add(logic.StartQuest("DutyCalls"));
            var catalog = ZoneDocument.Catalog(game, new[] { campaign });
            bool QuestProblem() => ZoneCheck.Run(game, doc, catalog, campaign).Any(p => p.Message.Contains("uses quest"));
            Check(!QuestProblem(), "trigger with the campaign's and a game quest: no problem");
            t.OnLeave.Add(logic.FailQuest("test_noSuchQuest"));
            var problems = ZoneCheck.Run(game, doc, catalog, campaign).Where(p => p.Message.Contains("uses quest")).ToList();
            foreach (var p in problems) Console.WriteLine("     " + p.Message);
            Check(problems.Count == 1 && problems[0].Severity == Severity.Error && problems[0].Message.Contains("test_noSuchQuest"), "zone check: a trigger's unknown quest");
            Check(ZoneCheck.Run(game, doc, catalog, campaign).Count(p => p.Message.Contains("never run")) == 1, "zone check: a once trigger with jobs on leaving");
            t.Repeat = true;
            Check(!ZoneCheck.Run(game, doc, catalog, campaign).Any(p => p.Message.Contains("never run")), "every time: no warning");
        }
    
        /// <summary>
        /// Prepares an in-game check of campaign quests: a test campaign with two quests and a copy of a zone of another
        /// campaign (its static part only; the save keeps its own layer) with three triggers: the east part starts the first
        /// quest, the west part completes it and starts the second, leaving the west part fails the second. Name the test
        /// campaign so it sorts before the zone's campaign (e.g. AAQuestTest), so its copy is loaded; delete it afterwards.
        /// </summary>
        public static void PrepareInGame(GameRuntime game, string testCampaign, string zoneCampaign, string zoneName)
        {
            if (Directory.Exists(testCampaign)) Directory.Delete(testCampaign, true);
            CampaignQuests.Save(testCampaign, new[]
            {
                new Quest { Name = "qt_findRing", Group = "Quest test", ClassicXp = 750, OddityXp = 2, Journal = "Walk to the west side of the room (started by the east trigger)." },
                new Quest { Name = "qt_payDebt", Group = "Quest test", ClassicXp = 100, OddityXp = 1, Journal = "This one fails when you leave the west side." },
            });
            var logic = new TriggerLogic(game);
            var doc = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new[] { zoneCampaign }).Single(z => z.Name == zoneName));
            var area = doc.Area(0);
            var size = area.Prop("Size");
            int w = size.Get<int>("W"), h = size.Get<int>("H");
            var east = doc.AddScriptTrigger(area, "qt_east", new Point(w * 2 / 3, 0), w - w * 2 / 3, h);
            east.OnEnter.Add(logic.StartQuest("qt_findRing"));
            var west = doc.AddScriptTrigger(area, "qt_west", new Point(2, 0), w / 3 - 2, h);
            west.OnEnter.Add(logic.CompleteQuest("qt_findRing"));
            west.OnEnter.Add(logic.StartQuest("qt_payDebt"));
            west.OnLeave.Add(logic.FailQuest("qt_payDebt"));
            west.Repeat = true; // a once trigger switches off after its enter jobs: its leave jobs would never run
            doc.Save(testCampaign, everything: false);
            Console.WriteLine($"{zoneName} ({w}x{h}): east trigger x {w * 2 / 3}..{w - 1} starts qt_findRing; west trigger x 2..{w / 3 - 1} completes it, starts qt_payDebt, leaving fails it");
            Console.WriteLine("saved " + doc.Entry.ZonePath + " and " + CampaignQuests.FileOf(testCampaign));
        }
    }
}
