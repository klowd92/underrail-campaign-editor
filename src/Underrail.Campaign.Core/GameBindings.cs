using System;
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
