using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnderRailWorks;
using Underrail.Campaign.Core;
using Underrail.Campaign.Runtime;

namespace Underrail.Campaign.Works
{
    /// <summary>
    /// The campaign runtime as an UnderRailWorks mod: what campaigns made with the campaign editor need beyond plain data, which
    /// Works loads by itself (zones, NPCs, dialogs, stores, items, quests in content\quests.json, zones on the world map).
    /// - The campaign scripts (Campaign.Buff, RemoveBuff, Mount...) as named scripts through Works' Scripts API: items' uses,
    ///   script jobs in dialogs and triggers, status effects' jobs run them.
    /// - Status effects' actions named Campaign.* (a ride's expiry and removal), weapon-bound abilities, the campaigns' icons
    ///   (data\icons\campaign.iconset) and campaign items in random loot: Harmony patches, the same code the BepInEx plugin
    ///   runs (src/Underrail.Campaign.Runtime), each target found by serialization tag and signature, never by scrambled name.
    /// Campaigns are the loaded mods with a data folder, in Works' load order (the last wins, as for Works' data overlay).
    /// Needs an UnderRailWorks with Scripts, ScriptCall and Character.GameObject (its main since December 2026): an older one
    /// refuses to load this mod and names the missing member on its Mods screen (Works checks every member a mod uses).
    /// </summary>
    public sealed class CampaignRuntimeMod : WorksMod
    {
        private Harmony _harmony;

        public override void Load()
        {
            var game = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(IsGame);
            if (game == null) { Log.Error("the game's code isn't loaded: campaign scripts are off"); return; }
            var types = new GameTypes(game);
            var host = new WorksHost(Log, types);
            ScriptLinks links;
            try { links = new ScriptLinks(game, types.Tag); }
            catch (Exception ex) { Log.Error("can't find what the campaign scripts need in this game version: " + ex.GetBaseException().Message); return; }
            _harmony = new Harmony("CampaignRuntime");
            CampaignRuntime.Install(links, _harmony, host);
            // The current names and the old ones (Campaign.Buff...) of campaigns made before Dec 2026, each run as its current name.
            foreach (var name in CampaignScripts.Registered)
            {
                var n = CampaignScripts.Canonical(name);
                Scripts.Add(this, name, call => ScriptRunner.Run(call.Initiator?.GameObject, call.Target?.GameObject,
                    call.Args as Dictionary<string, object> ?? new Dictionary<string, object>(call.Args), n));
            }
            // The campaigns themselves are read later, on first use (Works lists the mods' data folders after every mod's Load).
            Log.Info("campaign scripts: " + string.Join(", ", CampaignScripts.All) + " (and the old names " + string.Join(", ", CampaignScripts.Legacy) + ")");
        }

        // The game's assembly: the one with its serializer (a real name: DeserializeFromBinaryFileCompressed).
        private static bool IsGame(Assembly a)
        {
            if (a.IsDynamic) return false;
            try { return a.GetTypes().Any(t => t.GetMethod("DeserializeFromBinaryFileCompressed") != null); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Any(t => t != null && t.GetMethod("DeserializeFromBinaryFileCompressed") != null); }
            catch (Exception) { return false; }
        }
    }

    /// <summary>The campaign runtime's view of UnderRailWorks: the mod's log, the mods' data folders, the game's code.</summary>
    internal sealed class WorksHost : ICampaignHost
    {
        private readonly ModLog _log;
        public WorksHost(ModLog log, GameTypes game) { _log = log; Game = game; }
        public void Info(string message) => _log.Info(message);
        public void Warn(string message) => _log.Warn(message);
        public void Error(string message) => _log.Error(message);
        /// <summary>Each loaded mod with a data folder (its folder, the data folder's parent), in load order.</summary>
        public IReadOnlyList<string> Campaigns => DataOverlay.Folders.Select(f => Path.GetDirectoryName(f.Value.TrimEnd('\\', '/'))).ToList();
        public string GameData => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        /// <summary>The last mod in the load order with the file wins, as in Works' data overlay.</summary>
        public string FindData(string relativePath)
            => DataOverlay.Folders.Reverse().Select(f => Path.Combine(f.Value, relativePath)).FirstOrDefault(File.Exists);
        public GameTypes Game { get; }
    }
}
