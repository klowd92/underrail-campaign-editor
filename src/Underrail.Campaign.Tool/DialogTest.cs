using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>The dialog editor's model: game dialogs open, read in words, save unchanged; a new dialog with each kind of logic.</summary>
    internal static class DialogTest
    {
        public static void Run(GameRuntime game, string folder)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            Directory.CreateDirectory(folder);
            var root = Path.Combine(game.DataDirectory, "Dialogs");
            var files = Directory.GetFiles(root, "*.udlg", SearchOption.AllDirectories);
            int opened = 0, nodes = 0, logic = 0, generic = 0;
            var genericTags = new Dictionary<string, int>();
            foreach (var f in files.Take(300))
            {
                var d = DialogDocument.Open(game, f);
                opened++;
                foreach (var n in d.Nodes())
                {
                    nodes++;
                    var all = new List<object> { n.Condition };
                    if (n.Actions != null) all.AddRange(n.Actions.Cast<object>());
                    foreach (var o in all.Where(o => o != null))
                    {
                        logic++;
                        var words = d.Logic.Describe(o);
                        if (words.StartsWith("game ")) { generic++; var t = d.Logic.TagOf(o); genericTags[t] = genericTags.TryGetValue(t, out var c) ? c + 1 : 1; }
                    }
                }
            }
            Check(opened == Math.Min(300, files.Length), $"{opened} game dialogs open: {nodes} steps, {logic} conditions and actions, {logic - generic} described in words");
            Console.WriteLine("     others: " + string.Join(", ", genericTags.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} {kv.Value}")));

            var broderick = DialogDocument.Open(game, Path.Combine(root, @"characters\broderick.udlg"));
            int before = broderick.Nodes().Count;
            var copy = Path.Combine(folder, "broderick.udlg");
            broderick.Save(copy);
            var again = DialogDocument.Open(game, copy);
            Check(again.Nodes().Count == before && again.Nodes().Select(n => n.Text).SequenceEqual(broderick.Nodes().Select(n => n.Text)), $"a game dialog saves and reopens unchanged ({before} steps, name {broderick.Name})");
            Console.WriteLine("     start → " + string.Join(" | ", broderick.Start.Next.Select(n => $"[{broderick.Logic.Describe(n.Condition)}] {Short(n.Text)}")));

            var doc = DialogDocument.New(game, @"campaign\test_marta", "test_marta", "Hello, stranger.");
            var greet = doc.Start.Next.Single();
            var logicMaker = doc.Logic;
            var again2 = doc.NewNpcLine("Back again?");
            doc.Link(doc.Start, again2);
            greet.Condition = logicMaker.VariableIs("context.marta_met", false);
            greet.Actions.Add(logicMaker.SetVariable("context.marta_met", true));
            var menu = doc.NewNpcLine("");
            doc.Link(greet, menu); doc.Link(again2, menu);
            var ask = doc.NewAnswer("[Persuasion 40] Tell me about the tunnels.");
            ask.Condition = logicMaker.Combine(true, new[] { logicMaker.SkillAtLeast("Persuasion", 40), logicMaker.NumberIs("context.marta_trust", ">=", 2) });
            doc.Link(menu, ask);
            var reply = doc.NewNpcLine("Fine. North tunnel, past the pumps.");
            reply.Actions.Add(logicMaker.AddToNumber("context.marta_trust", 1));
            reply.Actions.Add(logicMaker.StartQuest("test_tunnels"));
            doc.Link(ask, reply); doc.Link(reply, menu);
            var pay = doc.NewAnswer("Here, take these.");
            pay.Condition = logicMaker.HasItem("SmallMedkit", 2);
            pay.Actions.Add(logicMaker.TakeItem("SmallMedkit", 2));
            doc.Link(menu, pay);
            var bye = doc.NewAnswer("Goodbye.");
            doc.Link(menu, bye);
            doc.Move(menu, bye, -1);
            var file = Path.Combine(folder, @"campaign\test_marta.udlg");
            doc.Save(file);
            var back = DialogDocument.Open(game, file);
            var lines = back.Nodes().Select(n => $"{n.Kind} \"{Short(n.Text)}\" when {back.Logic.Describe(n.Condition)}" + (n.Actions?.Count > 0 ? " then " + string.Join("; ", n.Actions.Cast<object>().Select(back.Logic.Describe)) : "")).ToList();
            foreach (var l in lines) Console.WriteLine("     " + l);
            Check(back.Nodes().Count == 8 && back.Name == @"campaign\test_marta", "a new dialog with conditions and actions saves and reopens");
            var head = new byte[26];
            using (var f = File.OpenRead(file)) f.Read(head, 0, head.Length);
            Check(!(head[24] == 0x1f && head[25] == 0x8b), "saved uncompressed (the game reads dialogs uncompressed only)");
            Check(lines.Any(l => l.Contains("(player's Persuasion ≥ 40 and context.marta_trust >= 2)")) && lines.Any(l => l.Contains("add 1 to context.marta_trust; start quest test_tunnels"))
                && lines.Any(l => l.Contains("player has 2 × SmallMedkit")), "conditions and actions read back in words");
            var menuBack = back.Nodes().First(n => n.Kind == DialogNodeKind.Npc && n.Text == "");
            Check(menuBack.Answers.Select(a => a.Text).SequenceEqual(new[] { "[Persuasion 40] Tell me about the tunnels.", "Goodbye.", "Here, take these." }), "answer order (moved up)");
            Check(back.Logic.Variables(back).SequenceEqual(new[] { "context.marta_met", "context.marta_trust" }), "variables used");
            back.Remove(back.Nodes().First(n => n.Text == "Here, take these."));
            Check(back.Nodes().Count == 7, "remove a step");
        }

        private static string Short(string s) => s == null ? "" : s.Length > 50 ? s.Substring(0, 50) + "…" : s;
    }
}
