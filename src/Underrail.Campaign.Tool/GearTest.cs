using System;
using System.IO;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>NPC gear: a game character's carried, worn and random gear read; items added, equipped into the slot they fit,
    /// taken off, removed; the NPC saved and read back with its gear.</summary>
    internal static class GearTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var characters = new Characters(game);
            var npc = characters.Read(characters.GameCatalog().First(c => c.Definition == "ezra").File);
            var gear = new NpcGear(game, npc);
            Console.WriteLine("     carried: " + string.Join(", ", gear.Carried));
            Console.WriteLine("     worn: " + string.Join(", ", gear.Worn.Select(w => $"{w.Slot} {w}")));
            foreach (var r in gear.Random) Console.WriteLine("     random: " + r.Words);
            Check(gear.Carried.Any(i => i.Path == @"consumables\medicine\healthhypo" && i.Stacks == 3) && gear.Random.Count > 0, "Ezra's gear read (carried, worn, random)");

            // Every game character's gear reads (Carnifex's own weapons carry their definition inside: no library path).
            var all = characters.Describe(characters.GameCatalog());   // the prototypes that are characters
            var failed = all.Where(c =>
            {
                try { var g = new NpcGear(game, characters.Read(c)); g.Carried.ToList(); g.Worn.ToList(); g.Random.ToList(); return false; }
                catch (Exception ex) { while (ex.InnerException != null) ex = ex.InnerException; Console.WriteLine($"     {c.Definition}: {ex.Message}"); return true; }
            }).ToList();
            Check(failed.Count == 0, $"every game character's gear reads ({all.Count}, prototypes too; items with their definition inside, as Carnifex's)");
            var carnifex = new NpcGear(game, characters.Read(characters.GameCatalog().First(c => c.Definition == @"arena\carnifex").File));
            Console.WriteLine("     Carnifex: " + string.Join(", ", carnifex.Worn.Select(w => $"{w.Slot} {w}").Concat(carnifex.Carried.Select(i => i.ToString()))));

            gear.Add(@"weapons\glock17", 1);
            gear.Add(@"armor\biohazardsuit", 1);
            gear.Add(@"grenades\emp1", 4);
            gear.Add(@"consumables\medicine\healthhypo", 2);
            Check(gear.Carried.Single(i => i.Path == @"consumables\medicine\healthhypo").Stacks == 5, "added items; stackable ones merge (3 + 2 health hypos)");
            var pistol = gear.Equip(gear.Carried.Single(i => i.Path == @"weapons\glock17"));
            var suit = gear.Equip(gear.Carried.Single(i => i.Path == @"armor\biohazardsuit"));
            var emp = gear.Equip(gear.Carried.Single(i => i.Path == @"grenades\emp1"));
            Console.WriteLine($"     equipped: pistol → {pistol}, suit → {suit}, EMP grenades → {emp}");
            Check(pistol.StartsWith("Weapon") && suit == "Armor" && emp.StartsWith("Quick") && !gear.Carried.Any(i => i.Path == @"weapons\glock17"),
                "equipped into the slots they fit (weapon, armor, quick slot) and out of the bag");
            gear.Unequip(gear.Worn.Single(w => w.Slot == suit));
            gear.Remove(gear.Carried.Single(i => i.Path == @"armor\biohazardsuit"));
            Check(!gear.Worn.Any(w => w.Slot == "Armor") && !gear.Carried.Any(i => i.Path == @"armor\biohazardsuit"), "taken off into the bag, then removed");
            int randoms = gear.Random.Count;
            gear.RemoveRandom(gear.Random[0]);

            npc.Name = "Gear test"; npc.Id = "gear_test";
            characters.Save(campaign, "gear_test", npc, null);
            var back = characters.Read(Characters.DefinitionFile(campaign, "gear_test"));
            var bg = new NpcGear(game, back);
            Console.WriteLine("     read back: carried " + string.Join(", ", bg.Carried) + "; worn " + string.Join(", ", bg.Worn.Select(w => $"{w.Slot} {w}")));
            Check(bg.Worn.Any(w => w.Slot == pistol && w.Path == @"weapons\glock17") && bg.Worn.Any(w => w.Slot == emp && w.Stacks == 4)
                && bg.Carried.Single(i => i.Path == @"consumables\medicine\healthhypo").Stacks == 5 && bg.Random.Count == randoms - 1, "saved and read back with its gear");
        }
    }
}
