using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>New items: a weapon made like a game weapon, its numbers set, an icon from a picture, saved and read back; listed and
    /// made as the game makes items; in a store, an NPC's hands and a give-item job; the package check (a missing item, a missing
    /// icon); the description's "items" and its refusals. Writes icons.png (the game's crowbar icon and the new one) to look at.</summary>
    internal static class ItemTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            Directory.CreateDirectory(campaign);
            campaign = Path.GetFullPath(campaign).TrimEnd('\\');
            var name = CampaignItems.Campaign(campaign);
            Items.UseCampaigns(game, new[] { campaign });

            // The game's crowbar, in words.
            var crowbar = ItemDefinition.FromGame(game, @"weapons\steelcrowbar");
            foreach (var line in crowbar.Describe()) Console.WriteLine("     " + line);
            Check(crowbar.IsWeapon && crowbar.Damage.Count > 0 && crowbar.ActionPoints > 0 && crowbar.WeaponLook == "c", "a game weapon read in words (steel crowbar: club look 'c')");
            var effects = ItemCatalog.HitEffects(game);
            Check(effects.ContainsKey("bleedingWound") && effects.ContainsKey("daze") && effects.Count > 20, $"{effects.Count} on-hit effects on the game's weapons");

            // A baseball bat like it.
            var picture = Path.Combine(campaign, "bat.png");
            using (var bmp = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                using (var pen = new Pen(Color.SaddleBrown, 9)) g.DrawLine(pen, 10, 54, 54, 10);
                using (var pen = new Pen(Color.Black, 5)) g.DrawLine(pen, 6, 58, 16, 48);
                bmp.Save(picture, System.Drawing.Imaging.ImageFormat.Png);
            }
            var bat = CampaignItems.Make(game, campaign, "baseball_bat", @"weapons\steelcrowbar", "Baseball Bat");
            bat.Description = "Ash wood, taped grip.";
            bat.Level = 4; bat.Value = 120; bat.Weight = 2.5;
            bat.Damage = new List<ItemDamage> { new ItemDamage { Min = 18, Max = 32, Type = "Mechanical" } };
            bat.ActionPoints = 18; bat.CritChance = 0.07; bat.CritDamage = 0.6; bat.Strength = 5; bat.Precision = 0.05;
            bat.OnHit = new List<ItemHitEffect> { new ItemHitEffect { Name = "daze", Chance = 0.15 } };
            bat.Icon = CampaignItems.SaveIcon(campaign, "baseball_bat", picture);
            CampaignItems.Save(game, campaign, "baseball_bat", bat);
            var path = CampaignItems.LibraryPath(name, "baseball_bat");
            var back = ItemDefinition.Open(game, CampaignItems.File(campaign, "baseball_bat"));
            foreach (var line in back.Describe()) Console.WriteLine("     " + line);
            Check(back.Name == "Baseball Bat" && back.Code == CampaignItems.Code(name, "baseball_bat") && back.Code != crowbar.Code && back.Level == 4 && back.Value == 120
                && back.Weight == 2.5 && back.Damage.Single().Min == 18 && back.Damage.Single().Max == 32 && back.ActionPoints == 18 && Math.Abs(back.CritChance - 0.07) < 1e-9
                && back.Strength == 5 && back.OnHit.Single().Name == "daze" && back.WeaponLook == "c" && back.Icon == $@"Custom\{name}\baseball_bat.0",
                $"saved and read back: {path} (gzipped: {GameRuntime.IsCompressed(CampaignItems.File(campaign, "baseball_bat"))})");
            Check(GameRuntime.IsCompressed(CampaignItems.File(campaign, "baseball_bat")), "written gzipped, as the game's loader reads items");
            Check(Ids.Collect(back.Definition).Overlaps(Ids.Collect(crowbar.Definition)) == false, "no id shared with the game's crowbar");

            // Icons: the game's (a sheet, 10 per row) and the new one, side by side in icons.png.
            // Every game item's icon: a named icon of the icon set (Weapon.RollingPin) or a sheet's picture (Weapons.80).
            var gameItems = new Items(game).GameItems();
            // Crafted weapons' frames ("pistol.1.frame", "crossbow.2.parts") and bullets ("Ammo.Caliber_9_Std") have icons the game
            // composes in code: no picture of their own.
            bool Composed(string icon) => CampaignItems.IsComposedIcon(icon);
            var missing = gameItems.Select(i => { try { return (i.Path, ItemDefinition.FromGame(game, i.Path).Icon); } catch (Exception) { return (i.Path, (string)null); } })
                .Where(x => x.Item2 != null && x.Item2.Length > 0 && !Composed(x.Item2) && CampaignItems.IconPicture(game, null, x.Item2) == null).ToList();
            Console.WriteLine("     no icon: " + string.Join(", ", missing.Select(x => $"{x.Item1} ({x.Item2})")));
            Check(missing.Count <= 3, $"the game items' icons read: named icons ({CampaignItems.NamedIcons(game).Count}) and sheet pictures; {missing.Count} others not (composed icons left out)");
            var gameIcon = CampaignItems.IconPicture(game, null, crowbar.Icon);
            var newIcon = CampaignItems.IconPicture(game, new[] { campaign }, back.Icon);
            Check(gameIcon != null && newIcon != null && newIcon.Pixels.Count(p => p >> 24 != 0) > 100, $"icons read: the crowbar's {crowbar.Icon}, the bat's {back.Icon}");
            var both = new Core.Rendering.Texture { Width = 2 * CampaignItems.IconSize + 4, Height = CampaignItems.IconSize, Pixels = new uint[(2 * CampaignItems.IconSize + 4) * CampaignItems.IconSize] };
            for (int y = 0; y < CampaignItems.IconSize; y++)
                for (int x = 0; x < CampaignItems.IconSize; x++)
                {
                    both.Pixels[y * both.Width + x] = gameIcon.Pixels[y * CampaignItems.IconSize + x];
                    both.Pixels[y * both.Width + x + CampaignItems.IconSize + 4] = newIcon.Pixels[y * CampaignItems.IconSize + x];
                }
            CampaignAssets.SavePng(both, new Microsoft.Xna.Framework.Rectangle(0, 0, both.Width, both.Height), Path.Combine(campaign, "icons.png"));

            // The catalog and the game's way of making items.
            var items = new Items(game);
            var info = items.Find(path);
            Check(info != null && items.All().First().Campaign != null && items.Find(back.Code) == info && items.Resolve(info.Label) == info, $"listed first, found by path, code and label: {info?.Label}");
            var made = items.Make(path, 1);
            Check((string)made.Prop("Definition").Get("I:N") == "Baseball Bat" && (bool)made.Prop("IsLibraryItem"), "made as the game makes a library item (its definition found through the game's cache)");

            // In a store, an NPC's hands, a give-item job.
            var store = StoreDocument.NewFrom(game, Path.Combine(StoreDocument.GameFolder(game), "cc_heidi.store"));
            store.Shipments[0].Add(path, 2);
            var storeFile = Path.Combine(campaign, @"data\Rules\stores\it_store.store");
            store.Save(storeFile);
            Check(StoreDocument.Open(game, storeFile).Shipments[0].Items.Any(i => i.Path == path && i.Stacks == 1 || i.Path == path), "sold in a store, saved and read back");
            var characters = new Characters(game);
            var npc = characters.Read(characters.GameCatalog().First(c => c.Definition == "ezra").File);
            var gear = new NpcGear(game, npc);
            gear.Add(path, 1);
            var slot = gear.Equip(gear.Carried.Single(i => i.Path == path));
            characters.Save(campaign, "it_npc", npc, null);
            var npcBack = new NpcGear(game, characters.Read(Characters.DefinitionFile(campaign, "it_npc")));
            Check(slot != null && slot.StartsWith("Weapon") && npcBack.Worn.Any(w => w.Path == path && w.Name == "Baseball Bat"), $"in an NPC's hands ({slot}), saved and read back");
            var job = new TriggerLogic(game).GiveItem(path, 1);
            Check(new TriggerLogic(game).Describe(job).Contains("Baseball Bat"), "a give-item job: " + new TriggerLogic(game).Describe(job));

            // The package check: everything present, then a missing icon and an item nobody made.
            var package = new CampaignPackage(game, campaign);
            var issues = package.Check();
            foreach (var i in issues) Console.WriteLine("     " + i);
            Check(!issues.Any(i => i.Severity == Severity.Error), "package check: no errors");
            File.Move(CampaignItems.IconFile(campaign, "baseball_bat"), CampaignItems.IconFile(campaign, "baseball_bat") + ".off");
            var noIcon = package.Check();
            Check(noIcon.Any(i => i.Severity == Severity.Error && i.Message.Contains("icon")), "package check: a missing icon found");
            File.Move(CampaignItems.IconFile(campaign, "baseball_bat") + ".off", CampaignItems.IconFile(campaign, "baseball_bat"));
            File.Move(CampaignItems.File(campaign, "baseball_bat"), CampaignItems.File(campaign, "baseball_bat") + ".off");
            var noItem = package.Check();
            Check(noItem.Count(i => i.Severity == Severity.Error && i.Message.Contains(path)) >= 2, "package check: the store and the NPC naming a missing item found");
            File.Move(CampaignItems.File(campaign, "baseball_bat") + ".off", CampaignItems.File(campaign, "baseball_bat"));

            // Effects: every kind the game's items use is made (a copy of the game's own, without its condition) and described in
            // the game's words; the skill and attribute names the game's effects use are the names the description accepts.
            var kinds = StaticEffects.Kinds(game);
            var used = kinds.Values.Where(k => k.Uses > 0).ToList();
            var broken = used.Where(k =>
            {
                try { var e = StaticEffects.Make(game, k.Tag, null); var words = StaticEffects.Words(e); return words.StartsWith("#Error") || words.StartsWith("("); }
                catch (Exception ex) { Console.WriteLine($"     {k.Tag}: {ex.GetBaseException().Message}"); return true; }
            }).ToList();
            Check(used.Count > 60 && broken.Count == 0, $"{used.Count} effect kinds the game's items use (of {kinds.Count}) made and described{(broken.Count > 0 ? "; broken: " + string.Join(", ", broken) : "")}");
            var logic = new DialogLogic(game);
            var gameNames = used.SelectMany(k => k.Parameters.Where(p => p.Key.EndsWith(":SN") || p.Key.EndsWith(":BAN") || p.Name == "skillName" || p.Name == "baseAbilityName")
                .Select(p => (k, p))).ToList();
            var perception = StaticEffects.Make(game, "MBAFE", new Dictionary<string, object> { ["baseAbilityName"] = "Perception", ["value"] = 2 });
            var guns = StaticEffects.Make(game, "MSFE1", new Dictionary<string, object> { ["skillName"] = "Guns", ["value"] = 10 });
            Check(StaticEffects.Words(perception) == "Perception increased by 2" && StaticEffects.Words(guns) == "Guns increased by 10",
                $"made in words: {StaticEffects.Words(perception)}; {StaticEffects.Words(guns)}");
            var goggles = CampaignItems.Make(game, campaign, "owl_goggles", @"armor\nightvisiongoggles", "Owl Goggles");
            goggles.AddEffect(perception); goggles.AddEffect(guns);
            goggles.Resistances = new List<ItemResistance> { new ItemResistance { Type = "Mechanical", Threshold = 1, Percent = 0.05 } };
            goggles.ArmorPenalty = 0.02;
            CampaignItems.Save(game, campaign, "owl_goggles", goggles);
            var gogglesBack = ItemDefinition.Open(game, CampaignItems.File(campaign, "owl_goggles"));
            foreach (var line in gogglesBack.Describe()) Console.WriteLine("     " + line);
            Check(gogglesBack.Effects.Select(e => e.Words).SequenceEqual(new[] { "Night Vision", "Perception increased by 2", "Guns increased by 10" })
                && gogglesBack.Resistances.Single().Threshold == 1 && Math.Abs(gogglesBack.ArmorPenalty - 0.02) < 1e-9,
                "goggles with night vision kept, +2 Perception, +10 Guns, a resistance and a penalty, saved and read back");
            var vest = ItemDefinition.FromGame(game, @"armor\jkktacticalvest");
            var names = vest.Effects.Where(e => e.Kind.Tag == "MSFE1").Select(e => e.Values["skillName"]).ToList();
            Check(names.Count == 2 && names.All(n => logic.Skills.Contains(n)), $"the game's skill effects name skills the description accepts ({string.Join(", ", names)})");

            // Abilities: the registry rebuilt as the game builds it; a weapon's special attack read; one granted and read back.
            var abilities = ItemAbilities.All(game);
            Check(abilities.Count > 300 && abilities.TryGetValue("Chainsaw", out var chainsaw) && chainsaw.GrantedBy.Contains("Chainsword")
                && abilities.ContainsKey("ThreadBotFlamethrowerAttack"), $"{abilities.Count} abilities; {abilities.Values.Count(a => a.GrantedBy.Count > 0)} granted by game items (Chainsaw by the Chainsword)");
            var flamer2 = CampaignItems.Make(game, campaign, "flamer2", @"weapons\xphw\m60", "Flamer");
            flamer2.AddAbility("threadbotflamethrowerattack");
            flamer2.SpecialAttack = "incendiaryBlob"; flamer2.SpreadAngle = 50;
            CampaignItems.Save(game, campaign, "flamer2", flamer2);
            var flamerBack = ItemDefinition.Open(game, CampaignItems.File(campaign, "flamer2"));
            // A named icon for the ability (the plugin adds the campaign's icon set to the game's).
            CampaignIcons.Add(game, campaign, "ThreadBotFlamethrowerAttack", picture);
            var abilityIcon = CampaignItems.IconPicture(game, new[] { campaign }, "ThreadBotFlamethrowerAttack");
            Check(abilityIcon != null && abilityIcon.Pixels.Count(p => p >> 24 != 0) > 100 && CampaignIcons.Read(game, campaign).ContainsKey("ThreadBotFlamethrowerAttack"),
                "a named icon for the flamethrower ability, in the campaign's icon set and read back as a picture");
            Check(flamerBack.Abilities.Contains("ThreadBotFlamethrowerAttack") && flamerBack.Describe().Any(l => l.Contains("Flamethrower"))
                && flamerBack.SpecialAttack == "incendiaryBlob" && flamerBack.SpreadAngle == 50,
                $"a weapon granting the robots' flamethrower, firing the traps' incendiary blob, spread 50 degrees, saved and read back (attacks: {string.Join(", ", ItemDefinition.WeaponAttacks(game))})");

            // Uses: the game's own (the mushroom wreath runs a named script); a radio that sets a variable and gives an item; a stim
            // (the plugin's buff); a bike key (the plugin's mount: a borrowed look, fuel, effects while riding).
            var wreath = ItemDefinition.FromGame(game, ItemDefinition.UseTemplate).Use;
            Check(wreath != null && wreath.Title == "Untwining" && wreath.Script == "LIJUMW" && wreath.Consumed && wreath.ActionPoints == 10, "the game's use read: the mushroom wreath's Untwining (10 AP, used up, script LIJUMW)");
            var radio = CampaignItems.Make(game, campaign, "radio", @"devices\compass", "Radio");
            var logicJobs = new TriggerLogic(game);
            radio.Use = new ItemUse { Title = "Calling", Description = "Call the outpost.", ActionPoints = 5, Milliseconds = 2000,
                Jobs = { logicJobs.SetVariable("context.it_called", true), logicJobs.GiveItem(@"currency\sgscredits", 10) } };
            CampaignItems.Save(game, campaign, "radio", radio);
            var radioUse = ItemDefinition.Open(game, CampaignItems.File(campaign, "radio")).Use;
            Check(radioUse != null && radioUse.Title == "Calling" && radioUse.Jobs.Count == 2 && radioUse.ActionPoints == 5 && radioUse.Milliseconds == 2000 && radioUse.Script == null,
                "a radio whose use sets a variable and gives credits (two jobs in the game's job list), saved and read back: " + ItemDefinition.Open(game, CampaignItems.File(campaign, "radio")).Describe().Last());

            // The game's heal and faction jobs: a medkit's use, a faction change described.
            var medkit = CampaignItems.Make(game, campaign, "medkit", @"devices\compass", "Field Medkit");
            medkit.Use = new ItemUse { Title = "Patching up", ActionPoints = 10, Consumed = true, Jobs = { logicJobs.Heal(40) } };
            CampaignItems.Save(game, campaign, "medkit", medkit);
            var medkitUse = ItemDefinition.Open(game, CampaignItems.File(campaign, "medkit")).Use;
            var faction = logicJobs.SetFaction("hostile", Guid.NewGuid());
            Check(medkitUse != null && logicJobs.Describe(medkitUse.Jobs.Single()) == "heal 40" && logicJobs.Describe(faction).Contains("faction to hostile"),
                $"the game's jobs: {logicJobs.Describe(medkitUse?.Jobs.Single())}; {logicJobs.Describe(faction)}");

            // The description.
            var json = Path.Combine(campaign, "items.json");
            string Build(string items, string more = "")
            {
                File.WriteAllText(json, "{ \"items\": [" + items + "]" + more + " }");
                var builder = new CampaignBuilder(game, campaign, null, s => Console.WriteLine("     " + s)) { BaseFolder = campaign };
                try { builder.Build(CampaignBuilder.Load(json)); return null; }
                catch (BuildException ex) { return ex.Message; }
            }
            var ok = Build(@"{ ""id"": ""flamer"", ""like"": ""weapons\\xphw\\m60"", ""name"": ""Junk Flamer"", ""icon"": ""bat.png"", ""value"": 900,
                ""damage"": [ { ""min"": 12, ""max"": 20, ""type"": ""Heat"" } ], ""onHit"": [ { ""effect"": ""bleedingWound"", ""chance"": 0.3 } ], ""range"": 6, ""optimalRange"": 4, ""burstShots"": 5 },
                { ""id"": ""goggles2"", ""like"": ""Nightvision Goggles"", ""name"": ""Owl Goggles II"", ""icon"": ""armor\\nightvisiongoggles"", ""weight"": 0.2,
                  ""effects"": [ { ""effect"": ""MBAFE"", ""baseAbilityName"": ""Perception"", ""value"": 2 } ] },
                { ""id"": ""vest2"", ""like"": ""armor\\jkktacticalvest"", ""name"": ""Plain Vest"", ""keepEffects"": false, ""strength"": 4, ""armorPenalty"": 0.1,
                  ""resistances"": [ { ""type"": ""Mechanical"", ""threshold"": 5, ""percent"": 0.15 }, { ""type"": ""Heat"", ""threshold"": 2, ""percent"": 0.1 } ] }",
                @", ""stores"": [ { ""name"": ""it_shop"", ""from"": ""cc_heidi"", ""shipments"": [ { ""name"": ""Stock"", ""items"": [ { ""item"": ""flamer"" }, { ""item"": ""Owl Goggles II"" } ] } ] } ]");
            var flamer = ok == null ? ItemDefinition.Open(game, CampaignItems.File(campaign, "flamer")) : null;
            var uses = Build(@"{ ""id"": ""stim"", ""like"": ""Health Hypo"", ""name"": ""Swift Stim"",
                  ""use"": { ""title"": ""Injecting"", ""ap"": 10, ""consumed"": true, ""buff"": { ""code"": ""swift"", ""name"": ""Swift"", ""minutes"": 10,
                    ""effects"": [ { ""effect"": ""MMSE"", ""amount"": 0.3 }, { ""effect"": ""MBAFE"", ""baseAbilityName"": ""Agility"", ""value"": 2 } ] } } },
                { ""id"": ""fuel"", ""like"": ""Fusion Cell"", ""name"": ""Bike Fuel"", ""loot"": [ { ""category"": ""Tech"", ""weight"": 5, ""levels"": [1, 20] } ] },
                { ""id"": ""bike_key"", ""like"": ""devices\\compass"", ""name"": ""Bike Key"",
                  ""use"": { ""title"": ""Riding"", ""ap"": 0, ""seconds"": 1, ""mount"": { ""code"": ""bike"", ""name"": ""Riding the Junk Bike"", ""look"": ""v_xpbl_aegispatroller_ags"",
                    ""icon"": ""Sprint"", ""fuel"": ""fuel"", ""minutesPerFuel"": 30, ""effects"": [ { ""effect"": ""MMSE"", ""amount"": 0.6 }, { ""effect"": ""MSFE1"", ""skillName"": ""Stealth"", ""value"": -50 } ] } } }");
            var stimUse = uses != null ? null : ItemDefinition.Open(game, CampaignItems.File(campaign, "stim")).Use;
            var keyUse = uses != null ? null : ItemDefinition.Open(game, CampaignItems.File(campaign, "bike_key")).Use;
            Check(stimUse != null && stimUse.Script == CampaignScripts.Buff && (int)stimUse.Parameters[CampaignScripts.Minutes] == 10 && stimUse.Consumed
                && StaticEffects.Words(stimUse.Parameters["effect1"]) == "Agility increased by 2"
                && ItemDefinition.Open(game, CampaignItems.File(campaign, "fuel")).Loot.Single().ToString() == "Tech:5:1:20"
                && keyUse != null && keyUse.Script == CampaignScripts.Mount && (string)keyUse.Parameters[CampaignScripts.Look] == "v_xpbl_aegispatroller_ags"
                && (string)keyUse.Parameters[CampaignScripts.Fuel] == "itemtest_fuel" && (int)keyUse.Parameters[CampaignScripts.MinutesPerFuel] == 30 && keyUse.Parameters.ContainsKey("effect1"),
                "built from a description: a stim (buff: +30% speed, +2 Agility for 10 minutes, used up) and a bike key (mount: a jet ski rider's look, 30 minutes per fuel item, faster, louder)"
                + (uses != null ? $" ({uses})" : ""));
            if (keyUse != null)
            {
                // What the plugin will do with it, as far as it goes without a running game: the buff it makes.
                var links = new ScriptLinks(game.Assembly, game.TypeForTag);
                var rideEffects = keyUse.Parameters.Where(p => p.Key.StartsWith(CampaignScripts.EffectPrefix)).OrderBy(p => p.Key).Select(p => p.Value).ToList();
                var buff = links.MakeBuff("bike", (string)keyUse.Parameters[CampaignScripts.Name], (string)keyUse.Parameters[CampaignScripts.Icon], rideEffects, "", 30);
                var words = ((System.Collections.IEnumerable)links.StaticEffects.GetValue(buff, null)).Cast<object>().Select(StaticEffects.Words).ToList();
                Check(words.SequenceEqual(new[] { "Movement speed increased by 60%", "Stealth decreased by 50" }), "the riding buff the plugin makes from it: " + string.Join("; ", words));
            }
            Check(ok == null && flamer.Damage.Single().Type == "Heat" && flamer.BurstShots == 5 && flamer.Range == 6
                && ItemDefinition.Open(game, CampaignItems.File(campaign, "goggles2")).Icon == ItemDefinition.FromGame(game, @"armor\nightvisiongoggles").Icon
                && ItemDefinition.Open(game, CampaignItems.File(campaign, "goggles2")).Effects.Select(e => e.Words).SequenceEqual(new[] { "Night Vision", "Perception increased by 2" })
                && ItemDefinition.Open(game, CampaignItems.File(campaign, "vest2")) is var v2 && v2.Effects.Count == 0 && v2.ArmorStrength == 4 && v2.Resistances.Count == 2,
                "built from a description: a heat weapon, goggles with the game's icon and +2 Perception, a vest without its effects and with new resistances; sold by id and by name" + (ok != null ? $" ({ok})" : ""));
            foreach (var (spec, where, what) in new[]
            {
                (@"{ ""id"": ""x"", ""like"": ""Nightvision Goggles"", ""name"": ""X"", ""damage"": [1, 2] }", "items[0].damage", "weapon numbers on goggles"),
                (@"{ ""id"": ""x"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"", ""onHit"": [ { ""effect"": ""sparkles"" } ] }", "items[0].onHit[0].effect", "an unknown on-hit effect"),
                (@"{ ""id"": ""x"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"", ""damage"": [ { ""min"": 1, ""max"": 2, ""type"": ""Lava"" } ] }", "items[0].damage[0].type", "an unknown damage type"),
                (@"{ ""id"": ""x"", ""like"": ""no such thing"", ""name"": ""X"" }", "items[0].like", "an unknown item to copy"),
                (@"{ ""id"": ""x"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"", ""critChance"": 5 }", "items[0].critChance", "a chance above 1"),
                (@"{ ""id"": ""x"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"", ""icon"": ""missing.png"" }", "items[0].icon", "a missing picture"),
                (@"{ ""id"": ""bad id"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"" }", "items[0].id", "a bad id"),
                (@"{ ""id"": ""x"", ""like"": ""Nightvision Goggles"", ""name"": ""X"", ""effects"": [ { ""effect"": ""NOPE"" } ] }", "items[0].effects[0].effect", "an unknown effect kind"),
                (@"{ ""id"": ""x"", ""like"": ""Nightvision Goggles"", ""name"": ""X"", ""effects"": [ { ""effect"": ""MSFE1"", ""skillName"": ""Shooting"", ""value"": 5 } ] }", "items[0].effects[0].skillName", "a skill the game doesn't have"),
                (@"{ ""id"": ""x"", ""like"": ""Nightvision Goggles"", ""name"": ""X"", ""effects"": [ { ""effect"": ""MSFE1"", ""bonus"": 5 } ] }", "items[0].effects[0].bonus", "an effect number that doesn't exist"),
                (@"{ ""id"": ""x"", ""like"": ""Health Hypo"", ""name"": ""X"", ""effects"": [ { ""effect"": ""DE1"" } ] }", "items[0].effects", "effects on something not worn or held"),
                (@"{ ""id"": ""x"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"", ""resistances"": [] }", "items[0].resistances", "resistances on a weapon"),
                (@"{ ""id"": ""x"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"", ""abilities"": [ ""FlyLikeABird"" ] }", "items[0].abilities[0]", "an unknown ability"),
                (@"{ ""id"": ""x"", ""like"": ""weapons\\steelcrowbar"", ""name"": ""X"", ""specialAttack"": ""laserShow"" }", "items[0]", "an unknown weapon attack"),
                (@"{ ""id"": ""x"", ""like"": ""devices\\compass"", ""name"": ""X"", ""use"": { ""title"": ""Y"" } }", "items[0].use", "a use that does nothing"),
                (@"{ ""id"": ""x"", ""like"": ""devices\\compass"", ""name"": ""X"", ""loot"": [ { ""category"": ""Treasure"" } ] }", "items[0].loot[0].category", "an unknown loot category"),
                (@"{ ""id"": ""x"", ""like"": ""devices\\compass"", ""name"": ""X"", ""use"": { ""do"": [ { ""setFaction"": ""pirates_of_nowhere"" } ] } }", "items[0].use.do[0].setFaction", "an unknown faction"),
                (@"{ ""id"": ""x"", ""like"": ""devices\\compass"", ""name"": ""X"", ""use"": { ""mount"": { ""code"": ""b"", ""name"": ""B"", ""look"": ""unicorn"" } } }", "items[0].use.mount.look", "a look the game doesn't have"),
                (@"{ ""id"": ""x"", ""like"": ""devices\\compass"", ""name"": ""X"", ""use"": { ""mount"": { ""code"": ""b"", ""name"": ""B"", ""fuel"": ""Fusion Cell"" } } }", "items[0].use.mount.minutesPerFuel", "fuel without minutes"),
                (@"{ ""id"": ""x"", ""like"": ""armor\\jkktacticalvest"", ""name"": ""X"", ""resistances"": [ { ""type"": ""Heat"", ""percent"": 2 } ] }", "items[0].resistances[0].percent", "a resistance above 100%"),
            })
            {
                var error = Build(spec);
                Check(error != null && error.StartsWith(where), $"refused {what}: {error}");
            }
            // Its items use campaign scripts (the stim's buff, the bike's mount): under UnderRailWorks it needs CampaignRuntime.
            Check(CampaignManifest.NeedsRuntime(campaign), "items with campaign scripts: mod.json will require " + CampaignManifest.RuntimeMod);
        }
    }
}
