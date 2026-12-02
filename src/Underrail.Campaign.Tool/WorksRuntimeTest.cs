using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// The CampaignRuntime mod (src/Underrail.Campaign.Works) on UnderRailWorks, without the game running: Works' real build
    /// (UnderRailWorks.dll, FNA.dll) and the mod loaded over the game's own code, the mod's Load as Works runs it, then the
    /// campaign scripts run by the game's own named-script runner on an NPC placed in a scratch zone: Campaign.Buff on, off
    /// (toggle), RemoveBuff, Mount (the ride buff with the campaign's expiry and removal actions) and dismounting.
    /// ctool works-test &lt;folder with UnderRailWorks.dll and FNA.dll&gt; &lt;CampaignRuntime.dll&gt;
    /// Not covered: anything that needs the game running (a borrowed look's sprites, fuel, weapon abilities in combat).
    /// </summary>
    internal static class WorksRuntimeTest
    {
        private const BindingFlags A = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        public static void Run(GameRuntime game, string worksDir, string modDll)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            worksDir = Path.GetFullPath(worksDir); modDll = Path.GetFullPath(modDll);
            // Works' build references FNA (here from its folder) and the game ("underrail": the copy GameRuntime loaded).
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var name = new AssemblyName(e.Name).Name;
                if (name == "0Harmony") return typeof(HarmonyLib.Harmony).Assembly;     // ours (.NET Framework), not Works' .NET 10 build
                var file = Path.Combine(worksDir, name + ".dll");
                return File.Exists(file) ? Assembly.LoadFrom(file) : null;
            };
            var works = Assembly.LoadFrom(Path.Combine(worksDir, "UnderRailWorks.dll"));
            var harmony = new HarmonyLib.Harmony("ctool.works-test");
            // Works' log uses .NET 10 string overloads .NET Framework lacks (Split(char, options), TrimEnd(char)), and Harmony can't
            // copy a body that calls them: every one-line log method (Log.Write / Always / Warn / Debug..., a mod's ModLog) is
            // diverted here instead, before it reaches the line writer.
            foreach (var type in new[] { works.GetType("UnderRailWorks.Internal.Log", true), works.GetType("UnderRailWorks.ModLog", true) })
                foreach (var m in type.GetMethods(A).Where(m => m.DeclaringType == type && m.ReturnType == typeof(void) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string)))
                {
                    try { harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(WorksRuntimeTest).GetMethod(nameof(LogLine), A))); }
                    catch (Exception ex) { Console.WriteLine($"     (log {type.Name}.{m.Name} not diverted: {ex.GetBaseException().Message})"); }
                }
            works.GetType("UnderRailWorks.Internal.ScriptTable", true).GetMethod("Install", A).Invoke(null, new object[] { harmony });

            // The mod as Works loads it: its ModInfo (id) and ModLog, then Load.
            var mod = Activator.CreateInstance(Assembly.LoadFrom(modDll).GetType("Underrail.Campaign.Works.CampaignRuntimeMod", true));
            var info = Activator.CreateInstance(works.GetType("UnderRailWorks.ModInfo", true), true);
            info.GetType().GetProperty("Id").SetValue(info, "CampaignRuntime");
            var worksMod = works.GetType("UnderRailWorks.WorksMod", true);
            worksMod.GetProperty("Info").SetValue(mod, info);
            var logCtor = works.GetType("UnderRailWorks.ModLog", true).GetConstructors(A).First();
            worksMod.GetProperty("Log").SetValue(mod, logCtor.Invoke(logCtor.GetParameters().Select(p => p.ParameterType == typeof(string) ? (object)"CampaignRuntime" : null).ToArray()));
            try { worksMod.GetMethod("Load").Invoke(mod, null); Check(true, "CampaignRuntime's Load ran on the game's code (links found, patches installed)"); }
            catch (Exception ex) { Check(false, "CampaignRuntime's Load: " + ex.GetBaseException()); return; }

            var links = new ScriptLinks(game.Assembly, game.TypeForTag);
            var lookup = links.ScriptLookup;
            Check(CampaignScripts.All.All(n => lookup.Invoke(null, new object[] { n }) != null), "the game's own lookup finds every campaign script: " + string.Join(", ", CampaignScripts.All));
            Check(CampaignScripts.Legacy.All(n => lookup.Invoke(null, new object[] { n }) != null), "and the old names campaigns made before Dec 2026 use: " + string.Join(", ", CampaignScripts.Legacy));
            var scripts = works.GetType("UnderRailWorks.Scripts", true);
            Check((string)scripts.GetMethod("AddedBy").Invoke(null, new object[] { CampaignScripts.Buff }) == "CampaignRuntime", "UnderRailWorks lists them as CampaignRuntime's");

            // A real character: an NPC from the game's palette in a scratch zone.
            var blueprints = new Blueprints(game);
            var doc = ZoneDocument.New(game, "works_test", 5, 5, blueprints, blueprints.All.First(b => b.Template == "TrT"), null);
            var npc = doc.Place(doc.Area(0), blueprints, blueprints.All.First(b => b.Template == "ChT" && b.Path.EndsWith("ezra", StringComparison.OrdinalIgnoreCase)), new Microsoft.Xna.Framework.Vector3(2, 2, 0));
            var character = links.CharacterOf(links.CreatureOf(npc));
            Check(character != null, "an NPC (Ezra) in a scratch zone");

            // The game's runner: (name, initiator, target, arguments), as an item's use or a script job.
            var runner = lookup.DeclaringType.GetMethods(A).Single(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 4 && m.GetParameters()[0].ParameterType == typeof(string));
            void Run(string script, Dictionary<string, object> args)
            {
                try { runner.Invoke(null, new object[] { script, null, npc, args }); }
                catch (Exception ex) { Console.WriteLine("     " + script + ": " + ex.GetBaseException().Message); }
            }
            var buff = new Dictionary<string, object> { [CampaignScripts.Code] = "works_test", [CampaignScripts.Name] = "Test buff", [CampaignScripts.Minutes] = 5, [CampaignScripts.Toggle] = true };
            Run(CampaignScripts.Buff, buff);
            var on = links.Buffs(character, "works_test");
            Check(on.Count == 1 && (string)links.CodeField.GetValue(on[0]) == CampaignScripts.BuffCode("works_test"), CampaignScripts.Buff + ": the NPC has the buff");
            Run(CampaignScripts.Buff, buff);
            Check(links.Buffs(character, "works_test").Count == 0, CampaignScripts.Buff + " again (toggle): off");
            Run(CampaignScripts.Buff, buff);
            Run(CampaignScripts.RemoveBuff, new Dictionary<string, object> { [CampaignScripts.Code] = "works_test" });
            Check(links.Buffs(character, "works_test").Count == 0, CampaignScripts.RemoveBuff + ": off");
            Run(CampaignScripts.LegacyPrefix + "Buff", buff);
            Check(links.Buffs(character, "works_test").Count == 1, "the old name " + CampaignScripts.LegacyPrefix + "Buff runs the same script (on)");
            Run(CampaignScripts.LegacyPrefix + "RemoveBuff", new Dictionary<string, object> { [CampaignScripts.Code] = "works_test" });
            Check(links.Buffs(character, "works_test").Count == 0, "the old name " + CampaignScripts.LegacyPrefix + "RemoveBuff takes it off");

            var ride = new Dictionary<string, object> { [CampaignScripts.Code] = "works_bike", [CampaignScripts.Name] = "Riding", [CampaignScripts.Look] = "" };
            Run(CampaignScripts.Mount, ride);
            var riding = links.Buffs(character, "works_bike");
            Check(riding.Count == 1 && (string)links.StatusEffect.GetProperty("ExpiredAction").GetValue(riding[0], null) == CampaignScripts.MountExpired
                && (string)links.StatusEffect.GetProperty("RemovedAction").GetValue(riding[0], null) == CampaignScripts.MountRemoved,
                CampaignScripts.Mount + ": riding; the ride's expiry and removal are the campaign's actions");
            Run(CampaignScripts.Mount, ride);
            Check(links.Buffs(character, "works_bike").Count == 0, CampaignScripts.Mount + " again: dismounted");
        }

        private static bool LogLine(MethodBase __originalMethod, string __0) { Console.WriteLine($"     works {__originalMethod.Name}: {__0}"); return false; }
    }
}
