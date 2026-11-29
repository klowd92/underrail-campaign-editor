using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.NET.Common;
using HarmonyLib;

namespace Underrail.Campaign.Plugin
{
    /// <summary>
    /// Loads campaign content (&lt;game&gt;\Campaigns\&lt;name&gt;\data) into Underrail without modifying game files:
    /// zones, zone layers, dialogs, locale definitions, characters, stores, items, quests, sprite models and textures; and
    /// runs the campaign scripts (items' uses: buffs, mounts). Run the game with BepInEx.NET.Framework.Launcher.exe.
    /// </summary>
    [BepInPlugin("klowd92.underrail.campaign", "Underrail Campaign", "1.1.0")]
    public sealed class CampaignPlugin : BasePlugin
    {
        internal static ManualLogSource Logger;
        internal static Overlay Overlay;
        internal static GameTypes Game;

        public override void Load()
        {
            Logger = Log;
            Overlay = new Overlay(Paths.GameRootPath);
            Log.LogInfo($"Data folder {Overlay.DataRoot}; campaigns: {(Overlay.Campaigns.Count == 0 ? "none" : string.Join(", ", Overlay.Campaigns.Select(Path.GetFileName)))}");

            var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "underrail");
            if (assembly == null)
            {
                Log.LogError("underrail.exe is not loaded; no patches applied. Check [Preloader.Entrypoint] in BepInEx.cfg.");
                return;
            }
            Game = new GameTypes(assembly);
            Log.LogInfo($"Game assembly {assembly.GetName().Version}, {Game.Types.Count} types");

