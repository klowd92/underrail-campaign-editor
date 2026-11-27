using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>The NPC builder's chain: a game character → edited → saved into a campaign → built from its palette item → placed with a dialog.</summary>
    internal static class NpcTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var characters = new Characters(game);
            var catalog = characters.GameCatalog();
            Check(catalog.Count > 300 && catalog.Any(c => c.Definition == "ezra"), $"game definitions: {catalog.Count}");
            var npc = characters.Read(catalog.First(c => c.Definition == "ezra").File);
            Check(npc.Name == "Ezra" && npc.Level == 25 && npc.Attributes.Count == 7 && npc.Skills.Count == 24, $"read Ezra: level {npc.Level}, {npc.Attributes.Count} attributes, {npc.Skills.Count} skills, look {npc.Model}, faction {npc.Faction}");
            Console.WriteLine("     attributes: " + string.Join(", ", npc.Attributes.Select(a => $"{a.Name} {a.Value}")));
            Console.WriteLine("     skills: " + string.Join(", ", npc.Skills.Select(a => $"{a.Name} {a.Value}")));

            npc.Name = "Marta"; npc.Id = "test_marta"; npc.Level = 7; npc.Gender = "Female"; npc.Model = "punk_f1"; npc.Faction = "neutral";
            npc.Attributes.First(a => a.Name == "Strength").Value = 9;
            npc.Skills.First(s => s.Name == "Persuasion").Value = 55;
            characters.Save(campaign, "marta", npc, @"campaign\marta");
            var back = characters.Read(Characters.DefinitionFile(campaign, "marta"));
            Check(back.Name == "Marta" && back.Id == "test_marta" && back.Level == 7 && back.Gender == "Female" && back.Model == "punk_f1"
                && back.Attributes.First(a => a.Name == "Strength").Value == 9 && back.Skills.First(s => s.Name == "Persuasion").Value == 55, "saved and read back");
            Check(characters.DialogOf(campaign, "marta") == @"campaign\marta", "palette item keeps the default dialog");

            var blueprints = new Blueprints(game);
            var item = blueprints.Campaign(campaign).Single(b => b.Template == "ChT");
            Check(item.Dialog == @"campaign\marta" && item.Name == "Marta", $"palette item {item.Path}");
            var doc = ZoneDocument.New(game, "npc_test", 5, 5, blueprints, blueprints.All.First(b => b.Path == @"floor\cavelux"), null);
            var placed = doc.Place(doc.Area(0), blueprints, item, new Vector3(2, 2, 0));
            var built = placed.Prop("Aspects").Items().First(a => Data.TagOf(game, a.GetType()) == "CEA").Get("CEA:C").Get("SAP:V");
            Check((string)built.Prop("Name") == "Marta" && (int)built.Prop("Level") == 7 && (string)built.Prop("Id") == "test_marta", "built from the palette item: the campaign's definition");
            Check(characters.DialogOfEntity(placed) == @"campaign\marta" && doc.IsLayerEntity(doc.Area(0), placed), "placed into the layer with its dialog");
            // The game finds the dialog by the actor aspects' base type (GetAspect<AEA3>); click-to-talk on.
            var getAspect = placed.GetType().GetMethods().Single(m => m.Name == "GetAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            var talk = GameRuntime.Invoke(getAspect.MakeGenericMethod(game.TypeForTag("AEA3")), placed);
            Check(talk != null && game.TypeForTag("LCAEA").IsInstanceOfType(talk) && (bool)talk.Get("LCAEA:ACBQA") && (bool)talk.Get("LCAEA:F"),
                "the game finds the dialog (keyed by its base type), click to talk on");
            var renderer = new ZoneRenderer(game, new SpriteLibrary(game));
            var picture = renderer.Preview(placed);
            Check(picture != null, "preview of the NPC");
            if (picture is var (texture, source))
                CampaignAssets.SavePng(texture, source, Path.Combine(campaign, "marta.png"));

            // The game's unique NPCs are prototypes (complete entities), not definitions: Azif, Six (Rahm-Umbra).
            var described = characters.Describe(catalog);
            int prototypes = described.Count(c => c.IsPrototype);
            Check(prototypes > 100 && described.Any(c => c.Definition == @"prototypes\characters\azif" && c.Name == "Azif"),
                $"prototypes read as characters: {prototypes} of {catalog.Count(c => c.IsPrototype)} (the rest aren't characters); {described.Count} in all");
            var six = described.FirstOrDefault(c => c.Definition.EndsWith("rahmumbra"));
            Console.WriteLine($"     {six?.Title}, level {six?.Level}, faction {six?.Faction}");
            var azif = characters.Read(described.First(c => c.Definition == @"prototypes\characters\azif").File);
            Check(azif.SourceDialog != null && azif.Attributes.Count == 7 && azif.Skills.Count == 24 && new NpcGear(game, azif).Random != null,
                $"Azif: dialog {azif.SourceDialog}, look {azif.Model}, gear {string.Join(", ", new NpcGear(game, azif).Carried)}");
            azif.Name = "Not Azif"; azif.Id = "test_azif";
            characters.Save(campaign, "azif2", azif, azif.SourceDialog);
            var azifItem = new Blueprints(game).Campaign(campaign).Single(b => b.Path.EndsWith("npc_azif2"));
            var azifPlaced = doc.Place(doc.Area(0), blueprints, azifItem, new Vector3(3, 3, 0));
            var azifBuilt = azifPlaced.Prop("Aspects").Items().First(a => Data.TagOf(game, a.GetType()) == "CEA");
            Check((string)azifBuilt.Get("CEA:C").Get("SAP:V").Prop("Name") == "Not Azif" && (string)azifBuilt.Get("CEA:M") == azif.Model
                && characters.DialogOfEntity(azifPlaced) == azif.SourceDialog, "a campaign NPC made from the Azif prototype: saved, built from its palette item, placed with his dialog");
            Check(renderer.Preview(azifPlaced) != null, "preview of it");

            // People who exist only where they stand in a zone (no definition, no prototype): Core City's Heidi, Lenny the Cook.
            var zoneOnly = characters.ZoneCharacters(described);
            var heidi = zoneOnly.FirstOrDefault(c => c.Definition == @"zones\cc10\heidi");
            Check(zoneOnly.Count > 100 && heidi != null && zoneOnly.Any(c => c.Name == "Lenny the Cook") && !zoneOnly.Any(c => described.Any(d => d.Id == c.Id)),
                $"NPCs found only in zones: {zoneOnly.Count}, none with a definition or prototype");
            var heidiNpc = characters.Read(heidi);
            Check(heidiNpc.Name == "Heidi" && heidiNpc.Attributes.Count == 7, $"Heidi read from cc10's layer: level {heidiNpc.Level}, look {heidiNpc.Model}, dialog {heidiNpc.SourceDialog}");

            // Bodies: a character names a body ("rb"), drawn by the game's sprite complex for it ("pl_rb"); the body list is those names.
            var bodies = characters.Models();
            var unknown = described.Select(c => characters.Read(c).Model).Where(m => !string.IsNullOrEmpty(m) && !bodies.Contains(m, StringComparer.OrdinalIgnoreCase)).Distinct().ToList();
            Check(bodies.Contains("rb") && bodies.Contains("scavle3") && unknown.Count == 0,
                $"body list: the game's {bodies.Count} body names; every game character's body is on it{(unknown.Count > 0 ? " (missing: " + string.Join(", ", unknown) + ")" : "")}");
            var carnifex = characters.Read(catalog.First(c => c.Definition == @"arena\carnifex"));
            Check(carnifex.Model == "rb" && renderer.Preview(characters.Build(carnifex, blueprints)) != null, "preview of Carnifex (body rb, drawn by pl_rb)");
            // Not drawn: things with no body (barrels, cameras, destructible walls: characters only so they can be destroyed),
            // and bodies whose sprites the game makes in code or whose textures aren't installed (latcher, the jet-ski pirate, Marcus).
            var undrawn = described.Where(c => { try { return renderer.Preview(characters.Build(characters.Read(c), blueprints)) == null; } catch (Exception) { return true; } })
                .Select(c => (c.Definition, Body: characters.Read(c).Model)).ToList();
            var bodied = undrawn.Where(u => !string.IsNullOrEmpty(u.Body)).Select(u => $"{u.Definition} ({u.Body})").ToList();
            Check(bodied.Count <= 3, $"game characters with a preview: {described.Count - undrawn.Count} of {described.Count}; {undrawn.Count - bodied.Count} have no body; not drawn: {string.Join(", ", bodied)}");
        }
    }
}
