using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// The first end-to-end test: a new zone reachable from Core City, with one new NPC and his own dialog.
    /// Output is a mirror of the game's data folder (out\data\...), which the campaign plugin overlays at run time.
    /// Built from the user's own game files, so the output is not shipped with the repository.
    /// </summary>
    internal static class SampleCampaign
    {
        private const string Zone = "ce_hideout";
        private const string Dialog = @"campaign\ce_hollis";
        private const string NpcId = "ce_hollis";

        public static void Build(GameRuntime game, string outDir)
        {
            var zones = new Zones(game);
            var world = new World(game);
            var source = Path.Combine(game.DataDirectory, @"Maps\Locale\Static");
            var target = Path.Combine(outDir, @"data\Maps\Locale\Static");

            // 1. The hideout: Core City's cc7 (one room, Mac the guard, one exit west) under a new name.
            var zone = zones.ReadZone(Path.Combine(source, "cc7.uz"));
            var layer = zones.ReadLayer(Path.Combine(source, "cc7_L1.uzl"));
            Zones.Rename(zone, Zone);
            var area = Zones.Area(zone);
            // cc7's story trigger (building) and its random encounter trigger belong to the original zone.
            int removed = Zones.RemoveTriggers(area, n => n == "building" || n.StartsWith("RandomLocaleEventTrigger"));
            zones.Retarget(Zones.FindTrigger(area, "GoWest"), "cc10", "FromHideout");
            Console.WriteLine($"zone {Zone}: from cc7, removed {removed} triggers, exit GoWest -> cc10/FromHideout");

            // 2. Mac becomes Hollis, with his own dialog.
            var npc = Zones.FindEntity(layer, area, "Mac");
            npc.Set("E2:N", "Hollis");
            var aspects = npc.Prop("Aspects").Items().ToList();
            var creature = aspects.Single(a => Data.TagOf(game, a.GetType()) == "CEA");
            var character = creature.Get("CEA:C").Get("SAP:V");
            character.Set("C1:N", "Hollis");
            character.Set("C1:I", NpcId);
            var talk = aspects.Single(a => Data.TagOf(game, a.GetType()) == "LCAEA");
            talk.Set("LCAEA:DM", Dialog);
            Console.WriteLine($"npc Hollis: character id {NpcId}, dialog {Dialog}");

            var zonePath = Path.Combine(target, Zone + ".uz");
            var layerPath = Path.Combine(target, Zone + "_L1.uzl");
            zones.WriteZone(zonePath, zone);
            zones.WriteLayer(layerPath, layer);

            // New ids for everything copied from cc7, so nothing is shared with the original zone.
            var ids = Ids.NewIds(Ids.Collect(zone, layer));
            int replaced = Ids.RemapFile(zonePath, ids) + Ids.RemapFile(layerPath, ids);
            Console.WriteLine($"ids: {ids.Count} new, {replaced} replaced");
            VerifyIds(game, zonePath, layerPath, ids);

            // 3. The way in: a transition on Core City's square (cc10), and a waypoint to come back to.
            var cityZone = zones.ReadZone(Path.Combine(source, "cc10.uz"));
            var city = Zones.Area(cityZone);
            zones.AddTransition(city, "GoHideout", new Point(12, 11), 3, 2, Zone, "FromWest");
            zones.AddWaypoint(cityZone, city, "FromHideout", new Vector3(13, 14, 0), "South");
            zones.WriteZone(Path.Combine(target, "cc10.uz"), cityZone);
            Console.WriteLine("zone cc10: transition GoHideout at 12,11 (3x2) -> ce_hideout/FromWest, waypoint FromHideout at 13,14");

            // 4. The hideout's locale definition, with cc7's ambience, music and level.
            var cc7 = world.FindOfficialLocale("cc7");
            world.Write(Path.Combine(outDir, @"data\Maps\World\campaign.world"), new[]
            {
                world.NewLocale(Zone, "Hollis's Hideout", (string)cc7.Prop("LocaleType"), (string)cc7.Prop("Music"), (int)cc7.Prop("BaseLevel")),
            });
            Console.WriteLine($"locale {Zone}: type {cc7.Prop("LocaleType")}, music {cc7.Prop("Music")}, level {cc7.Prop("BaseLevel")}");

            // 5. Hollis's dialog.
            var d = new DialogBuilder(game, Dialog, NpcId);
            var menu = d.Npc("");
            var first = d.Npc("::A wiry man looks up from a workbench covered in rock samples.:: Well now. Nobody finds this place by accident. Name's Hollis.")
                .When(d.BoolIs("context.ce_hollis_met", false))
                .Do(d.SetBool("context.ce_hollis_met", true))
                .Then(menu);
            var again = d.Npc("Back again? Mind the samples.").Then(menu);
            d.Start.Then(first, again);
            menu.Answer("What is this place?")
                .Then(d.Npc("Used to be a storeroom. Now it's mine. Quiet, dry, and nobody asks questions.").Then(menu));
            menu.Answer("What are you working on?")
                .Then(d.Npc("Rocks. Well, what's inside them. Some of these carry traces of things nobody ever catalogued.").Then(menu));
            menu.Answer("Goodbye.")
                .Then(d.Npc("Watch your step out there."));
            d.Write(Path.Combine(outDir, @"data\Dialogs", Dialog + ".udlg"));
            Console.WriteLine($"dialog {Dialog}");
        }

        /// <summary>The remapped files must load, and none of the original ids may remain.</summary>
        private static void VerifyIds(GameRuntime game, string zonePath, string layerPath, System.Collections.Generic.IReadOnlyDictionary<Guid, Guid> ids)
        {
            var left = Ids.Collect(game.Read(zonePath, "Z"), game.Read(layerPath, "ZL"));
            int stale = left.Count(ids.ContainsKey);
            if (stale > 0)
                throw new InvalidOperationException($"{stale} original ids are still in the copied zone.");
            Console.WriteLine($"ids: verified ({left.Count} ids in the new zone, none from cc7)");
        }
    }
}
