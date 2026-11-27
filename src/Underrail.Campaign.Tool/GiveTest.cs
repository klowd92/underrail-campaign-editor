using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Giving items and experience: the item catalog, items made from their library path, the game's own give jobs
    /// (who receives), a dialog's give actions and a trigger's give job saved and read back.</summary>
    internal static class GiveTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var items = new Items(game);
            var watch = Stopwatch.StartNew();
            var all = items.All();
            var credits = items.Find(@"currency\sgscredits");
            Check(all.Count > 1400 && credits?.Code == "currency.sgs" && credits.Name == "SGS Credits" && items.Find("currency.sgs") == credits,
                $"{all.Count} items in {watch.ElapsedMilliseconds} ms; {credits?.Label}");
            var medkit = items.Find("med.healthHypo");
            var made = items.Make(medkit.Path, 3);
            Check((int)made.Prop("Stacks") == 3 && (bool)made.Prop("IsLibraryItem"), $"made 3 × {medkit.Label}");

            // The game's dialogs give to the player's party (GIJ:GT), the value TriggerLogic uses.
            var gameGive = new[] { "bigbret1", "arlene1", "abram" }.Select(n => Path.Combine(game.DataDirectory, @"Dialogs\characters", n + ".udlg"))
                .Select(f => DialogDocument.Open(game, f)).SelectMany(d => d.Nodes().Where(n => n.Actions != null).SelectMany(n => n.Actions.Cast<object>()))
                .Where(a => d0(a) == "EJA" && d0(a.Get("EJA:J")) == "GIJ").Select(a => a.Get("EJA:J")).ToList();
            string d0(object o) => o == null ? null : Data.TagOf(game, o.GetType());
            var logic = new TriggerLogic(game);
            Check(gameGive.Count > 0 && gameGive.All(j => Convert.ToInt32(j.Get("GIJ:GT")) == TriggerLogic.PlayerParty),
                $"{gameGive.Count} give jobs in game dialogs, all to the player's party; e.g. {logic.Describe(gameGive[0])}");

            var dialog = DialogDocument.New(game, @"campaign\give_test", "marta", "Take these.");
            var line = dialog.Start.Next[0];
            line.Actions.Add(dialog.Logic.GiveItem(@"currency\sgscredits", 350));
            line.Actions.Add(dialog.Logic.GiveItem(medkit.Path, 2));
            line.Actions.Add(dialog.Logic.GiveExperience(250));
            line.Actions.Add(dialog.Logic.TravelTo("my_zone", "Start"));
            var file = Path.Combine(campaign, @"data\Dialogs\campaign\give_test.udlg");
            dialog.Save(file);
            var back = DialogDocument.Open(game, file);
            var words = back.Start.Next[0].Actions.Cast<object>().Select(back.Logic.Describe).ToList();
            foreach (var w in words) Console.WriteLine("     " + w);
            Check(words.Count == 4 && words[0] == @"give 350 × SGS Credits (currency\sgscredits)" && words[1].StartsWith("give 2 × ") && words[2] == "give 250 experience (classic only)"
                && words[3] == "take the player to my_zone (waypoint Start)"
                && back.Start.Next[0].Actions.Cast<object>().All(back.Logic.IsEditable), "dialog: give items, experience, travel; saved and read back in words");

            var blueprints = new Blueprints(game);
            var doc = ZoneDocument.New(game, "give_test", 6, 6, blueprints, blueprints.All.First(b => b.Path == @"floor\cavelux"), null);
            var t = doc.AddScriptTrigger(doc.Area(0), "stash", new Point(1, 1), 2, 2);
            t.OnEnter.Add(logic.GiveItem(medkit.Path, 1));
            doc.Save(campaign);
            var zone = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new[] { campaign }).Single(z => z.Name == "give_test"));
            var job = logic.View(Zones.FindTrigger(zone.Area(0), "stash")).OnEnter[0];
            Check(logic.Describe(job) == $"give 1 × {medkit.Name} ({medkit.Path})", "trigger: give job read back: " + logic.Describe(job));
        }
    }
}
