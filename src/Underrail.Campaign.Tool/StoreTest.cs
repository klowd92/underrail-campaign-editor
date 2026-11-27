using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>Stores and merchants: a game store read in words; a new campaign store from it with items added, saved
    /// (gzipped) and read back; an NPC saved as a merchant of it, placed with the merchant aspect; the start-trading action;
    /// the package check of a merchant's missing store.</summary>
    internal static class StoreTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var heidiFile = Path.Combine(StoreDocument.GameFolder(game), "cc_heidi.store");
            var heidi = StoreDocument.Open(game, heidiFile);
            foreach (var s in heidi.Shipments)
                Console.WriteLine($"     shipment '{s.Name}': {s.Items.Count} items ({string.Join(", ", s.Items.Take(4))}...), {s.Random.Count} random{(s.Condition != null ? ", when " + new DialogLogic(game).Describe(s.Condition) : "")}");
            Console.WriteLine($"     takes {string.Join(", ", heidi.Currencies)}; restock {heidi.RestockMinutes} min; buys: {string.Join("; ", heidi.Buys.Take(4))}");
            Check(heidi.Shipments.Count > 0 && heidi.Currencies.Count > 0 && StoreDocument.Names(game, null).Count > 70, $"game store cc_heidi read; {StoreDocument.Names(game, null).Count} game stores");

            var store = StoreDocument.NewFrom(game, heidiFile);
            var stock = store.Shipments.Single();
            stock.Add(@"consumables\medicine\healthhypo", 5);
            stock.Add(@"weapons\glock17", 1);
            stock.Add(@"consumables\medicine\healthhypo", 3);
            var later = store.AddShipment("After the ring");
            later.Condition = new DialogLogic(game).VariableIs("context.qt_ring_found", true);
            later.Add(@"grenades\emp1", 4);
            store.RestockMinutes = 600;
            var file = StoreDocument.CampaignFile(campaign, "marta_store");
            store.Save(file);
            Check(GameRuntime.IsCompressed(file), "saved gzipped (as the game's store loader reads)");
            var back = StoreDocument.Open(game, file);
            var bs = back.Shipments;
            Check(bs.Count == 2 && bs[0].Items.Single(i => i.Path == @"consumables\medicine\healthhypo").Stacks == 8 && bs[0].Items.Any(i => i.Path == @"weapons\glock17")
                && bs[1].Name == "After the ring" && bs[1].Condition != null && back.RestockMinutes == 600 && back.Currencies.SequenceEqual(heidi.Currencies),
                "new store from cc_heidi: two shipments (one waits for a variable), items merge, read back");
            Check(StoreDocument.Names(game, campaign).First() == "marta_store" && StoreDocument.Exists(game, campaign, "marta_store"), "store pickers list the campaign's first");

            var characters = new Characters(game);
            var npc = characters.Read(characters.GameCatalog().First(c => c.Definition == "ezra").File);
            npc.Name = "Marta"; npc.Id = "store_marta";
            characters.Save(campaign, "store_marta", npc, @"campaign\marta", "marta_store");
            Check(characters.StoreOf(campaign, "store_marta") == "marta_store", "NPC saved as a merchant of marta_store");
            var blueprints = new Blueprints(game);
            var item = blueprints.Campaign(campaign).Single(b => b.Template == "ChT");
            var doc = ZoneDocument.New(game, "store_test", 6, 6, blueprints, blueprints.All.First(b => b.Path == @"floor\cavelux"), null);
            var placed = doc.Place(doc.Area(0), blueprints, item, new Vector3(2, 2, 0));
            var getAspect = placed.GetType().GetMethods().Single(m => m.Name == "GetAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            var merchant = GameRuntime.Invoke(getAspect.MakeGenericMethod(game.TypeForTag("MEA1")), placed);
            Check(item.Store == "marta_store" && merchant != null && (string)merchant.Get("MEA1:S") == "marta_store", "placed with the merchant aspect (the game finds it by its type)");

            var logic = new DialogLogic(game);
            var trade = logic.StartTrading();
            Check(logic.Describe(trade) == "start trading (the NPC's store)" && logic.IsEditable(trade), "dialog action: start trading");

            doc.Save(campaign, everything: true);
            File.Delete(file);
            var issues = new CampaignPackage(game, campaign).Check();
            Check(issues.Any(i => i.Severity == Severity.Error && i.Message.Contains("sells from store marta_store")), "package check: a merchant whose store is missing");
        }
    }
}
