using System;
using System.Collections.Generic;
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
                string manifest;
                using (var r = new StreamReader(z.GetEntry($"Campaigns/{package.Name}/mod.json").Open())) manifest = r.ReadToEnd();
                var m = (Dictionary<string, object>)new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(manifest);
                Check((string)m["id"] == CampaignManifest.IdFrom(package.Name) && (string)m["name"] == package.Name && (string)m["version"] == "1.0.0"
                    && (string)m["works"] == CampaignManifest.WorksVersion && ((object[])m["requires"]).Cast<string>().SequenceEqual(new[] { "Sample" })
                    && names.Contains($"Campaigns/{package.Name}/content/quests.json"),
                    "zip: mod.json for UnderRailWorks (id, name, version, works, requires Sample) and content\\quests.json");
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

            // mod.json: an author's keys are kept, packaging again adds nothing twice; a broken one is an error.
            var manifestFile = CampaignManifest.FileOf(campaign);
            File.WriteAllText(manifestFile, File.ReadAllText(manifestFile).Replace("\"version\": \"1.0.0\"", "\"version\": \"2.3.1\"").Replace("\"requires\": [\"Sample\"]", "\"requires\": [\"Sample >= 1.0\"], \"homepage\": \"https://example.org\""));
            CampaignManifest.Ensure(campaign, new[] { sampleCampaign });
            var kept = CampaignManifest.Read(campaign);
            Check((string)kept["version"] == "2.3.1" && (string)kept["homepage"] == "https://example.org" && ((object[])kept["requires"]).Cast<string>().SequenceEqual(new[] { "Sample >= 1.0" }),
                "mod.json: the author's version and keys kept, a required campaign not added twice");
            var goodManifest = File.ReadAllText(manifestFile);
            File.WriteAllText(manifestFile, goodManifest.Replace($"\"id\": \"{CampaignManifest.IdFrom(package.Name)}\"", "\"id\": \"two words\""));
            Check(package.Check().Any(i => i.Severity == Severity.Error && i.File == CampaignManifest.FileName && i.Message.Contains("two words")), "found: a mod.json id UnderRailWorks would refuse");
            File.WriteAllText(manifestFile, goodManifest);
            // The "works" the editor wrote before Dec 2026 (the API number 0.9) is a minimum to today's Works: replaced.
            File.WriteAllText(manifestFile, goodManifest.Replace($"\"works\": \"{CampaignManifest.WorksVersion}\"", "\"works\": \"0.9\""));
            CampaignManifest.Ensure(campaign, new[] { sampleCampaign });
            Check((string)CampaignManifest.Read(campaign)["works"] == CampaignManifest.WorksVersion && !CampaignManifest.Problems(campaign).Any(),
                $"mod.json: an old \"works\": \"0.9\" becomes {CampaignManifest.WorksVersion} (a minimum UnderRailWorks version), which the check accepts");
            File.WriteAllText(manifestFile, goodManifest);

            // A campaign whose items need CampaignRuntime (here: campaign icons) carries it for UnderRailWorks players.
            var fakeRuntime = campaign + "_runtime";
            Directory.CreateDirectory(fakeRuntime);
            File.WriteAllText(Path.Combine(fakeRuntime, "CampaignRuntime.dll"), "test");
            File.WriteAllText(Path.Combine(fakeRuntime, "mod.json"), "{ \"id\": \"CampaignRuntime\", \"version\": \"1.1.0\", \"works\": \"0.0.1-dev\" }");
            var iconset = Path.Combine(campaign, @"data\icons\campaign.iconset");
            Directory.CreateDirectory(Path.GetDirectoryName(iconset));
            File.WriteAllText(iconset, "test");
            package.Write(campaign + "_rt.zip", pluginDll, null, fakeRuntime);
            using (var z = ZipFile.OpenRead(campaign + "_rt.zip"))
            {
                var names = z.Entries.Select(e => e.FullName).ToList();
                string note; using (var r = new StreamReader(z.GetEntry("INSTALL.txt").Open())) note = r.ReadToEnd();
                Check(names.Contains("Mods/CampaignRuntime/CampaignRuntime.dll") && names.Contains("Mods/CampaignRuntime/mod.json") && note.Contains(@"Mods\CampaignRuntime"),
                    "items that need CampaignRuntime: the zip carries Mods\\CampaignRuntime for UnderRailWorks, INSTALL.txt says so");
            }
            File.Delete(iconset);
            CampaignManifest.Ensure(campaign, new[] { sampleCampaign });
            Check(!package.NeedsWorksRuntime && !((object[])CampaignManifest.Read(campaign)["requires"]).Cast<string>().Contains(CampaignManifest.RuntimeMod),
                "without them it isn't needed, and mod.json no longer requires it");
            Directory.Delete(fakeRuntime, true);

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
