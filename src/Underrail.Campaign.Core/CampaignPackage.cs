using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Underrail.Campaign.Core
{
    public sealed class PackageIssue
    {
        public Severity Severity;
        public string File;     // relative to the campaign folder, or null
        public string Message;
        public override string ToString() => $"{Severity}: {(File != null ? File + ": " : "")}{Message}";
    }

    /// <summary>
    /// A campaign packaged for players: checks (every file reads with the game's serializer, no paths from this machine, the zone
    /// check, dialogs' quests and travel destinations, NPC dialogs and definitions, quests) and a zip holding
    /// Campaigns\&lt;name&gt;\..., the plugin (BepInEx\plugins\UnderrailCampaign) and INSTALL.txt. Dialogs go in uncompressed
    /// (the game reads no other kind). Players need their own game and BepInEx; nothing else.
    /// </summary>
    public sealed class CampaignPackage
    {
        private static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".uz"] = "Z", [".uzl"] = "ZL", [".udlg"] = "DM", [".char"] = "CD", [".upeb"] = "EB", [".mu"] = "MU", [".world"] = "WM",
        };

        private readonly GameRuntime _game;
        private readonly string _campaign;
        private readonly List<string> _requires;

        /// <param name="requires">Campaigns this one is built on (players install them too): what they hold counts as present.</param>
        public CampaignPackage(GameRuntime game, string campaignFolder, IEnumerable<string> requires = null)
        {
            _game = game;
            _campaign = Path.GetFullPath(campaignFolder).TrimEnd('\\');
            _requires = (requires ?? Enumerable.Empty<string>()).Select(r => Path.GetFullPath(r).TrimEnd('\\')).ToList();
        }

        public IReadOnlyList<string> Requires => _requires.Select(Path.GetFileName).ToList();

        public string Name => Path.GetFileName(_campaign);

        /// <summary>Everything that would break or surprise a player. Errors should be fixed before sharing.</summary>
        public List<PackageIssue> Check()
        {
            var issues = new List<PackageIssue>();
            void Add(Severity s, string file, string message) => issues.Add(new PackageIssue { Severity = s, File = file, Message = message });
            string Rel(string f) => f.Substring(_campaign.Length + 1);
            var data = Path.Combine(_campaign, "data");
            if (!Directory.Exists(data)) { Add(Severity.Error, null, "no data folder: not a campaign"); return issues; }
            var files = Directory.GetFiles(data, "*", SearchOption.AllDirectories);

            // Every file: readable by the game, no paths from this machine.
            // A drive and at least one folder name ("C:\Users\..."), or a WSL share; only in files that hold names (not textures).
            var machinePath = new Regex(@"[A-Za-z]:\\[A-Za-z0-9 _.()-]{2,}\\|\\\\wsl", RegexOptions.Compiled);
            foreach (var f in files)
            {
                if (Kinds.TryGetValue(Path.GetExtension(f), out var tag))
                {
                    try { _game.Read(f, tag); }
                    catch (Exception ex) { Add(Severity.Error, Rel(f), "the game can't read it: " + Inner(ex).Message); }
                }
                if (!Kinds.ContainsKey(Path.GetExtension(f)) && !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                var bytes = Unpacked(File.ReadAllBytes(f));
                var text = Encoding.UTF8.GetString(bytes) + "\n" + Encoding.Unicode.GetString(bytes);
                var m = machinePath.Match(text);
                if (m.Success) Add(Severity.Error, Rel(f), $"holds a path from this machine ({m.Value}...): it won't exist on players' machines");
            }

            // Quests.
            try
            {
                foreach (var q in CampaignQuests.Load(_campaign))
                    if (CampaignQuests.Problem(q) is string p) Add(Severity.Error, CampaignQuests.RelativeFile, p);
            }
            catch (Exception ex) { Add(Severity.Error, CampaignQuests.RelativeFile, "can't be read: " + ex.Message); }

            // Zones: the zone check, and copies of the game's zones.
            var catalog = ZoneDocument.Catalog(_game, new[] { _campaign }.Concat(_requires));
            var gameZones = new HashSet<string>(ZoneDocument.Catalog(_game, new string[0]).Select(z => z.Name), StringComparer.OrdinalIgnoreCase);
            var dialogs = new Func<string, bool>(d => !string.IsNullOrEmpty(d) && new[] { _game.DataDirectory }.Concat(new[] { _campaign }.Concat(_requires).Select(c => Path.Combine(c, "data")))
                .Any(root => File.Exists(Path.Combine(root, "Dialogs", d + ".udlg"))));
            foreach (var entry in catalog.Where(z => z.Source == Name))
            {
                if (gameZones.Contains(entry.Name))
                    Add(Severity.Info, Rel(entry.ZonePath), $"replaces the game's zone {entry.Name}: the package ships a modified copy of game content");
                try
                {
                    var doc = ZoneDocument.Open(_game, entry);
                    foreach (var p in ZoneCheck.Run(_game, doc, catalog, _campaign, alsoInstalled: _requires))
                        if (p.Severity != Severity.Info) Add(p.Severity, Rel(entry.ZonePath), p.Message);
                    if (doc.Layer != null)
                        foreach (var area in doc.Zone.Prop("Areas").Items())
                            foreach (var e in SafeLayer(doc, area))
                            {
                                var d = e.Prop("Aspects").Items().FirstOrDefault(_game.TypeForTag("LCAEA").IsInstanceOfType)?.Get("LCAEA:DM") as string;
                                if (d != null && !dialogs(d)) Add(Severity.Error, Rel(entry.ZonePath), $"{e.Get("E2:N")} talks with dialog {d}, which doesn't exist");
                                var store = Merchants.StoreOf(_game, e);
                                if (store != null && !new[] { _campaign }.Concat(_requires).Any(c => StoreDocument.Exists(_game, c, store)))
                                    Add(Severity.Error, Rel(entry.ZonePath), $"{e.Get("E2:N")} sells from store {store}, which doesn't exist");
                            }
                }
                catch (Exception ex) { Add(Severity.Error, Rel(entry.ZonePath), "can't be checked: " + Inner(ex).Message); }
            }

            // Dialogs: compressed ones (fixed in the package), quests and travel destinations.
            var zoneNames = new HashSet<string>(catalog.Select(z => z.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var f in files.Where(f => f.EndsWith(".udlg", StringComparison.OrdinalIgnoreCase)))
            {
                if (GameRuntime.IsCompressed(f)) Add(Severity.Info, Rel(f), "saved compressed (by an older editor): the package holds it uncompressed");
                DialogDocument doc;
                try { doc = DialogDocument.Open(_game, f); } catch (Exception) { continue; }
                foreach (var a in doc.Nodes().Where(n => n.Actions != null).SelectMany(n => n.Actions.Cast<object>()))
                {
                    var tag = doc.Logic.TagOf(a);
                    if ((tag == "SQA" || tag == "C33" || tag == "C34") && !new[] { _campaign }.Concat(_requires).Any(c => CampaignQuests.Exists(_game, c, a.Get(tag + ":QN") as string)))
                        Add(Severity.Error, Rel(f), $"{doc.Logic.Describe(a)}: no such quest (add it in the Quests window)");
                    if (tag == "ZTA" && !zoneNames.Contains(a.Get("ZTA:D")?.Get("LR:LI") as string ?? ""))
                        Add(Severity.Error, Rel(f), $"{doc.Logic.Describe(a)}: no such zone");
                }
            }

            // NPC palette items name their definitions.
            var blueprints = Path.Combine(data, @"Meta\Playfield\Blueprints\Locale\Custom");
            if (Directory.Exists(blueprints))
                foreach (var f in Directory.GetFiles(blueprints, "npc_*.upeb", SearchOption.AllDirectories))
                {
                    var id = Path.GetFileNameWithoutExtension(f).Substring("npc_".Length);
                    var campaignOfItem = Path.GetFileName(Path.GetDirectoryName(f));
                    if (!File.Exists(Path.Combine(data, Characters.Folder, Characters.DefinitionName(campaignOfItem, id) + ".char")))
                        Add(Severity.Error, Rel(f), $"NPC palette item without its definition ({Characters.DefinitionName(campaignOfItem, id)}.char)");
                }
            return issues;
        }

        /// <summary>Writes the zip: Campaigns\&lt;name&gt;\..., the plugin dll, INSTALL.txt.</summary>
        public void Write(string zipPath, string pluginDll)
        {
            if (!File.Exists(pluginDll)) throw new FileNotFoundException("The plugin isn't built or installed.", pluginDll);
            if (File.Exists(zipPath)) File.Delete(zipPath);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath)));
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var f in Directory.GetFiles(Path.Combine(_campaign, "data"), "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var bytes = File.ReadAllBytes(f);
                    if (f.EndsWith(".udlg", StringComparison.OrdinalIgnoreCase)) bytes = Unpacked(bytes);
                    Entry(zip, $@"Campaigns\{Name}\{f.Substring(_campaign.Length + 1)}", bytes);
                }
                Entry(zip, @"BepInEx\plugins\UnderrailCampaign\" + Path.GetFileName(pluginDll), File.ReadAllBytes(pluginDll));
                Entry(zip, "INSTALL.txt", Encoding.UTF8.GetBytes(InstallNote()));
            }
        }

        public string InstallNote() => $@"{Name}: a campaign for Underrail
