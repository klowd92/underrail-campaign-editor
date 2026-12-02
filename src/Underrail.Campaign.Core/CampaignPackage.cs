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
    /// Campaigns\&lt;name&gt;\..., the plugin (BepInEx\plugins\UnderrailCampaign), INSTALL.txt, and Install.cmd with install\ (the
    /// installer scripts from tools\ and the bundled BepInEx). Dialogs go in uncompressed (the game reads no other kind). Players
    /// need their own game; Install.cmd finds it and sets up BepInEx.
    /// </summary>
    public sealed class CampaignPackage
    {
        private static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".uz"] = "Z", [".uzl"] = "ZL", [".udlg"] = "DM", [".char"] = "CD", [".upeb"] = "EB", [".mu"] = "MU", [".world"] = "WM", [".item"] = "I", [".store"] = "S1", [".iconset"] = "ISD",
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
            var itemRoots = new[] { _game.DataDirectory }.Concat(new[] { _campaign }.Concat(_requires).Select(c => Path.Combine(c, "data"))).ToList();
            bool ItemExists(string path) => itemRoots.Any(root => File.Exists(Path.Combine(root, ItemDefinition.Folder, path + ".item")));
            foreach (var f in files)
            {
                if (Kinds.TryGetValue(Path.GetExtension(f), out var tag))
                {
                    object read = null;
                    try { read = _game.Read(f, tag); }
                    catch (Exception ex) { Add(Severity.Error, Rel(f), "the game can't read it: " + Inner(ex).Message); }
                    // Items it names (store shipments, NPC gear, containers, give-item jobs): the game shows a blank default item
                    // for a missing one.
                    if (read != null && tag != "I")
                        foreach (var path in Items.PathsNamedIn(read).Where(p => !ItemExists(p)).OrderBy(p => p))
                            Add(Severity.Error, Rel(f), $"names item {path}, which is in neither the game nor {(_requires.Count > 0 ? "these campaigns" : "this campaign")} (data\\{ItemDefinition.Folder}\\{path}.item)");
                    if (read != null && tag == "I") CheckItem(read, f, Add, Rel);
                }
                if (!Kinds.ContainsKey(Path.GetExtension(f)) && !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                var bytes = Unpacked(File.ReadAllBytes(f));
                var text = Encoding.UTF8.GetString(bytes) + "\n" + Encoding.Unicode.GetString(bytes);
                var m = machinePath.Match(text);
                if (m.Success) Add(Severity.Error, Rel(f), $"holds a path from this machine ({m.Value}...): it won't exist on players' machines");
            }

            // Quests.
            // CampaignRuntime: bundled for UnderRailWorks players when the items need it.
            if (NeedsWorksRuntime && WorksModBundle.Find() == null)
                Add(Severity.Warning, CampaignManifest.FileName, $"its items need the {CampaignManifest.RuntimeMod} mod under UnderRailWorks, and no build of it was found to put in the zip (install the tools with it, or build src\\Underrail.Campaign.Works): UnderRailWorks players would have to install it themselves");

            // mod.json (UnderRailWorks): written when packaging if missing; one that's there must load.
            foreach (var problem in CampaignManifest.Problems(_campaign)) Add(Severity.Error, CampaignManifest.FileName, problem);

            var questFile = CampaignQuests.SourceOf(_campaign) is string qf ? Rel(qf) : CampaignQuests.RelativeFile;
            try
            {
                var gameQuests = CampaignQuests.GameQuests(_game);
                foreach (var q in CampaignQuests.Load(_campaign))
                {
                    if (CampaignQuests.Problem(q) is string p) Add(Severity.Error, questFile, p);
                    else if (gameQuests.ContainsKey(q.Name))
                        Add(Severity.Warning, questFile, $"quest {q.Name} has the name of one of the game's quests: the campaign plugin replaces the game's; under UnderRailWorks your dialogs and triggers naming {q.Name} act on the game's quest (Works stores yours as <mod id>.{q.Name} and warns)");
                }
                // Under UnderRailWorks a plain quest name in game data means the mod quest with that id, the later campaign's when
                // two define it: a campaign built on another must not reuse its quest ids.
                foreach (var other in _requires)
                {
                    var theirs = new HashSet<string>(CampaignQuests.Load(other).Select(q => q.Name), StringComparer.OrdinalIgnoreCase);
                    foreach (var q in CampaignQuests.Load(_campaign).Where(q => theirs.Contains(q.Name)))
                        Add(Severity.Warning, questFile, $"quest {q.Name} is also a quest of {Path.GetFileName(other)}, which this campaign requires: under UnderRailWorks dialogs and triggers naming {q.Name} act on one of them only (the later in the load order); give it another name");
                }
                if (CampaignQuests.SourceOf(_campaign) == CampaignQuests.LegacyFileOf(_campaign))
                    Add(Severity.Warning, questFile, $"the old quest file: open the Quests window and save (or ctool build) to move them to {CampaignQuests.RelativeFile}, which UnderRailWorks reads too");
            }
            catch (Exception ex) { Add(Severity.Error, questFile, "can't be read: " + ex.Message); }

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
                    else if ((tag == "SQA" || tag == "C33" || tag == "C34") && a.Get(tag + ":QN") is string plainQuest && CampaignQuests.IsPlainName(_campaign, plainQuest))
                        Add(Severity.Info, Rel(f), $"{doc.Logic.Describe(a)}: names the campaign's quest by its plain name; {CampaignQuests.GameName(_campaign, plainQuest)} is safer (UnderRailWorks' advice: a plain name that is also a game quest's acts on the game's). Pick it again in the dialog editor to change it");
                    if (tag == "ZTA" && !zoneNames.Contains(a.Get("ZTA:D")?.Get("LR:LI") as string ?? ""))
                        Add(Severity.Error, Rel(f), $"{doc.Logic.Describe(a)}: no such zone");
                }
            }

            CheckIcons(Add);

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

        /// <summary>The campaign's named icons: each picture there.</summary>
        private void CheckIcons(Action<Severity, string, string> add)
        {
            try
            {
                foreach (var kv in CampaignIcons.Read(_game, _campaign))
                    if (CampaignItems.IconPicture(_game, new[] { _campaign }.Concat(_requires), kv.Key) == null)
                        add(Severity.Error, CampaignIcons.RelativeFile, $"icon {kv.Key}: its picture isn't there");
            }
            catch (Exception ex) { add(Severity.Error, CampaignIcons.RelativeFile, "can't be read: " + Inner(ex).Message); }
        }

        /// <summary>A campaign item: an icon the game can find, a code no other item has.</summary>
        private void CheckItem(object definition, string file, Action<Severity, string, string> add, Func<string, string> rel)
        {
            var icon = definition.Get("I:VM") as string;
            if (!string.IsNullOrEmpty(icon) && !CampaignItems.IsComposedIcon(icon) && CampaignItems.IconPicture(_game, new[] { _campaign }.Concat(_requires), icon) == null)
                add(Severity.Error, rel(file), $"its icon {icon} isn't there (data\\icons\\{icon.Substring(0, Math.Max(0, icon.LastIndexOf('.')))}.xnb, picture {icon.Substring(icon.LastIndexOf('.') + 1)})");
            var code = definition.Get("I:C") as string;
            var others = new Items(_game).GameItems().Where(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase)).ToList();
            if (others.Count > 0 && !file.Replace('/', '\\').EndsWith(@"\" + others[0].Path + ".item", StringComparison.OrdinalIgnoreCase))
                add(Severity.Warning, rel(file), $"has the code {code} of the game's {others[0].Name} ({others[0].Path}): \"has item\" and \"take item\" can't tell them apart");
        }

        /// <summary>Writes the zip: Campaigns\&lt;name&gt;\..., the plugin dll, INSTALL.txt, Install.cmd and install\ (scripts,
        /// requires.txt, BepInEx from <paramref name="bepinexDir"/> or <see cref="BepInExBundle.Find"/>).</summary>
        /// <summary>Whether this campaign, or a campaign it requires, needs the CampaignRuntime mod under UnderRailWorks.</summary>
        public bool NeedsWorksRuntime => new[] { _campaign }.Concat(_requires).Any(CampaignManifest.NeedsRuntime);

        public void Write(string zipPath, string pluginDll, string bepinexDir = null, string worksModDir = null)
        {
            // CampaignRuntime for UnderRailWorks players, when the campaign's items need it (Install.cmd installs it into Mods).
            worksModDir = NeedsWorksRuntime ? worksModDir ?? WorksModBundle.Find() : null;
            if (worksModDir != null && !WorksModBundle.IsBundle(worksModDir)) throw new FileNotFoundException("Not a CampaignRuntime build (CampaignRuntime.dll and mod.json): " + worksModDir);
            if (!File.Exists(pluginDll)) throw new FileNotFoundException("The plugin isn't built or installed.", pluginDll);
            bepinexDir = bepinexDir ?? BepInExBundle.Find();
            if (!BepInExBundle.IsBundle(bepinexDir))
                throw new FileNotFoundException("The bundled BepInEx is missing: reinstall the tools (tools\\install.ps1), or run tools\\get-bepinex.ps1 in a source copy.");
            if (File.Exists(zipPath)) File.Delete(zipPath);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath)));
            CampaignManifest.Ensure(_campaign, _requires);     // the zip installs as an UnderRailWorks mod too
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var f in CampaignFiles(_campaign))
                {
                    var bytes = File.ReadAllBytes(f);
                    if (f.EndsWith(".udlg", StringComparison.OrdinalIgnoreCase)) bytes = Unpacked(bytes);
                    Entry(zip, $@"Campaigns\{Name}\{f.Substring(_campaign.Length + 1)}", bytes);
                }
                Entry(zip, @"BepInEx\plugins\UnderrailCampaign\" + Path.GetFileName(pluginDll), File.ReadAllBytes(pluginDll));
                Entry(zip, "INSTALL.txt", Encoding.UTF8.GetBytes(InstallNote()));
                Entry(zip, "Install.cmd", Encoding.ASCII.GetBytes(InstallCmd));
                foreach (var script in new[] { "UnderrailSetup.ps1", "install-campaign.ps1" }) Entry(zip, @"install\" + script, Resource(script));
                if (worksModDir != null)
                    foreach (var f in new[] { "CampaignRuntime.dll", "mod.json" })
                        Entry(zip, $@"Mods\{CampaignManifest.RuntimeMod}\{f}", File.ReadAllBytes(Path.Combine(worksModDir, f)));
                if (_requires.Count > 0) Entry(zip, @"install\requires.txt", Encoding.UTF8.GetBytes(string.Join("\r\n", Requires) + "\r\n"));
                var bundle = Path.GetFullPath(bepinexDir).TrimEnd('\\');
                foreach (var f in Directory.GetFiles(bundle, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    Entry(zip, @"install\bepinex\" + f.Substring(bundle.Length + 1), File.ReadAllBytes(f));
            }
        }

        private const string InstallCmd =
            "@echo off\r\n" +
            "rem Installs this campaign into Underrail: finds the game (Steam or GOG), sets up BepInEx if needed, copies the campaign.\r\n" +
            "rem Options: -GameDir \"<folder with underrail.exe>\"   -Remove (removes this campaign)\r\n" +
            "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0install\\install-campaign.ps1\" %*\r\n" +
            "echo.\r\n" +
            "pause\r\n";

        /// <summary>The installer scripts (tools\UnderrailSetup.ps1, tools\install-campaign.ps1), embedded in this assembly.</summary>
        private static byte[] Resource(string name)
        {
            using (var s = typeof(CampaignPackage).Assembly.GetManifestResourceStream(name))
            using (var m = new MemoryStream())
            {
                if (s == null) throw new InvalidOperationException("missing embedded resource " + name);
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        /// <summary>INSTALL.txt's "by hand" line for UnderRailWorks: the bundled CampaignRuntime too, when there is one.</summary>
        private string RuntimeHint => NeedsWorksRuntime
            ? ", and Mods\\CampaignRuntime too (the campaign's item scripts;\nkeep an installed one if it is newer)"
            : "";

        public string InstallNote() => $@"{Name}: a campaign for Underrail
=====================================

What you need
- Underrail (GOG or Steam), version 1.3.x, for Windows.

Install
1. Unzip this whole file into any folder (not into the game folder).
2. Double-click Install.cmd. It finds the game (Steam or GOG), then:
   - installs BepInEx (the mod loader; included, version 6 for .NET Framework) if the game has none, and sets it to start
     underrail.exe (BepInEx\config\BepInEx.cfg, [Preloader.Entrypoint] Assembly = underrail.exe);
   - copies the campaign loader to BepInEx\plugins\UnderrailCampaign and the campaign to Campaigns\{Name};
   - makes the shortcut ""Launch UnderRail (with campaigns)"" in the Start menu and the game folder.
   No game file is changed. If the game isn't found: Install.cmd -GameDir ""D:\Games\Underrail"" (the folder with underrail.exe).
{(_requires.Count == 0 ? "" : "   It needs these campaigns installed too: " + string.Join(", ", Requires) + ".\n")}3. Start the game with ""Launch UnderRail (with campaigns)"". Steam, GOG Galaxy and underrail.exe start it without campaigns.
   BepInEx\LogOutput.log lists what the loader found (""Patched ..."", ""Quest ..."", ""Loading ..."").

With UnderRailWorks (github.com/Rhiyo/UnderRailWorks) installed in the game, Install.cmd puts the campaign in
Mods\<its id> instead, as a Works mod: no BepInEx and no shortcut. Start the game as usual; the main menu's Mods screen
lists the campaign. By hand: copy Campaigns\{Name} of this zip to the game's Mods folder{RuntimeHint}.

By hand instead: copy install\bepinex\* into the game folder (skip if BepInEx is there), set the line above in
BepInEx\config\BepInEx.cfg, copy the Campaigns and BepInEx folders of this zip into the game folder, and start
BepInEx.NET.Framework.Launcher.exe.

Uninstall
- Install.cmd -Remove deletes Campaigns\{Name}. Saves made while playing the campaign need it installed.
- Delete BepInEx\plugins\UnderrailCampaign when no campaign is left.

BepInEx is free software under the LGPL-2.1 (install\bepinex\BepInEx\LICENSE-BepInEx.txt), from
https://github.com/BepInEx/BepInEx.

A fan-made campaign, made with the unofficial Underrail campaign tools. Not affiliated with, endorsed by or supported by
Stygian Software. Underrail and its content are © Stygian Software; this package holds no game files and needs your own
copy of the game. Back up your saves. Use at your own risk.
";

        /// <summary>What a campaign is made of, as the loaders read it: data\ (laid over the game's), content\ (content packs:
        /// quests) and mod.json (UnderRailWorks' description of the campaign as a mod).</summary>
        public static IEnumerable<string> CampaignFiles(string campaign)
        {
            var files = new List<string>();
            foreach (var folder in new[] { "data", "content" })
            {
                var dir = Path.Combine(campaign, folder);
                if (Directory.Exists(dir)) files.AddRange(Directory.GetFiles(dir, "*", SearchOption.AllDirectories));
            }
            var mod = Path.Combine(campaign, "mod.json");
            if (File.Exists(mod)) files.Add(mod);
            return files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
        }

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

namespace Underrail.Campaign.Core
{
    /// <summary>The BepInEx that packaged campaigns carry (tools\bepinex.txt): bepinex\ next to the installed tools, or a source
    /// copy's out\bepinex (tools\get-bepinex.ps1).</summary>
    /// <summary>
    /// The CampaignRuntime mod for UnderRailWorks (src/Underrail.Campaign.Works) to put into campaign zips: the installed tools'
    /// works\CampaignRuntime (install.ps1 puts it there), else a source build's bin\Release\CampaignRuntime.
    /// </summary>
    public static class WorksModBundle
    {
        public const string Folder = @"works\CampaignRuntime";

        public static string Find()
        {
            var dir = AppDomain.CurrentDomain.BaseDirectory;
            var installed = Path.Combine(dir, Folder);
            if (IsBundle(installed)) return installed;
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
            {
                var built = Path.Combine(d.FullName, @"src\Underrail.Campaign.Works\bin\Release\CampaignRuntime");
                if (IsBundle(built)) return built;
            }
            return null;
        }

        public static bool IsBundle(string dir) => dir != null && File.Exists(Path.Combine(dir, "CampaignRuntime.dll")) && File.Exists(Path.Combine(dir, "mod.json"));
    }

    public static class BepInExBundle
    {
        public static string Find()
        {
            var dir = AppDomain.CurrentDomain.BaseDirectory;
            var installed = Path.Combine(dir, "bepinex");
            if (IsBundle(installed)) return installed;
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
            {
                var built = Path.Combine(d.FullName, "out", "bepinex");
                if (IsBundle(built)) return built;
            }
            return null;
        }

        public static bool IsBundle(string dir) => dir != null && File.Exists(Path.Combine(dir, "BepInEx.NET.Framework.Launcher.exe"))
            && File.Exists(Path.Combine(dir, @"BepInEx\core\BepInEx.Core.dll"));
    }
}