            Patch("zone loader", () => GameTypes.Single(new[] { Game.Tag("Z") },
                    m => m.IsStatic && m.ReturnType == Game.Tag("Z") && GameTypes.Takes(m, typeof(string)), "zone loader"),
                prefix: nameof(Patches.RedirectFirstArgument));
            Patch("zone layer loader", () => GameTypes.Single(new[] { Game.Tag("ZL") },
                    m => m.IsStatic && m.ReturnType == Game.Tag("ZL") && GameTypes.Takes(m, typeof(string)), "zone layer loader"),
                prefix: nameof(Patches.RedirectFirstArgument));
            // First visit to a zone: the game copies Maps\Locale\Static\<zone>_L1.uzl into the save's store,
            // through the store facade's static void (string name, string path).
            Patch("save store import", () =>
                {
                    var store = Game.Types.Single(t => t.GetMethod("GetItemCompressed") != null);
                    var facade = Game.Types.Where(t => t.IsAbstract && t.IsSealed)
                        .Single(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Any(m => m.ReturnType == store && m.GetParameters().Length == 0));
                    return GameTypes.Single(new[] { facade }, m => m.IsStatic && m.IsPublic && m.ReturnType == typeof(void)
                        && GameTypes.Takes(m, typeof(string), typeof(string)), "save store import");
                },
                prefix: nameof(Patches.RedirectSecondArgument));
            Patch("dialog loader", () => GameTypes.Single(Game.Types,
                    m => !m.IsStatic && !m.DeclaringType.IsInterface && m.ReturnType == Game.Tag("DM") && GameTypes.Takes(m, typeof(string)), "dialog loader"),
                prefix: nameof(Patches.RedirectDialog));
            Patch("world map loader", () => GameTypes.Single(Game.Types,
                    m => m.IsStatic && m.ReturnType == Game.Tag("WM") && m.GetParameters().Length == 0, "world map loader"),
                postfix: nameof(Patches.AddLocales));
            // Character definitions (NPCs): the static loader (string name) → definition reads data\Rules\Characters\<name>.char;
            // NPC palette items name them, and placed NPCs with AutoUpdate are refreshed from them when a zone loads.
            Patch("character definition loader", () => GameTypes.Single(Game.Types,
                    m => m.IsStatic && m.ReturnType == Game.Tag("CD") && GameTypes.Takes(m, typeof(string)), "character definition loader"),
                prefix: nameof(Patches.RedirectCharacter));
            // Stores (merchants): the static loader (string name) → store reads Path.Combine(<data>\rules\stores, name) + ".store".
            Patch("store loader", () => GameTypes.Single(Game.Types,
                    m => m.IsStatic && m.ReturnType == Game.Tag("S1") && GameTypes.Takes(m, typeof(string)), "store loader"),
                prefix: nameof(Patches.RedirectStore));
            // Items: every item definition loads through the item library's public static (string path, bool log) → definition, which
            // reads Path.Combine(<data>, Path.Combine("Rules\\Items", path + ".item")) (the class with the real name GetItemDefinition;
            // its cache and factory call it). Saves keep an item's library path, so campaign items load from the campaign each time.
            Patch("item loader", () =>
                {
                    var library = Game.Types.Single(t => t.GetMethod("GetItemDefinition", BindingFlags.Static | BindingFlags.Public) != null);
                    return GameTypes.Single(new[] { library }, m => m.IsStatic && m.IsPublic && m.ReturnType == Game.Tag("I")
                        && GameTypes.Takes(m, typeof(string), typeof(bool)), "item loader");
                },
                prefix: nameof(Patches.RedirectItem));
            // Campaign scripts (items' uses, status effects' actions, XJL jobs): added to the game's named-script table before its
            // first lookup. Every link they use is in ScriptLinks (shared with ctool bindings).
            try
            {
                var links = new Underrail.Campaign.Core.ScriptLinks(assembly, Game.Tag);
                CampaignScriptHost.Install(links);
                Log.LogInfo($"Campaign script links: messages through {links.ShowMessage.DeclaringType.Name}.{links.ShowMessage.Name}, active weapon {links.ActiveWeapon.DeclaringType.Name}.{links.ActiveWeapon.Name}");
                Patch("named scripts", () => links.ScriptLookup, prefix: nameof(Patches.EnsureScripts));
                Patch("status effect actions", () => links.StatusActions, prefix: nameof(Patches.RunStatusAction));
                WeaponAbilities.Install(links, HarmonyInstance, Overlay, Game.Tag);
                Patches.Links = links;
                Patch("icon set", () => links.IconSetLoad, postfix: nameof(Patches.AddCampaignIcons));
                Patch("loot tables", () => links.LootTable, postfix: nameof(Patches.AddCampaignLoot));
            }
            catch (Exception ex)
            {
                Log.LogError($"Could not find what the campaign scripts need: {ex.GetBaseException().Message}");
            }
            // Sprite models: the model library scans data\Meta\Materialization\Locale once, in its constructor (string folder),
            // into a private Dictionary<string, model>.
            Patch("model library", () =>
                {
                    var dictionary = typeof(System.Collections.Generic.Dictionary<,>).MakeGenericType(typeof(string), Game.Tag("MU"));
                    var library = Game.Types.Single(t => t.IsSealed && t.GetConstructor(new[] { typeof(string) }) != null
                        && t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Any(f => f.FieldType == dictionary));
                    return library.GetConstructor(new[] { typeof(string) });
                },
                postfix: nameof(Patches.AddModels));
            // Textures: every content load opens "<content root>\<asset>.xnb" through XNA's ContentManager.OpenStream.
            Patch("texture loader", () =>
                {
                    var manager = Type.GetType("Microsoft.Xna.Framework.Content.ContentManager, Microsoft.Xna.Framework, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553", true);
                    return manager.GetMethod("OpenStream", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(string) }, null);
                },
                prefix: nameof(Patches.OpenCampaignAsset));
            // Quests: the game registers its quests in code at start-up, into a static Dictionary<string, quest> keyed by
            // lower-case name; starting, completing, failing and the journal look them up through a static (string) → quest.
            // The quest type has the real property names below.
            Patch("quest lookup", () =>
                {
                    var quest = Game.Types.Single(t => new[] { "Name", "Group", "DisplayText", "ClassicExperience", "OddityExperience" }.All(p => t.GetProperty(p) != null));
                    return GameTypes.Single(Game.Types, m => m.IsStatic && m.ReturnType == quest && GameTypes.Takes(m, typeof(string)), "quest lookup");
                },
                prefix: nameof(Patches.AddQuests));
            // Journal texts: data\Knowledge\<name>.k files (tag KI) load through a static (string name) → KI in the class that also
            // reads text knowledge files, (string path, string separator) → KI. The journal shows "quests/<quest name>".
            Patch("knowledge loader", () =>
                {
                    var knowledge = Game.Tag("KI");
                    return GameTypes.Single(Game.Types, m => m.IsStatic && m.ReturnType == knowledge && GameTypes.Takes(m, typeof(string))
                        && m.DeclaringType.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Any(o => o.ReturnType == knowledge && GameTypes.Takes(o, typeof(string), typeof(string))),
                        "knowledge loader");
                },
                postfix: nameof(Patches.AddQuestTexts));
        }

        private void Patch(string what, Func<MethodBase> find, string prefix = null, string postfix = null)
        {
            try
            {
                var target = find();
                HarmonyInstance.Patch(target,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(Patches).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(Patches).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic)));
                Log.LogInfo($"Patched {what}: {target.DeclaringType.Name}.{target.Name}");
            }
            catch (Exception ex)
            {
                Log.LogError($"Could not patch {what}: {ex.Message}");
            }
        }
    }

    internal static class Patches
    {
        private static bool _questsAdded;

        /// <summary>Before the first quest lookup after start-up (the game's quests are registered by then): adds the campaigns'
        /// quests (data\Quests\*.json) to the game's quest list. A quest with a game quest's name replaces it.</summary>
        internal static void AddQuests(MethodBase __originalMethod)
        {
            if (_questsAdded) return;
            try
            {
                var quest = __originalMethod is MethodInfo mi ? mi.ReturnType : null;
                var dictionary = (IDictionary)__originalMethod.DeclaringType.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .Single(f => f.FieldType == typeof(System.Collections.Generic.Dictionary<,>).MakeGenericType(typeof(string), quest)).GetValue(null);
                if (dictionary.Count == 0) return;
                _questsAdded = true;
                var make = quest.GetConstructor(new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(string) });
                foreach (var q in QuestFile.All(CampaignPlugin.Overlay))
                {
                    var key = q.Name.ToLowerInvariant();
                    var replaces = dictionary.Contains(key);
                    // The game's constructor: (group, name, classic experience, oddity experience, text).
                    dictionary[key] = make.Invoke(new object[] { q.Group, q.Name, q.ClassicXp, q.OddityXp, q.Journal });
                    CampaignPlugin.Logger.LogInfo($"Quest {q.Name} from {q.File}{(replaces ? " (replaces the game's)" : "")}");
                }
            }
            catch (Exception ex)
            {
                _questsAdded = true;
                CampaignPlugin.Logger.LogError($"Could not add campaign quests: {ex}");
            }
        }

        /// <summary>When the game loads data\Knowledge\quests.k (the journal's texts): adds the campaigns' quest texts.</summary>
        internal static void AddQuestTexts(string __0, object __result)
        {
            if (__result == null || !string.Equals(__0, "quests", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var texts = __result.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Select(f => f.GetValue(__result)).OfType<System.Collections.Generic.IDictionary<string, string>>().First();
                int count = 0;
                foreach (var q in QuestFile.All(CampaignPlugin.Overlay))
                {
                    texts[q.Name.ToLowerInvariant()] = q.Journal;
                    count++;
                }
                if (count > 0) CampaignPlugin.Logger.LogInfo($"Added {count} campaign quest journal texts");
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not add campaign quest texts: {ex}");
            }
        }

        internal static void EnsureScripts(MethodBase __originalMethod) => CampaignScriptHost.EnsureScripts(__originalMethod);

        internal static Underrail.Campaign.Core.ScriptLinks Links;

        private static Dictionary<string, List<(string Path, int Weight, int Min, int Max)>> _loot;

        /// <summary>A loot category's table: the campaign items listed for it (their "CampaignLoot" property) added. Read once,
        /// on the first roll (the game's serializer is ready then).</summary>
        internal static void AddCampaignLoot(object __0, object __result)
        {
            try
            {
                if (_loot == null)
                {
                    _loot = new Dictionary<string, List<(string, int, int, int)>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var campaign in CampaignPlugin.Overlay.Campaigns)
                    {
                        var folder = Path.Combine(campaign, @"data\Rules\Items");
                        if (!Directory.Exists(folder)) continue;
                        foreach (var file in Directory.GetFiles(folder, "*.item", SearchOption.AllDirectories))
                        {
                            var definition = CampaignPlugin.Game.Read(file, CampaignPlugin.Game.Tag("I"));
                            var props = Links.ItemProperties.GetValue(definition);
                            var text = props?.GetType().GetMethod("GetPropertyValue")?.Invoke(props, new object[] { "CampaignLoot" }) as string;
                            if (string.IsNullOrEmpty(text)) continue;
                            var path = file.Substring(folder.Length + 1, file.Length - folder.Length - 1 - ".item".Length);
                            foreach (var e in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':')).Where(p => p.Length == 4))
                            {
                                if (!_loot.TryGetValue(e[0], out var list)) _loot[e[0]] = list = new List<(string, int, int, int)>();
                                list.Add((path, int.Parse(e[1]), int.Parse(e[2]), int.Parse(e[3])));
                            }
                        }
                    }
                    if (_loot.Count > 0) CampaignPlugin.Logger.LogInfo($"Campaign loot: {string.Join(", ", _loot.Select(kv => $"{kv.Key} {kv.Value.Count}"))}");
                }
                if (__result is IList table && _loot.TryGetValue(__0.ToString(), out var entries))
                    foreach (var (path, weight, min, max) in entries) table.Add(Links.MakeLootEntry(path, weight, min, max));
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not add campaign loot: {ex.GetBaseException()}");
            }
        }

        /// <summary>After the game loads its icon set: every campaign's data\icons\campaign.iconset entries added (named icons for
        /// abilities, status effects, items), keyed lower-case as the game keys its own.</summary>
        internal static void AddCampaignIcons()
        {
            try
            {
                var table = (IDictionary)Links.IconTable.GetValue(null);
                int count = 0;
                foreach (var file in CampaignPlugin.Overlay.Campaigns.Select(c => Path.Combine(c, @"data\icons\campaign.iconset")).Where(File.Exists))
                    foreach (var entry in ((IEnumerable)Links.IconSetEntries.GetValue(CampaignPlugin.Game.Read(file, Links.IconSet)) ?? new object[0]).Cast<object>())
                        if (Links.IconName.GetValue(entry) is string name) { table[name.ToLowerInvariant()] = entry; count++; }
                if (count > 0) CampaignPlugin.Logger.LogInfo($"Added {count} campaign icons");
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not add campaign icons: {ex.GetBaseException()}");
            }
        }

        /// <summary>A status effect's action named Campaign.* (a campaign buff's expiry or removal) runs the campaign script; the
        /// game's own action types are looked up as before.</summary>
        internal static bool RunStatusAction(object __instance, string __0, object __1)
        {
            if (string.IsNullOrEmpty(__0) || !__0.StartsWith(Underrail.Campaign.Core.CampaignScripts.Prefix, StringComparison.Ordinal)) return true;
            CampaignScriptHost.RunStatusAction(__instance, __0, __1);
            return false;
        }

        internal static void RedirectFirstArgument(ref string __0) => __0 = Redirect(__0);

        /// <summary>A campaign's data\Rules\Characters\&lt;name&gt;.char replaces the game's (or adds a new NPC): the loader joins the
        /// folder with the name, so an absolute name without ".char" loads the campaign's file.</summary>
        internal static void RedirectCharacter(ref string __0)
        {
            if (string.IsNullOrEmpty(__0) || Path.IsPathRooted(__0) || CampaignPlugin.Overlay.Campaigns.Count == 0) return;
            var file = CampaignPlugin.Overlay.Find(Path.Combine(@"Rules\Characters", __0 + ".char"));
            if (file == null) return;
            CampaignPlugin.Logger.LogInfo($"Loading character {file}");
            __0 = file.Substring(0, file.Length - ".char".Length);
        }

        /// <summary>A campaign's data\Rules\stores\&lt;name&gt;.store replaces the game's store (or adds a new one): the loader joins the
        /// folder with the name, so an absolute name without ".store" loads the campaign's file.</summary>
        internal static void RedirectStore(ref string __0)
        {
            if (string.IsNullOrEmpty(__0) || Path.IsPathRooted(__0) || CampaignPlugin.Overlay.Campaigns.Count == 0) return;
            var file = CampaignPlugin.Overlay.Find(Path.Combine(@"Rules\stores", __0 + ".store"));
            if (file == null) return;
            CampaignPlugin.Logger.LogInfo($"Loading store {file}");
            __0 = file.Substring(0, file.Length - ".store".Length);
        }

        /// <summary>A campaign's data\Rules\Items\&lt;path&gt;.item replaces the game's item (or adds a new one, Custom\&lt;campaign&gt;\&lt;id&gt;):
        /// the loader combines the folder with the path, so an absolute path without ".item" loads the campaign's file. The game's
        /// cache stays keyed by the library path.</summary>
        internal static void RedirectItem(ref string __0)
        {
            if (string.IsNullOrEmpty(__0) || Path.IsPathRooted(__0) || CampaignPlugin.Overlay.Campaigns.Count == 0) return;
            var file = CampaignPlugin.Overlay.Find(Path.Combine(@"Rules\Items", __0 + ".item"));
            if (file == null) return;
            CampaignPlugin.Logger.LogInfo($"Loading item {file}");
            __0 = file.Substring(0, file.Length - ".item".Length);
        }

        /// <summary>Adds the campaigns' sprite models (data\Meta\Materialization\Locale\**\*.mu) to the model library, keyed as
        /// the game keys its own: the path below that folder, lower case, without extension. (Model complexes, .mux, not yet.)</summary>
        internal static void AddModels(object __instance)
        {
            try
            {
                var game = CampaignPlugin.Game;
                var model = game.Tag("MU");
                var models = (IDictionary)__instance.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                    .Single(f => f.FieldType == typeof(System.Collections.Generic.Dictionary<,>).MakeGenericType(typeof(string), model)).GetValue(__instance);
                int count = 0;
                foreach (var campaign in CampaignPlugin.Overlay.Campaigns)
                {
                    var root = Path.Combine(campaign, @"data\Meta\Materialization\Locale");
                    if (!Directory.Exists(root)) continue;
                    string Key(string file) => Path.ChangeExtension(file.Substring(root.Length).TrimStart('\\').ToLowerInvariant(), null);
                    foreach (var file in Directory.GetFiles(root, "*.mu", SearchOption.AllDirectories))
                    {
                        models[Key(file)] = game.Read(file, model);
                        count++;
                    }
                }
                if (count > 0) CampaignPlugin.Logger.LogInfo($"Added {count} campaign sprite models");
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not add campaign sprite models: {ex}");
            }
        }

        /// <summary>Opens a campaign's data\&lt;asset&gt;.xnb instead of the game's, if there is one.</summary>
        internal static bool OpenCampaignAsset(string assetName, ref Stream __result)
        {
            var file = CampaignPlugin.Overlay.Campaigns.Count == 0 ? null : CampaignPlugin.Overlay.Find(assetName + ".xnb");
            if (file == null)
                return true;
            CampaignPlugin.Logger.LogInfo($"Loading {file}");
            __result = File.OpenRead(file);
            return false;
        }

        internal static void RedirectSecondArgument(ref string __1) => __1 = Redirect(__1);

        private static string Redirect(string path)
        {
            var result = CampaignPlugin.Overlay.Redirect(path);
            if (!ReferenceEquals(result, path))
                CampaignPlugin.Logger.LogInfo($"Loading {result}");
            return result;
        }

        /// <summary>The dialog loader takes a name relative to the Dialogs folder and appends ".udlg". Path.Combine keeps a
        /// rooted second argument as is, so passing the campaign file's full path (without extension) loads it.</summary>
        internal static void RedirectDialog(ref string __0)
        {
            if (string.IsNullOrEmpty(__0))
                return;
            var file = CampaignPlugin.Overlay.Find(Path.Combine("Dialogs", __0 + ".udlg"));
            if (file == null)
                return;
            CampaignPlugin.Logger.LogInfo($"Loading dialog {file}");
            file = Uncompressed(file);
            __0 = file.Substring(0, file.Length - ".udlg".Length);
        }

        /// <summary>The game reads dialogs uncompressed only; the editors saved them gzipped before 2026-10-31 (a 24-byte header,
        /// then the gzipped rest). Such a file is unpacked once into %TEMP%\UnderrailCampaign\dialogs and that copy loaded.</summary>
        private static string Uncompressed(string file)
        {
            try
            {
                var bytes = File.ReadAllBytes(file);
                if (bytes.Length < 26 || bytes[24] != 0x1f || bytes[25] != 0x8b) return file;
                var folder = Path.Combine(Path.GetTempPath(), @"UnderrailCampaign\dialogs");
                Directory.CreateDirectory(folder);
                var copy = Path.Combine(folder, $"{(uint)file.ToLowerInvariant().GetHashCode():x8}_{File.GetLastWriteTimeUtc(file).Ticks:x}.udlg");
                if (!File.Exists(copy))
                    using (var output = File.Create(copy))
                    {
                        output.Write(bytes, 0, 24);
                        using (var gzip = new System.IO.Compression.GZipStream(new MemoryStream(bytes, 24, bytes.Length - 24), System.IO.Compression.CompressionMode.Decompress))
                            gzip.CopyTo(output);
                    }
                CampaignPlugin.Logger.LogInfo($"  (compressed: loading the unpacked copy {copy}; save it again in the dialog editor to fix the file)");
                return copy;
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not unpack dialog {file}: {ex.Message}");
                return file;
            }
        }

        /// <summary>Adds the campaigns' locale definitions (data\Maps\World\*.world) to the game's world map; a definition with
        /// the id of an existing one replaces it.</summary>
        internal static void AddLocales(object __result)
        {
            if (__result == null)
                return;
            try
            {
                var game = CampaignPlugin.Game;
                var localeType = game.Tag("LD1");
                var listField = __result.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    .Single(f => f.FieldType == typeof(System.Collections.Generic.List<>).MakeGenericType(localeType));
                var locales = (IList)listField.GetValue(__result);
                var id = localeType.GetProperty("Id");
                foreach (var file in CampaignPlugin.Overlay.FindAll(@"Maps\World", "*.world"))
                {
                    if (string.Equals(Path.GetFileName(file), "SouthUnderrail.world", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var world = game.Read(file, __result.GetType());
                    foreach (var locale in ((IList)listField.GetValue(world)).Cast<object>().ToList())
                    {
                        var name = (string)id.GetValue(locale, null);
                        var existing = locales.Cast<object>().FirstOrDefault(l => string.Equals((string)id.GetValue(l, null), name, StringComparison.OrdinalIgnoreCase));
                        if (existing != null)
                            locales.Remove(existing);
                        locales.Add(locale);
                        CampaignPlugin.Logger.LogInfo($"Locale {name} from {file}{(existing != null ? " (replaces the game's)" : "")}");
                    }
                }
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not add campaign locales: {ex}");
            }
        }
    }
}
