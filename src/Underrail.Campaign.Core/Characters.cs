using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// A character to make NPCs from: a definition file (.char, tag CD), the game's or a campaign's, or one of the game's
    /// prototypes (.ue, tag LE2: a complete placed NPC, how the game keeps most unique characters such as Azif and Six).
    /// </summary>
    public sealed class CharacterEntry
    {
        public string Definition;   // as blueprints name it: path below data\Rules\Characters without extension ("ezra", "arena\carnifex");
                                    // prototypes: "prototypes\" + the path below Prototypes\Locale\Creature ("prototypes\characters\azif")
        public string File;
        public string Source;       // "game", "prototype" or the campaign folder's name
        public string Name, Faction; // filled by Characters.Describe
        public int Level;
        public string Id;            // the character id (C1), filled by Describe / ZoneCharacters
        public Guid? Entity;         // a zone's NPC: the entity's id (E2:I) in the layer File
        public bool IsPrototype => Source == "prototype";
        /// <summary>The list title: the file name and, when it says something more, the name players see.</summary>
        public string Title => Name == null || string.Equals(Name.Replace(" ", "").Replace("-", ""), System.IO.Path.GetFileName(Definition), StringComparison.OrdinalIgnoreCase)
            ? Definition : $"{Definition}  ({Name})";
        public override string ToString() => Definition;
    }

    /// <summary>A named stat of a character (attribute or skill): its base value (S4:V) and value after modifiers (S4:MV).</summary>
    public sealed class Stat
    {
        public string Name;
        public object Data;
        public int Value
        {
            get => Convert.ToInt32(Data.Get("S4:V"), CultureInfo.InvariantCulture);
            set { Data.Set("S4:V", value); Data.Set("S4:MV", value); }  // a definition has no modifiers: both the same
        }
    }

    /// <summary>
    /// An NPC as the NPC builder edits it: a character definition (CD: an entity template CD:E and the creature aspect CD:C,
    /// whose character is CEA:C → SAP:V). Fields through the character's real property names where they survived (Id, Name,
    /// Gender, Level, Portrait, FactionId), serialization keys otherwise.
    /// </summary>
    public sealed class Npc
    {
        public Npc(object definition)
        {
            Definition = definition;
            Creature = definition.Get("CD:C");
            Character = Creature.Get("CEA:C").Get("SAP:V");
        }

        public object Definition { get; }
        public object Creature { get; }
        public object Character { get; }
        /// <summary>The dialog a prototype NPC talks with (LCAEA:DM), or null.</summary>
        public string SourceDialog { get; internal set; }

        public string Id { get => (string)Character.Prop("Id"); set => Character.SetProp("Id", value); }
        public string Name { get => (string)Character.Prop("Name"); set => Character.SetProp("Name", value); }
        public int Level { get => (int)Character.Prop("Level"); set => Character.SetProp("Level", value); }
        public string Portrait { get => (string)Character.Prop("Portrait"); set => Character.SetProp("Portrait", value); }
        public string Faction { get => (string)Character.Prop("FactionId"); set => Character.SetProp("FactionId", value); }
        /// <summary>The look: a creature model complex (data\Meta\Materialization\Locale\Creatures\_agg\&lt;model&gt;.mux).</summary>
        public string Model { get => (string)Creature.Get("CEA:M"); set => Creature.Set("CEA:M", value); }

        public string Gender
        {
            get => Character.Prop("Gender").ToString();
            set => Character.SetProp("Gender", Enum.Parse(Character.Prop("Gender").GetType(), value));
        }

        public string[] Genders => Enum.GetNames(Character.Prop("Gender").GetType());

        /// <summary>Strength, Dexterity, Agility, Constitution, Perception, Will, Intelligence (C1:BA → BA3:BA).</summary>
        public List<Stat> Attributes => Character.Get("C1:BA").Get("BA3:BA").Items().Select(s => new Stat { Name = DisplayName(s, (string)s.Get("BA2:N")), Data = s }).ToList();

        /// <summary>The 24 skills (Skills → S3:S): Guns, Melee, Persuasion, Lockpicking...</summary>
        public List<Stat> Skills => Character.Prop("Skills").Get("S3:S").Items().Select(s => new Stat { Name = DisplayName(s, (string)s.Get("S5:N")), Data = s }).ToList();

        /// <summary>
        /// The name players see: each stat class carries it in a one-text attribute ([a1("Guns")] in 1.3.1.2); the stored name is
        /// older ("Pistols") or empty. Serialization tags (the other one-text attribute) are upper-case codes, names are not.
        /// </summary>
        private static string DisplayName(object stat, string stored)
            => stat.GetType().GetCustomAttributesData().Where(a => a.ConstructorArguments.Count == 1).Select(a => a.ConstructorArguments[0].Value as string)
                .FirstOrDefault(v => !string.IsNullOrEmpty(v) && v.Any(char.IsLower)) ?? stored;
    }

    /// <summary>
    /// Character definitions: the game's (data\Rules\Characters\**\*.char) and a campaign's own NPCs
    /// (&lt;campaign&gt;\data\Rules\Characters\Custom\&lt;campaign&gt;\&lt;id&gt;.char, with a palette item that names it). The game loads a
    /// definition by joining data\Rules\Characters with the name, so an absolute name (minus ".char") loads any file: the
    /// editor uses that for campaign NPCs, the plugin redirects the game's loader to campaigns the same way.
    /// </summary>
    public sealed class Characters
    {
        public const string Folder = @"Rules\Characters";
        /// <summary>A campaign NPC palette item's default dialog (only the campaign tools read it).</summary>
        public const string DialogProperty = "CampaignDialog";

        private readonly GameRuntime _game;

        public Characters(GameRuntime game) => _game = game;

        public string GameFolder => Path.Combine(_game.DataDirectory, Folder);
        /// <summary>The game's ready-made creatures (people, critters, machines): complete entities, tag LE2.</summary>
        public string PrototypeFolder => Path.Combine(_game.DataDirectory, @"Meta\Playfield\Prototypes\Locale\Creature");
        public const string PrototypePrefix = "prototypes\\";

        /// <summary>The game's characters: definitions (Rules\Characters), then prototypes (unique NPCs such as Azif, Six).</summary>
        public List<CharacterEntry> GameCatalog()
        {
            var list = Scan(GameFolder, "game");
            if (Directory.Exists(PrototypeFolder))
                list.AddRange(Directory.GetFiles(PrototypeFolder, "*.ue", SearchOption.AllDirectories).Select(f => new CharacterEntry
                {
                    Definition = PrototypePrefix + Path.ChangeExtension(f.Substring(PrototypeFolder.Length).TrimStart('\\'), null).ToLowerInvariant(),
                    File = f, Source = "prototype",
                }).OrderBy(e => e.Definition, StringComparer.OrdinalIgnoreCase));
            return list;
        }

        /// <summary>
        /// Reads every entry in parallel (a few seconds) for its name, faction and level; returns those that are characters
        /// (prototypes without a character, such as turrets' parts, are left out; unreadable ones too).
        /// </summary>
        public List<CharacterEntry> Describe(List<CharacterEntry> entries)
        {
            var ok = new System.Collections.Concurrent.ConcurrentDictionary<CharacterEntry, bool>();
            System.Threading.Tasks.Parallel.ForEach(entries, c =>
            {
                try { var n = Read(c); c.Name = n.Name; c.Faction = n.Faction; c.Level = n.Level; c.Id = n.Id; ok[c] = true; }
                catch (Exception) { }
            });
            return entries.Where(ok.ContainsKey).ToList();
        }

        public List<CharacterEntry> Campaign(string campaignFolder)
            => Scan(Path.Combine(campaignFolder, "data", Folder), Path.GetFileName(campaignFolder.TrimEnd('\\')));

        private static List<CharacterEntry> Scan(string root, string source)
            => !Directory.Exists(root) ? new List<CharacterEntry>()
                : Directory.GetFiles(root, "*.char", SearchOption.AllDirectories).Select(f => new CharacterEntry
                {
                    Definition = Path.ChangeExtension(f.Substring(root.Length).TrimStart('\\'), null), File = f, Source = source,
                }).OrderBy(e => e.Definition, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// NPCs placed in the game's zones whose character id has no definition or prototype (<paramref name="known"/>: the
        /// described catalog): characters that exist only where they stand, e.g. most of Core City's people. Reads every
        /// zone layer (data\Maps, ~1400 files: about a minute); <paramref name="progress"/> gets (done, total).
        /// </summary>
        public List<CharacterEntry> ZoneCharacters(IEnumerable<CharacterEntry> known, Action<int, int> progress = null)
        {
            var ids = new HashSet<string>(known.Select(c => c.Id).Where(i => !string.IsNullOrEmpty(i)), StringComparer.OrdinalIgnoreCase);
            var root = Path.Combine(_game.DataDirectory, "Maps");
            var layers = Directory.GetFiles(root, "*.uzl", SearchOption.AllDirectories);
            var found = new System.Collections.Concurrent.ConcurrentDictionary<string, CharacterEntry>(StringComparer.OrdinalIgnoreCase);
            var cea = _game.TypeForTag("CEA");
            int done = 0;
            System.Threading.Tasks.Parallel.ForEach(layers, file =>
            {
                try
                {
                    foreach (var areaLayer in _game.Read(file, "ZL").Get("ZL:AL").Items())
                        foreach (var e in areaLayer.Prop("Entities").Items())
                        {
                            var creature = e.Prop("Aspects").Items().FirstOrDefault(cea.IsInstanceOfType);
                            object character = null;
                            try { character = creature?.Get("CEA:C")?.Get("SAP:V"); } catch (Exception) { }
                            if (character == null) continue;
                            var id = character.Prop("Id") as string;
                            if (string.IsNullOrEmpty(id) || ids.Contains(id)) continue;
                            // The zone's name: its layer file's, without the layer number ("cc10_l1" → cc10).
                            var zone = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(file), @"_l\d+$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            found.TryAdd(id, new CharacterEntry
                            {
                                Definition = ZonePrefix + zone + "\\" + id, File = file, Source = "zone", Entity = (Guid)e.Get("E2:I"),
                                Id = id, Name = character.Prop("Name") as string, Faction = character.Prop("FactionId") as string, Level = (int)character.Prop("Level"),
                            });
                        }
                }
                catch (Exception) { }
                progress?.Invoke(System.Threading.Interlocked.Increment(ref done), layers.Length);
            });
            return found.Values.OrderBy(c => c.Definition, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public const string ZonePrefix = "zones\\";

        /// <summary>An entry's character: a definition, a prototype, or an NPC placed in a zone's layer.</summary>
        public Npc Read(CharacterEntry entry)
        {
            if (entry.Entity == null) return Read(entry.File);
            foreach (var areaLayer in _game.Read(entry.File, "ZL").Get("ZL:AL").Items())
                foreach (var e in areaLayer.Prop("Entities").Items())
                    if (Equals(e.Get("E2:I"), entry.Entity)) return FromEntity(e);
            throw new InvalidDataException($"{entry.Definition}: the NPC is no longer in {entry.File}");
        }

        /// <summary>A definition (.char), or a prototype (.ue) made into one: <see cref="FromEntity"/>.</summary>
        public Npc Read(string file)
            => string.Equals(Path.GetExtension(file), ".ue", StringComparison.OrdinalIgnoreCase) ? FromEntity(_game.Read(file, "LE2")) : new Npc(_game.Read(file, "CD"));

        /// <summary>
        /// A character definition made from a complete NPC entity (a prototype, or one placed in a zone), as the game's own
        /// definitions are laid out (class CD): the entity (CD:E), its creature aspect (CD:C: character, look, jobs), its AI
        /// (CD:I, IEA), its movement aspect (CD:T, TEA) and its random gear (CD:DL: the IOS of the gear aspect GICEA). The NPC
        /// template copies those onto each NPC it makes (RESEARCH.md: Characters from prototypes).
        /// </summary>
        public Npc FromEntity(object entity)
        {
            var aspects = entity.Prop("Aspects").Items().ToList();
            object Aspect(string tag) => aspects.FirstOrDefault(_game.TypeForTag(tag).IsInstanceOfType);
            var creature = Aspect("CEA") ?? throw new InvalidDataException("not a character: it has no creature aspect (CEA)");
            var definition = Activator.CreateInstance(_game.TypeForTag("CD"));
            definition.Set("CD:E", entity);
            definition.Set("CD:C", creature);
            if (Aspect("IEA") is object ai) definition.Set("CD:I", ai);
            if (Aspect("TEA") is object movement) definition.Set("CD:T", movement);
            if (Aspect("GICEA")?.Get("GICEA:OS") is object loot) definition.Set("CD:DL", loot);
            return new Npc(definition) { SourceDialog = Aspect("LCAEA")?.Get("LCAEA:DM") as string };
        }

        public static string DefinitionName(string campaign, string id) => $@"Custom\{campaign}\{id}";
        public static string DefinitionFile(string campaignFolder, string id)
            => Path.Combine(campaignFolder, "data", Folder, DefinitionName(Path.GetFileName(campaignFolder.TrimEnd('\\')), id) + ".char");
        public static string BlueprintFile(string campaignFolder, string id)
            => Path.Combine(campaignFolder, @"data\Meta\Playfield\Blueprints\Locale\Custom", Path.GetFileName(campaignFolder.TrimEnd('\\')), "npc_" + id + ".upeb");

        /// <summary>
        /// Writes a campaign NPC: its definition and a palette item (template ChT, like the game's NPC items) naming it, with
        /// the NPC's display name and default dialog. Both are read back with the game's serializer.
        /// </summary>
        public void Save(string campaignFolder, string id, Npc npc, string dialog, string store = null)
        {
            if (!CampaignAssets.IsValidId(id)) throw new ArgumentException("The id may only have letters, digits, _ and -.");
            var campaign = Path.GetFileName(campaignFolder.TrimEnd('\\'));
            Write(DefinitionFile(campaignFolder, id), "CD", npc.Definition);
            Write(BlueprintFile(campaignFolder, id), "EB", MakeBlueprint(DefinitionName(campaign, id), npc.Name, dialog, store));
        }

        /// <summary>A palette item (template ChT, like the game's NPC items) naming a definition, with a name and default dialog.</summary>
        public object MakeBlueprint(string definition, string name, string dialog, string store = null)
        {
            var eb = Activator.CreateInstance(_game.TypeForTag("EB"));
            eb.Set("EB:N", name);
            eb.Set("EB:GC", Enum.Parse(Data.Field(eb.GetType(), "EB:GC").FieldType, "Creature"));
            eb.Set("EB:SC", "Custom.NPC");
            eb.Set("EB:T", "ChT");
            var properties = Activator.CreateInstance(_game.Assembly.GetType("Ouroboros.Common.Data.PropertyCollection", true));
            var set = properties.GetType().GetMethod("SetPropertyValue");
            void Property(string name, object value) => set.Invoke(properties, new[] { name, value });
            // As the game's NPC items: AutoUpdate refreshes placed copies from the definition when a zone loads.
            Property("Definition", definition);
            Property("AutoUpdate", true);
            Property("AutoUpdateFlags", "full");
            Property("Intelligent", true);
            Property("FineSize", "0.75,0.75");
            Property("ForwardOverlapping", true);
            if (!string.IsNullOrWhiteSpace(dialog)) Property(DialogProperty, dialog.Trim());
            if (!string.IsNullOrWhiteSpace(store)) Property(Merchants.StoreProperty, store.Trim());
            eb.Set("EB:P1", properties);
            return eb;
        }

        /// <summary>
        /// The NPC as it would be placed: written to a temporary definition and built by the NPC template (to preview an
        /// unsaved NPC exactly as the map editor will build it).
        /// </summary>
        public object Build(Npc npc, Blueprints blueprints)
        {
            var temp = Path.Combine(Path.GetTempPath(), "UnderrailNpcPreview", "preview.char");
            Write(temp, "CD", npc.Definition);
            var eb = MakeBlueprint(Path.ChangeExtension(temp, null), npc.Name, null);
            return blueprints.Create(new Blueprint { Path = "preview", Name = npc.Name, Template = "ChT", GameObject = eb });
        }

        /// <summary>Faction ids used by the game's characters (read once; a few seconds).</summary>
        public List<string> Factions() => Factions(Describe(GameCatalog()));

        /// <summary>Faction ids of described entries.</summary>
        public static List<string> Factions(IEnumerable<CharacterEntry> described)
            => described.Select(c => c.Faction).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

        public void Delete(string campaignFolder, string id)
        {
            foreach (var f in new[] { DefinitionFile(campaignFolder, id), BlueprintFile(campaignFolder, id) })
                if (File.Exists(f)) File.Delete(f);
        }

        /// <summary>
        /// Gives a placed creature a dialog (data\Dialogs\&lt;dialog&gt;.udlg): the game's dialog aspect (LCAEA), added through the
        /// entity's SetAspect&lt;T&gt; if it has none. Null or empty removes the dialog.
        /// </summary>
        public void SetDialog(object entity, string dialog)
        {
            var type = _game.TypeForTag("LCAEA");
            var aspect = entity.Prop("Aspects").Items().FirstOrDefault(type.IsInstanceOfType);
            if (aspect == null)
            {
                if (string.IsNullOrWhiteSpace(dialog)) return;
                aspect = Activator.CreateInstance(type, entity);
                // Keyed by the actor aspects' base type (AEA3), as the game's own code does (SetAspect<base>): the game looks the
                // dialog up by that type, so an aspect keyed by its own type is never found (the NPC can't be talked to).
                var setAspect = entity.GetType().GetMethods().Single(m => m.Name == "SetAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
                GameRuntime.Invoke(setAspect.MakeGenericMethod(_game.TypeForTag("AEA3")), entity, aspect);
            }
            aspect.Set("LCAEA:DM", string.IsNullOrWhiteSpace(dialog) ? null : dialog.Trim());
            // Talk when clicked (the game's code sets both when it makes a character talk; a game patch turned ACBQA on for all).
            aspect.Set("LCAEA:ACBQA", true);
            aspect.Set("LCAEA:F", true);
        }

        /// <summary>The dialog of a placed creature, or null.</summary>
        public string DialogOfEntity(object entity)
            => entity.Prop("Aspects").Items().FirstOrDefault(_game.TypeForTag("LCAEA").IsInstanceOfType)?.Get("LCAEA:DM") as string;

        /// <summary>The default dialog a campaign NPC's palette item names, or null.</summary>
        public string DialogOf(string campaignFolder, string id) => ItemProperty(campaignFolder, id, DialogProperty);

        /// <summary>The store a campaign NPC's palette item names (a merchant), or null.</summary>
        public string StoreOf(string campaignFolder, string id) => ItemProperty(campaignFolder, id, Merchants.StoreProperty);

        private string ItemProperty(string campaignFolder, string id, string name)
        {
            var file = BlueprintFile(campaignFolder, id);
            if (!File.Exists(file)) return null;
            var properties = _game.Read(file, "EB").Get("EB:P1");
            return properties?.Get("PC:P").Items().Where(p => (string)p.Get("P:N") == name).Select(p => p.Get("P:V") as string).FirstOrDefault();
        }

        /// <summary>Names of portraits (data\Portraits\&lt;folder&gt;\&lt;name&gt;_l.xnb → "&lt;folder&gt;\&lt;name&gt;"... as characters name them: the bare name).</summary>
        public List<string> Portraits()
        {
            var root = Path.Combine(_game.DataDirectory, "Portraits");
            return Directory.GetFiles(root, "*_l.xnb", SearchOption.AllDirectories)
                .Select(f => Path.GetFileNameWithoutExtension(f)).Select(n => n.Substring(0, n.Length - 2))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The portrait picture (large) for a portrait name, or null.</summary>
        public string PortraitFile(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var root = Path.Combine(_game.DataDirectory, "Portraits");
            return Directory.GetFiles(root, name + "_l.xnb", SearchOption.AllDirectories).FirstOrDefault();
        }

        /// <summary>Character looks: the game's body names (<see cref="CharacterBodies"/>: "rb", "scavle3", "rathound"), which is
        /// what a character definition names; else, when that table can't be found, the sprite complexes (Creatures\_agg\*.mux).</summary>
        public List<string> Models()
        {
            try { return new CharacterBodies(_game).Names; }
            catch (Exception) { }
            var root = Path.Combine(_game.DataDirectory, @"Meta\Materialization\Locale\Creatures\_agg");
            return Directory.Exists(root)
                ? Directory.GetFiles(root, "*.mux").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
        }

        private void Write(string path, string tag, object graph)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            _game.Write(temp, tag, graph, compressed: true);
            _game.Read(temp, tag);
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }
    }
}
