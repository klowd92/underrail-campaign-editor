using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Packaging: a clean test campaign packs with no errors; each seeded mistake is found (unknown quest, travel to a
    /// missing zone, a path from this machine, an NPC item without its definition, a placed NPC's missing dialog); the zip holds
    /// the campaign, the plugin, INSTALL.txt, Install.cmd with the installer scripts and the bundled BepInEx, with dialogs uncompressed.</summary>
    internal static class PackTest
    {
        public static void Run(GameRuntime game, string campaign, string sampleCampaign, string pluginDll)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            NpcInGame.Prepare(game, campaign, sampleCampaign, "my_zone", 14, 9);
            // The test campaign is built on Sample (its copy of my_zone: the locale and an exit's destination live in Sample).
            Check(new CampaignPackage(game, campaign).Check().Any(i => i.Severity == Severity.Error && i.Message.Contains("locale definition")),
                "alone, it is found to depend on another campaign (my_zone's locale)");
            var package = new CampaignPackage(game, campaign, new[] { sampleCampaign });
            var clean = package.Check();
            foreach (var i in clean) Console.WriteLine("     " + i);
            Check(!clean.Any(i => i.Severity == Severity.Error), "with Sample required: no errors (NPC, dialog, quests, new zone, copied my_zone)");

            var zip = campaign + ".zip";
            package.Write(zip, pluginDll);
            using (var z = ZipFile.OpenRead(zip))
            {
                var names = z.Entries.Select(e => e.FullName).ToList();
                var dialog = z.Entries.Single(e => e.FullName.EndsWith("qt_marta.udlg"));
                var head = new byte[26];
                using (var s = dialog.Open()) s.Read(head, 0, 26);
                string note;
                using (var r = new StreamReader(z.GetEntry("INSTALL.txt").Open())) note = r.ReadToEnd();
                Check(note.Contains("needs these campaigns installed too: Sample"), "INSTALL.txt names the required campaign");
                Check(names.Contains("INSTALL.txt") && names.Contains("BepInEx/plugins/UnderrailCampaign/Underrail.Campaign.Plugin.dll")
                    && names.Any(n => n.StartsWith($"Campaigns/{package.Name}/data/Maps/Locale/Static/qt_room.uz")) && !(head[24] == 0x1f && head[25] == 0x8b),
                    $"zip: {names.Count} files, campaign + plugin + INSTALL.txt, dialogs uncompressed");
                string script;
                using (var r = new StreamReader(z.GetEntry("install/install-campaign.ps1").Open())) script = r.ReadToEnd();
                string requires;
                using (var r = new StreamReader(z.GetEntry("install/requires.txt").Open())) requires = r.ReadToEnd();
                Check(names.Contains("Install.cmd") && names.Contains("install/UnderrailSetup.ps1") && script.Contains("Install-BepInEx")
                    && requires.Trim() == "Sample" && note.Contains("Install.cmd"),
                    "installer: Install.cmd, install\\install-campaign.ps1 + UnderrailSetup.ps1, requires.txt names Sample");
                Check(names.Contains("install/bepinex/BepInEx.NET.Framework.Launcher.exe") && names.Contains("install/bepinex/BepInEx/core/BepInEx.Core.dll")
                    && names.Contains("install/bepinex/BepInEx/LICENSE-BepInEx.txt"),
                    "BepInEx bundled: launcher, core, LGPL license");
            }

            // Seeded mistakes.
            var logic = new DialogLogic(game);
            var bad = DialogDocument.New(game, @"campaign\bad", "qt_marta", "Broken on purpose.");
            bad.Start.Next[0].Actions.Add(logic.StartQuest("no_such_quest"));
            bad.Start.Next[0].Actions.Add(logic.TravelTo("no_such_zone", "Start"));
            bad.Start.Next[0].Text = @"See C:\Users\someone\notes.txt";
            bad.Save(Path.Combine(campaign, @"data\Dialogs\campaign\bad.udlg"));
            var item = Characters.BlueprintFile(campaign, "qt_marta");
            File.Copy(item, Path.Combine(Path.GetDirectoryName(item), "npc_ghost.upeb"));
            var issues = package.Check().Where(i => i.Severity == Severity.Error).ToList();
            foreach (var i in issues) Console.WriteLine("     " + i);
            Check(issues.Any(i => i.Message.Contains("no_such_quest")), "found: a dialog starting an unknown quest");
            Check(issues.Any(i => i.Message.Contains("no_such_zone")), "found: travel to a missing zone");
            Check(issues.Any(i => i.Message.Contains("path from this machine")), "found: a path from this machine");
            Check(issues.Any(i => i.Message.Contains("without its definition")), "found: an NPC palette item without its definition");
            File.Delete(Path.Combine(campaign, @"data\Dialogs\campaign\qt_marta.udlg"));
            Check(package.Check().Any(i => i.Severity == Severity.Error && i.Message.Contains("talks with dialog")), "found: a placed NPC whose dialog is missing");
        }
    }
}
