using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Runtime
{
    /// <summary>
    /// The campaign runtime's patches on the game, shared by both loaders: status effects' actions named Campaign.* (a ride's
    /// expiry and removal), the campaigns' icons (data\icons\campaign.iconset) in the game's icon set, campaign items in random
    /// loot (their "CampaignLoot" property), and weapon-bound abilities. Each patch target is found by signature (ScriptLinks).
    /// </summary>
    public static class CampaignRuntime
    {
        private static ScriptLinks _links;
        private static ICampaignHost Host;

        /// <summary>Patches the game; each patch is logged ("Patched ...") or its failure, and the rest go on.</summary>
        public static void Install(ScriptLinks links, Harmony harmony, ICampaignHost host)
        {
            _links = links; Host = host;
            ScriptRunner.Install(links, host);
            Patch(harmony, "status effect actions", () => links.StatusActions, prefix: nameof(RunStatusAction));
            WeaponAbilities.Install(links, harmony, host);
            Patch(harmony, "icon set", () => links.IconSetLoad, postfix: nameof(AddCampaignIcons));
            Patch(harmony, "loot tables", () => links.LootTable, postfix: nameof(AddCampaignLoot));
        }

        private static void Patch(Harmony harmony, string what, Func<MethodBase> find, string prefix = null, string postfix = null)
        {
            try
            {
                var target = find();
                harmony.Patch(target,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(CampaignRuntime).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(CampaignRuntime).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic)));
                Host.Info($"Patched {what}: {target.DeclaringType.Name}.{target.Name}");
            }
            catch (Exception ex) { Host.Error($"Could not patch {what}: {ex.GetBaseException().Message}"); }
        }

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
                    foreach (var campaign in Host.Campaigns)
                    {
                        var folder = Path.Combine(campaign, @"data\Rules\Items");
                        if (!Directory.Exists(folder)) continue;
                        foreach (var file in Directory.GetFiles(folder, "*.item", SearchOption.AllDirectories))
                        {
                            var definition = Host.Game.Read(file, Host.Game.Tag("I"));
                            var props = _links.ItemProperties.GetValue(definition);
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
                    if (_loot.Count > 0) Host.Info($"Campaign loot: {string.Join(", ", _loot.Select(kv => $"{kv.Key} {kv.Value.Count}"))}");
                }
                if (__result is IList table && _loot.TryGetValue(__0.ToString(), out var entries))
                    foreach (var (path, weight, min, max) in entries) table.Add(_links.MakeLootEntry(path, weight, min, max));
            }
            catch (Exception ex)
            {
                Host.Error($"Could not add campaign loot: {ex.GetBaseException()}");
            }
        }

        /// <summary>After the game loads its icon set: every campaign's data\icons\campaign.iconset entries added (named icons for
        /// abilities, status effects, items), keyed lower-case as the game keys its own.</summary>
        internal static void AddCampaignIcons()
        {
            try
            {
                var table = (IDictionary)_links.IconTable.GetValue(null);
                int count = 0;
                foreach (var file in Host.Campaigns.Select(c => Path.Combine(c, @"data\icons\campaign.iconset")).Where(File.Exists))
                    foreach (var entry in ((IEnumerable)_links.IconSetEntries.GetValue(Host.Game.Read(file, _links.IconSet)) ?? new object[0]).Cast<object>())
                        if (_links.IconName.GetValue(entry) is string name) { table[name.ToLowerInvariant()] = entry; count++; }
                if (count > 0) Host.Info($"Added {count} campaign icons");
            }
            catch (Exception ex)
            {
                Host.Error($"Could not add campaign icons: {ex.GetBaseException()}");
            }
        }

        /// <summary>A status effect's action named Campaign.* (a campaign buff's expiry or removal) runs the campaign script; the
        /// game's own action types are looked up as before.</summary>
        internal static bool RunStatusAction(object __instance, string __0, object __1)
        {
            if (string.IsNullOrEmpty(__0) || !__0.StartsWith(CampaignScripts.Prefix, StringComparison.Ordinal)) return true;
            ScriptRunner.RunStatusAction(__instance, __0, __1);
            return false;
        }

    }
}
