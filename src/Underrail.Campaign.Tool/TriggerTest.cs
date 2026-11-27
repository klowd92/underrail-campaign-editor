using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Script triggers: one with a condition and each kind of job, saved and read back; the game's triggers in words.</summary>
    internal static class TriggerTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var blueprints = new Blueprints(game);
            var logic = new TriggerLogic(game);
            var conditions = new DialogLogic(game);

            var cc10 = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new string[0]).Single(z => z.Name == "cc10"));
            var hccb = Zones.FindTrigger(cc10.Area(0), "hccb");
            var view = logic.View(hccb);
            Check(view != null && view.Repeat && view.PlayerOnly, $"game trigger hccb: repeat {view?.Repeat}, player only {view?.PlayerOnly}; on enter: {string.Join("; ", view.OnEnter.Cast<object>().Select(j => logic.Describe(j)))}");

            var doc = ZoneDocument.New(game, "trigger_test", 8, 8, blueprints, blueprints.All.First(b => b.Path == @"floor\cavelux"), null);
            var area = doc.Area(0);
            var npc = doc.Place(area, blueprints, blueprints.All.First(b => b.Template == "ChT" && b.Path.EndsWith("ezra", StringComparison.OrdinalIgnoreCase)), new Vector3(5, 5, 0));
            var npcId = (Guid)npc.Get("E2:I");
            var t = doc.AddScriptTrigger(area, "meet_marta", new Point(1, 1), 3, 2);
            t.Condition = conditions.VariableIs("context.marta_met", false);
            t.OnEnter.Add(logic.SetVariable("context.marta_met", true));
            t.OnEnter.Add(logic.SetVariable("marta_visits", 1));
            t.OnEnter.Add(logic.StartDialog(@"campaign\marta", npcId));
            t.OnEnter.Add(logic.StartQuest("test_tunnels"));
            t.OnLeave.Add(logic.CompleteQuest("test_tunnels"));
            t.OnLeave.Add(logic.TravelTo("cc7", "Start"));
            doc.Save(campaign);

            var back = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new[] { campaign }).Single(z => z.Name == "trigger_test"));
            var bt = logic.View(Zones.FindTrigger(back.Area(0), "meet_marta"));
            string Name(Guid id) => id == npcId ? "Ezra" : id.ToString();
            var enter = bt.OnEnter.Cast<object>().Select(j => logic.Describe(j, Name)).ToList();
            foreach (var e in enter) Console.WriteLine("     on enter: " + e);
            Check(!bt.Repeat && bt.PlayerOnly && conditions.Describe(bt.Condition) == "context.marta_met is no", "saved and read back: once, player only, condition");
            Check(enter.SequenceEqual(new[] { "set context.marta_met to yes", "set context.marta_visits to 1", @"start dialog campaign\marta with Ezra", "start quest test_tunnels" })
                && logic.Describe(bt.OnLeave[0]) == "complete quest test_tunnels" && logic.Describe(bt.OnLeave[1]) == "take them to cc7 (waypoint Start)", "jobs read back in words (with travel)");
            Check(back.IsExit(bt.Trigger) == false && back.Area(0).Prop("Triggers").Items().Count() == 1, "one trigger, not an exit");

            // A dialog nobody speaks: the game's job dereferences the missing speaker unless it has a speaker name (SIJ:OIAN).
            var narration = logic.StartDialog(@"campaign\marta", null, "Spore haze");
            var bare = logic.StartDialog(@"campaign\marta", npcId);
            bare.Set("SIJ:O", null);
            bool refused = false;
            try { logic.StartDialog(@"campaign\marta", null); } catch (ArgumentException) { refused = true; }
            Check(!ZoneCheck.NoSpeaker(narration) && ZoneCheck.NoSpeaker(bare) && refused
                && logic.Describe(narration) == @"start dialog campaign\marta as narration by 'Spore haze'"
                && logic.Describe(bare).Contains("crashes the game"), "narration has a speaker name; one without NPC or name is refused, flagged and described as a crash");
        }
    }
}
