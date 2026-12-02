using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Everything the tools take from the game's code, checked in one go: after a game update (new obfuscated names) this says
    /// which link broke and where its lookup lives. The tools never use obfuscated names: they find types by serialization tag
    /// (stable: saves depend on them), members by serialization key or by real names that survived obfuscation, and methods
    /// by signature. The plugin checks its own patches at start-up (BepInEx\LogOutput.log, "Patched ..." / "Could not patch").
    /// </summary>
    public static class GameBindings
    {
        public sealed class Result
        {
            public string Link, Where, Error;
            public bool Ok => Error == null;
        }

        public static List<Result> Check(GameRuntime game)
        {
            var results = new List<Result>();
            void Try(string link, string where, Action check)
            {
                try { check(); results.Add(new Result { Link = link, Where = where }); }
                catch (Exception ex)
                {
                    while (ex is System.Reflection.TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
                    results.Add(new Result { Link = link, Where = where, Error = $"{ex.GetType().Name}: {ex.Message}" });
                }
            }

            Try("serialization tags", "GameRuntime.TypeForTag", () =>
            {
                var missing = new[] { "Z", "ZL", "A6", "E4", "T1", "S", "W", "T", "ZTT", "LR", "EB", "MU", "MUX", "WM", "LD1", "DM", "WEA", "CEA", "LCAEA", "AEA3", "MEA1", "S1", "MS1", "SBA", "ZTA", "ZTJ", "CD", "C1", "CS" }
                    .Where(t => { try { game.TypeForTag(t); return false; } catch (Exception) { return true; } }).ToList();
                if (missing.Count > 0) throw new InvalidOperationException("no type tagged " + string.Join(", ", missing));
            });
            Try("map editor inspector and doors/containers: composites, guarded areas, random events, owners, locks, contents, random loot, patrols, hatches", "serialization keys (PlacedObject, GuardedArea, NpcBehaviour, Hatch)", () =>
            {
                foreach (var (tag, keys) in new[]
                {
                    ("CEA4", new[] { "CEA4:C" }), ("GTR", new[] { "GTR:R", "GTR:C", "GTR:G", "GTR:T", "GTR:E", "GTR:D", "GTR:P" }), ("RLET", new[] { "RLET:C" }),
                    ("PEA", new[] { "PEA:O", "PEA:OF", "PEA:P", "PEA:PF", "PEA:PBM", "PEA:SPE" }), ("DEA", new[] { "OCUEA:OS", "OCUEA:CS", "OCUEA:OOJ", "OCUEA:OCJ" }),
                    ("CEA3", new[] { "OCUEA:OS", "OCUEA:CS", "CEA3:IC", "CEA3:CPM" }), ("GICEA", new[] { "GICEA:OS" }), ("IOS", new[] { "IOS:O" }),
                    ("LEA", new[] { "LEA:L", "LEA:LT", "LEA:L1", "LEA:RLS", "LEA:KC", "LEA:CK", "LEA:R", "LEA:OUJ" }), ("IEA", new[] { "IEA:C", "IEA:B" }), ("TDEA", new[] { "TDEA:O", "TDEA:D", "TDEA:L", "UEA:AD", "UEA:FO" }), ("FOSEA", new[] { "SEA:M" }),
                    ("IO", new[] { "IO:G", "IO:C", "IO:A" }), ("UEA", new[] { "UEA:OUJ", "UEA:AD" }), ("IRG", new[] { "IRG:IR", "IGB:ML", "IGB:ML1" }), ("PC", new[] { "PC:P" }), ("P", new[] { "P:N", "P:V" }),
                })
                    foreach (var key in keys) Data.Field(game.TypeForTag(tag), key);
            });
            var zonePath = Path.Combine(game.DataDirectory, @"Maps\Locale\Static\cc7.uz");
            object zone = null;
            Try("usable objects' cursor", "the usable aspect's (UEA) one getter and one setter of the enum tagged eI (PlacedObject.Cursor)", () =>
            {
                var e = game.TypeForTag("eI");
                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var methods = game.TypeForTag("UEA").GetMethods(all);
                methods.Single(m => m.ReturnType == e && m.GetParameters().Length == 0);
                methods.Single(m => m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { e }));
            });
            Try("reading and writing data files", "GameRuntime.Read/Write (serializer: DeserializeFromBinaryFileCompressed)", () =>
            {
                zone = game.Read(zonePath, "Z");
                var temp = Path.Combine(Path.GetTempPath(), "underrail-bindings.uz");
                game.Write(temp, "Z", zone, compressed: true);
                game.Read(temp, "Z");
                File.Delete(temp);
            });
            Try("zone model (Areas, Triggers, Waypoints, Entities, Location, Size)", "Zones, Data.Prop: real property names", () =>
            {
                var area = Zones.Area(zone);
                area.Prop("Triggers").Items().ToList();
                zone.Prop("Waypoints").Items().ToList();
                foreach (var e in area.Prop("Entities").Items().Take(50)) { e.Prop("Location"); e.Prop("Size"); e.Prop("Aspects"); }
            });
            Try("entity add/remove and tile registration", "Entities constructor: signatures", () => new Entities(game));
            Blueprints blueprints = null;
            Try("palette: templates and the create method", "Blueprints constructor: [one-string attribute] templates, (blueprint, Guid?, bool) method", () =>
            {
                blueprints = new Blueprints(game);
                blueprints.Create(blueprints.All.First(b => b.Path == @"objects\natural\classicrock"));
            });
            Try("new zones: area, tiles, waypoints, layer split", "Zones.NewZone, AddWaypoint: signatures", () =>
                ZoneDocument.New(game, "bindings", 3, 3, blueprints, blueprints.All.First(b => b.Template == "TrT"), null));
            Try("walls joining", "Entities.ConnectWalls: wall aspect's public void(bool)", () =>
            {
                var doc = ZoneDocument.New(game, "bindings", 3, 3, blueprints, null, null);
                var wall = doc.Place(doc.Area(0), blueprints, blueprints.All.First(b => b.Template == "WlT"), new Vector3(1, 1, 0));
                doc.ConnectWalls(doc.Area(0), new[] { wall });
            });
            Try("locale registry", "World: List<LD1> field of WM", () => new World(game).ReadOfficialLocales());
            Try("dialogs", "DialogBuilder: dialog element types and fields", () => new DialogBuilder(game, @"bindings\test", "npc").Build());
            Try("characters: definitions, attributes, skills, dialog aspect", "Characters, Npc: real names (Id, Name, Level, Gender, Skills...), SetAspect<T>", () =>
            {
                var characters = new Characters(game);
                var npc = characters.Read(characters.GameCatalog().First(c => c.Definition == "ezra").File);
                if (npc.Name == null || npc.Attributes.Count != 7 || npc.Skills.Count < 20) throw new InvalidOperationException("unexpected character layout");
                var doc = ZoneDocument.New(game, "bindings", 3, 3, blueprints, null, null);
                var creature = doc.Place(doc.Area(0), blueprints, blueprints.All.First(b => b.Template == "ChT" && b.Path.EndsWith("ezra", StringComparison.OrdinalIgnoreCase)
                    || b.Template == "ChT"), new Vector3(1, 1, 0));
                characters.SetDialog(creature, @"bindings\test");
            });
            Try("characters from prototypes and zones; gear of every kind", "Characters.FromEntity / ZoneCharacters, NpcGear.Wrap: serialization keys (CD, LE2, IEA, TEA, GICEA, LIDP, IIDP)", () =>
            {
                foreach (var (tag, keys) in new[]
                {
                    ("CD", new[] { "CD:E", "CD:C", "CD:I", "CD:T", "CD:DL" }), ("GICEA", new[] { "GICEA:OS" }), ("LCAEA", new[] { "LCAEA:DM" }), ("ZL", new[] { "ZL:AL" }),
                })
                    foreach (var key in keys) Data.Field(game.TypeForTag(tag), key);
                foreach (var tag in new[] { "LE2", "IEA", "TEA", "IIDP", "LIDP" }) game.TypeForTag(tag);
                // Every game character and its gear reads: a changed layout shows here rather than in the NPC builder.
                var characters = new Characters(game);
                var catalog = characters.GameCatalog();
                var described = characters.Describe(catalog);
                if (described.Count(c => !c.IsPrototype) != catalog.Count(c => !c.IsPrototype)) throw new InvalidOperationException($"{catalog.Count(c => !c.IsPrototype) - described.Count(c => !c.IsPrototype)} character definitions don't read");
                if (described.Count(c => c.IsPrototype) < 200 || !described.Any(c => c.Name == "Azif")) throw new InvalidOperationException("prototypes don't read as characters (Azif)");
                foreach (var c in described.Where(c => c.Definition.Contains("arena"))) { var g = new NpcGear(game, characters.Read(c)); g.Carried.ToList(); g.Worn.ToList(); }
            });
            Try("quests: quest type, lookup and list; journal texts (the plugin's quest patches)", "Plugin.cs quest lookup / knowledge loader: real names, signatures", () =>
            {
                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var types = game.Assembly.GetTypes();
                var quest = types.Single(t => new[] { "Name", "Group", "DisplayText", "ClassicExperience", "OddityExperience" }.All(p => t.GetProperty(p) != null));
                if (quest.GetConstructor(new[] { typeof(string), typeof(string), typeof(int), typeof(int), typeof(string) }) == null) throw new MissingMethodException("quest constructor (group, name, xp, xp, text)");
                var lookup = types.SelectMany(t => t.GetMethods(all)).Single(m => m.ReturnType == quest && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string) }));
                lookup.DeclaringType.GetFields(all).Single(f => f.FieldType == typeof(Dictionary<,>).MakeGenericType(typeof(string), quest));
                var knowledge = game.TypeForTag("KI");
                types.SelectMany(t => t.GetMethods(all)).Single(m => m.ReturnType == knowledge && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string) })
                    && m.DeclaringType.GetMethods(all).Any(o => o.ReturnType == knowledge && o.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string), typeof(string) })));
                if (CampaignQuests.GameQuests(game).Count < 100) throw new InvalidOperationException("data\\Knowledge\\quests.k: few quests");
            });
            Try("items: catalog, the item factory, give-items job", "Items (real names Id, Stacks...; static (string) factory), TriggerLogic.GiveItem", () =>
            {
                var items = new Items(game);
                if (items.All().Count < 1000) throw new InvalidOperationException("few items in data\\Rules\\Items");
                new TriggerLogic(game).GiveItem(@"currency\sgscredits", 2);
            });
            Try("new items: item fields, weapon numbers, damage and on-hit types, the item loader (the plugin's patch), the definition cache, making a campaign item", "ItemDefinition, CampaignItems, Items.Make, Plugin.cs item loader", () =>
            {
                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var library = game.Assembly.GetTypes().Single(t => t.GetMethod("GetItemDefinition", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public) != null);
                library.GetMethods(all).Single(m => m.IsPublic && m.ReturnType == game.TypeForTag("I") && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string), typeof(bool) }));
                var folder = Path.Combine(Path.GetTempPath(), "underrail-bindings-items", "Bindings");
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                try
                {
                    var item = CampaignItems.Make(game, folder, "bat", @"weapons\steelcrowbar", "Bindings Bat");
                    item.Damage = new List<ItemDamage> { new ItemDamage { Min = 10, Max = 20, Type = "Mechanical" } };
                    item.OnHit = new List<ItemHitEffect> { new ItemHitEffect { Name = "daze", Chance = 0.1 } };
                    item.ActionPoints = 20; item.CritChance = 0.1; item.Range = 1; item.Weight = 2; item.Value = 50; item.Level = 3;
                    item.ImpactSpeed = ItemDefinition.ImpactSpeeds(game)[0];
                    item.Describe();
                    CampaignItems.Save(game, folder, "bat", item);
                    var back = ItemDefinition.Open(game, CampaignItems.File(folder, "bat"));
                    if (back.Damage.Single().Max != 20 || back.OnHit.Single().Name != "daze" || back.ActionPoints != 20) throw new InvalidOperationException("item numbers don't read back");
                    var made = new Items(game).Make(CampaignItems.LibraryPath("Bindings", "bat"), 1);
                    if ((string)made.Prop("Definition").Get("I:N") != "Bindings Bat") throw new InvalidOperationException("a campaign item made by the tools doesn't find its definition");
                }
                finally
                {
                    CampaignItems.Delete(game, folder, "bat");
                    Directory.Delete(Path.GetDirectoryName(folder), true);
                }
            });
            Try("item effects, armor, abilities, weapon attacks: effect kinds and their words (ToString), resistances, the ability registry, the weapon attack table", "StaticEffects, ItemAbilities, ItemDefinition.WeaponAttacks / Resistances", () =>
            {
                var kinds = StaticEffects.Kinds(game);
                if (kinds.Values.Count(k => k.Uses > 0) < 60) throw new InvalidOperationException("few effect kinds on the game's items");
                var words = StaticEffects.Words(StaticEffects.Make(game, "MBAFE", new Dictionary<string, object> { ["baseAbilityName"] = "Perception", ["value"] = 2 }));
                if (words != "Perception increased by 2") throw new InvalidOperationException($"an attribute effect reads '{words}'");
                var vest = ItemDefinition.FromGame(game, @"armor\jkktacticalvest");
                if (vest.Resistances.Count == 0 || vest.Effects.Count == 0) throw new InvalidOperationException("the JKK vest's resistances or effects don't read");
                if (!ItemAbilities.All(game).TryGetValue("Chainsaw", out var chainsaw) || chainsaw.GrantedBy.Count == 0) throw new InvalidOperationException("the ability registry has no Chainsaw on a game item");
                if (!ItemDefinition.WeaponAttacks(game).Contains("incendiaryBlob")) throw new InvalidOperationException("no incendiaryBlob weapon attack");
            });
            Try("campaign scripts (the plugin's): the named-script table and lookup, the food effect as a buff, status effects, the look setter, bags", "CampaignScripts.cs ScriptLinks", () =>
            {
                var links = new ScriptLinks(game.Assembly, game.TypeForTag);
                var effect = StaticEffects.Make(game, "MMSE", new Dictionary<string, object> { ["amount"] = 0.5 });
                var buff = links.MakeBuff("bindings", "Riding", "Sprint", new[] { effect }, "", 30);
                if ((string)links.CodeField.GetValue(buff) != CampaignScripts.BuffCode("bindings") || (int)links.Buff.GetProperty("Duration").GetValue(buff, null) != 30 * 60000
                    || ((IEnumerable)links.StaticEffects.GetValue(buff, null)).Cast<object>().Count() != 1)
                    throw new InvalidOperationException("a buff made from the food effect doesn't hold its code, duration or effects");
                links.StatusEffect.GetProperty("ExpiredAction").SetValue(buff, CampaignScripts.MountExpired, null);
                // A game character as the scripts reach one: its creature aspect, character, status effects, look, bag.
                var characters = new Characters(game);
                var ezra = characters.Read(characters.GameCatalog().First(c => c.Definition == "ezra").File);
                var creature = ezra.Creature;
                var character = links.CharacterOf(creature);
                if (character == null || !links.Character.IsInstanceOfType(character)) throw new InvalidOperationException("a creature aspect's character isn't found");
                links.Buffs(character, "bindings");
                if (string.IsNullOrEmpty(links.LookOf(creature))) throw new InvalidOperationException("a creature's look doesn't read");
                links.CustomPropertiesOf(character);
                if (links.UseUp(character, "no.such.item")) throw new InvalidOperationException("used up an item that isn't there");
                // Weapon-bound abilities: the robots' flamethrower overrides the AP cost and range the weapon attacks take from the
                // weapon; a weapon instance's numbers; the Chainsword grants Chainsaw; the active hand (Ezra's, maybe empty).
                var flame = links.CapabilityNames["ThreadBotFlamethrowerAttack"];
                if (links.WeaponAttack.IsAssignableFrom(flame) || links.OverrideOf(flame, links.ApCost) == null || links.OverrideOf(flame, links.Range) == null)
                    throw new InvalidOperationException("the robots' flamethrower isn't a creature ability with its own AP cost and range");
                var items = new Items(game);
                var m60 = items.Make(@"weapons\xphw\m60", 1);
                var (ap, range, damage) = links.WeaponNumbers(m60);
                if (ap <= 0 || range <= 0 || damage == null || damage.GetType() != links.FlameDamage.FieldType) throw new InvalidOperationException($"the M60's numbers: AP {ap}, range {range}, damage {damage}");
                if (!links.Grants(items.Make(@"weapons\xpbl\chainsword", 1), "Chainsaw")) throw new InvalidOperationException("the Chainsword doesn't grant Chainsaw");
                links.ActiveWeaponOf(character);
                // Loot: an entry made for a library item, as the plugin adds campaign items.
                if (links.MakeLootEntry(@"weapons\steelcrowbar", 3, 1, 30) == null) throw new InvalidOperationException("no loot entry made");
            });
            Try("stores and merchants: store file, shipments, the store loader (the plugin's patch), merchant aspect", "StoreDocument, Merchants, Plugin.cs store loader", () =>
            {
                var store = StoreDocument.Open(game, Path.Combine(StoreDocument.GameFolder(game), "cc_heidi.store"));
                if (store.Shipments.Count == 0 || store.Currencies.Count == 0) throw new InvalidOperationException("unexpected store layout");
                store.Shipments[0].Items.ToList();
                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                game.Assembly.GetTypes().SelectMany(t => t.GetMethods(all)).Single(m => m.ReturnType == game.TypeForTag("S1") && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string) }));
            });
            Try("character bodies (body name → sprite complex: rb → pl_rb)", "CharacterBodies: the one static Dictionary<string, T> whose T holds Dictionary<CharacterState, float?>", () =>
            {
                var bodies = new CharacterBodies(game);
                if (bodies.SpriteComplex("scavle3") != "scavle3" || !bodies.Contains("rb") || bodies.SpriteComplex("rb") == "rb")
                    throw new InvalidOperationException($"unexpected table: scavle3 → {bodies.SpriteComplex("scavle3")}, rb → {bodies.SpriteComplex("rb")}");
            });
            Try("drawing: sprite models, textures, projection", "SpriteLibrary, ZoneRenderer", () =>
            {
                var scene = new ZoneRenderer(game, new SpriteLibrary(game)).Render(zone, null, 0);
                if (scene.SpriteCount == 0) throw new InvalidOperationException("nothing drawn");
            });
            return results;
        }
    }
}
