using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Underrail.Campaign.Core;
using Underrail.Campaign.Runtime;

namespace Underrail.Campaign.Plugin
{
    /// <summary>
    /// Under BepInEx the plugin puts the campaign scripts' names in the game's named-script table itself (under UnderRailWorks its
    /// Scripts API does): before the game's first lookup, as delegates of the game's own type that call ScriptRunner.Run.
    /// </summary>
    internal static class PluginScripts
    {
        private static ScriptLinks _links;
        private static bool _registered;

        public static void Install(ScriptLinks links) => _links = links;

        /// <summary>Before the game's first named-script lookup: let the game fill its table (a lookup of a name it doesn't
        /// have), then add the campaign scripts.</summary>
        internal static void EnsureScripts(MethodBase __originalMethod)
        {
            if (_registered || _links == null) return;
            _registered = true;
            try
            {
                __originalMethod.Invoke(null, new object[] { CampaignScripts.Prefix + "init" });
                var table = (IDictionary)_links.ScriptTable.GetValue(null);
                foreach (var name in CampaignScripts.Registered) table[name] = MakeDelegate(CampaignScripts.Canonical(name));
                CampaignPlugin.Logger.LogInfo($"Campaign scripts: {string.Join(", ", CampaignScripts.All)} (and the old names {string.Join(", ", CampaignScripts.Legacy)})");
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not add the campaign scripts: {ex.GetBaseException()}");
            }
        }

        /// <summary>A delegate of the game's script type: (a, b, args) → ScriptRunner.Run(a, b, args, name).</summary>
        private static Delegate MakeDelegate(string name)
        {
            var invoke = _links.ScriptDelegate.GetMethod("Invoke");
            var ps = invoke.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
            var body = Expression.Call(typeof(ScriptRunner).GetMethod(nameof(ScriptRunner.Run), BindingFlags.Static | BindingFlags.Public),
                Expression.Convert(ps[0], typeof(object)), Expression.Convert(ps[1], typeof(object)), ps[2], Expression.Constant(name));
            return Expression.Lambda(_links.ScriptDelegate, body, ps).Compile();
        }
    }

    /// <summary>The campaign runtime's view of the plugin: BepInEx's log, the Campaigns folder overlay, the game's code.</summary>
    internal sealed class PluginHost : ICampaignHost
    {
        public void Info(string message) => CampaignPlugin.Logger.LogInfo(message);
        public void Warn(string message) => CampaignPlugin.Logger.LogWarning(message);
        public void Error(string message) => CampaignPlugin.Logger.LogError(message);
        public IReadOnlyList<string> Campaigns => CampaignPlugin.Overlay.Campaigns;
        public string GameData => CampaignPlugin.Overlay.DataRoot;
        public string FindData(string relativePath) => CampaignPlugin.Overlay.Find(relativePath);
        public GameTypes Game => CampaignPlugin.Game;
    }
}