=====================================

What you need
- Underrail (GOG or Steam), version 1.3.x.
- BepInEx 6 for .NET Framework (the mod loader): https://github.com/BepInEx/BepInEx/releases
  (the ""NET.Framework"" build for Windows, x86).

Install
1. Install BepInEx into the game folder (the folder with underrail.exe). Start the game once with
   BepInEx.NET.Framework.Launcher.exe and quit: BepInEx creates its folders.
2. Unzip this file into the game folder. It adds:
     Campaigns\{Name}\...                          the campaign
     BepInEx\plugins\UnderrailCampaign\...           the campaign loader (the same for every campaign)
   No game file is changed.
{(_requires.Count == 0 ? "" : "   It needs these campaigns installed too: " + string.Join(", ", Requires) + ".\n")}3. Start the game with BepInEx.NET.Framework.Launcher.exe (not underrail.exe).
   BepInEx\LogOutput.log lists what the loader found (""Patched ..."", ""Quest ..."", ""Loading ..."").

Uninstall
- Delete Campaigns\{Name}. Saves made while playing the campaign need it installed.
- Delete BepInEx\plugins\UnderrailCampaign when no campaign is left.

A fan-made campaign, made with the unofficial Underrail campaign tools. Not affiliated with, endorsed by or supported by
Stygian Software. Underrail and its content are © Stygian Software; this package holds no game files and needs your own
copy of the game. Back up your saves. Use at your own risk.
";

        // ----- Internals -----

        private static void Entry(ZipArchive zip, string name, byte[] bytes)
        {
            using (var s = zip.CreateEntry(name.Replace('\\', '/'), CompressionLevel.Optimal).Open())
                s.Write(bytes, 0, bytes.Length);
        }

        /// <summary>A data file's bytes uncompressed (24-byte header, then the gzipped rest), or as they are.</summary>
        public static byte[] Unpacked(byte[] bytes)
        {
            if (bytes.Length < 26 || bytes[24] != 0x1f || bytes[25] != 0x8b) return bytes;
            using (var output = new MemoryStream())
            {
                output.Write(bytes, 0, 24);
                using (var gzip = new GZipStream(new MemoryStream(bytes, 24, bytes.Length - 24), CompressionMode.Decompress))
                    gzip.CopyTo(output);
                return output.ToArray();
            }
        }

        private static IEnumerable<object> SafeLayer(ZoneDocument doc, object area)
        {
            try { return Zones.LayerEntities(doc.Layer, area).Cast<object>().ToList(); }
            catch (InvalidOperationException) { return new object[0]; }
        }

        private static Exception Inner(Exception ex)
        {
            while (ex is System.Reflection.TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }
    }
}
