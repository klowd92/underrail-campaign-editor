using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// A placed door or container (or anything else in a zone layer) and the settings the game's designers gave such things
    /// (RESEARCH.md: Doors, containers, owners, patrols):
    /// <list type="bullet">
    /// <item>owner (PEA): who may use it, who protects it and how they react when someone else does;</item>
    /// <item>lock (LEA): locked, mechanical or electronic, the skill to pick or hack it, a key;</item>
    /// <item>contents (a container's CEA3:IC) and its random loot (GICEA, rolled when first opened);</item>
    /// <item>open and close sounds and jobs (OCUEA, the base of doors and containers).</item>
    /// </list>
    /// Aspects are added through the entity's SetAspect&lt;T&gt; keyed by their own type, which is how the game looks them up.
    /// </summary>
    public sealed class PlacedObject
    {
        /// <summary>PEA:PBM, what happens when someone who isn't an owner or protector uses it (eFBCM, from c3g).</summary>
        public static readonly string[] HostilityModes =
        {
            "nobody reacts",
            "protectors in the area who see it turn hostile",
            "every protector in the zone turns hostile",
            "the protector factions turn hostile",
        };

        /// <summary>The owner lists (PEA): owners and protectors may use it; protectors react when someone else does.</summary>
        public static readonly (string Key, string Label, bool Factions)[] OwnerLists =
        {
            ("PEA:PF", "protector factions", true),
            ("PEA:OF", "owner factions", true),
            ("PEA:P", "protectors (NPC ids)", false),
            ("PEA:O", "owners (NPC ids)", false),
        };

        private readonly GameRuntime _game;

        public PlacedObject(GameRuntime game, object entity)
        {
            _game = game;
            Entity = entity;
        }

        public object Entity { get; }

        private IEnumerable<object> Aspects => Entity.Prop("Aspects").Items();
        private object Aspect(string tag) => Aspects.FirstOrDefault(_game.TypeForTag(tag).IsInstanceOfType);

        public bool IsDoor => Aspect("DEA") != null;
        public bool IsContainer => Container != null;

        /// <summary>The open/close aspect (a door's DEA or a container's CEA3: OCUEA keys), or null.</summary>
        public object Usable => Aspects.FirstOrDefault(a => HasKey(a, "OCUEA:OS"));

        /// <summary>A hatch (TDEA, see <see cref="Hatch"/>): it takes a lock and an owner, not sounds or opening jobs.</summary>
        public bool IsHatch => Aspect("TDEA") != null;

        /// <summary>Whether the editor has settings for this entity: doors, containers, hatches and usable objects.</summary>
        public bool HasSettings => Usable != null || IsHatch || UsableObject != null;

        // ----- Usable objects (clicked: run jobs) -----

        /// <summary>
        /// The plain usable aspect (UEA, class bim itself, not a door or container): clicking the object runs its jobs (UEA:OUJ).
        /// cc22's "Climb up" crates (a sprite, the entity's name as the hover text, a game script job) and the manor's side door
        /// (a door sprite whose jobs play a sound and travel, ZTJ, to cc_tm) are made this way.
        /// </summary>
        public object UsableObject => Aspects.FirstOrDefault(a => a.GetType() == _game.TypeForTag("UEA"));

        /// <summary>Cursors (UEA:I, d98) for a usable object: the hand, a zone change, an eye.</summary>
        public static readonly (string Name, int Value)[] UseCursors = { ("use (hand)", 0), ("zone change", 4), ("look (eye)", 1) };

        /// <summary>Whether <paramref name="entity"/> can be made usable: an object, not a floor, wall, creature or a thing that is
        /// already usable (doors, containers, hatches).</summary>
        public bool CanMakeUsable => !(bool)Entity.Prop("IsFloor") && !Aspects.Any(a => Data.TagOf(_game, a.GetType()) is string t && (t == "CEA" || t == "WEA"))
            && !Aspects.Any(_game.TypeForTag("UEA").IsInstanceOfType);

        /// <summary>Adds the usable aspect, usable from all four sides, with no jobs yet; returns it (to put back on undo).</summary>
        public object AddUse()
        {
            var use = Activator.CreateInstance(_game.TypeForTag("UEA"), Entity);
            PutAspect("UEA", use);
            Sides = new[] { "North", "East", "South", "West" };
            JobList(use, "UEA:OUJ");
            return use;
        }

        /// <summary>The sides (North, East, South, West) the player can use it from (UEA:AD).</summary>
        public IList<string> Sides
        {
            get => ((IEnumerable)UsableObject.Get("UEA:AD"))?.Cast<object>().Select(x => x.ToString()).ToList() ?? new List<string>();
            set
            {
                var list = (IList)Activator.CreateInstance(Data.Field(UsableObject.GetType(), "UEA:AD").FieldType);
                var type = list.GetType().GetGenericArguments()[0];
                foreach (var side in value) list.Add(Enum.Parse(type, side, true));
                UsableObject.Set("UEA:AD", list);
            }
        }

        /// <summary>
        /// The cursor (UEA:I, enum tag eI). The game reads and writes it through a getter and a setter, not a field: found by
        /// signature, the usable aspect's only no-argument method returning the enum and only void method taking it.
        /// </summary>
        public int Cursor
        {
            get => Convert.ToInt32(GameRuntime.Invoke(CursorMethod(get: true), UsableObject));
            set => GameRuntime.Invoke(CursorMethod(get: false), UsableObject, Enum.ToObject(_game.TypeForTag("eI"), value));
        }

        private System.Reflection.MethodInfo CursorMethod(bool get)
        {
            var e = _game.TypeForTag("eI");
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            return _game.TypeForTag("UEA").GetMethods(all).Single(m => get
                ? m.ReturnType == e && m.GetParameters().Length == 0
                : m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { e }));
        }

        /// <summary>The text shown when the mouse is on it ("Climb up"): the entity's name.</summary>
        public string Name { get => Entity.Get("E2:N") as string; set => Entity.Set("E2:N", string.IsNullOrWhiteSpace(value) ? null : value.Trim()); }

        /// <summary>Jobs when used (UEA:OUJ).</summary>
        public IList OnUse => JobList(UsableObject, "UEA:OUJ");

        /// <summary>Every job an entity's aspects run (use, open, close, unlock, lock), for the zone check.</summary>
        public static IEnumerable<object> AllJobs(object entity)
        {
            foreach (var aspect in entity.Prop("Aspects").Items())
                foreach (var key in new[] { "UEA:OUJ", "OCUEA:OOJ", "OCUEA:OCJ", "LEA:OUJ", "LEA:OLJ" })
                {
                    IEnumerable jobs;
                    try { jobs = aspect.Get(key) as IEnumerable; }
                    catch (MissingMemberException) { continue; }
                    if (jobs != null) foreach (var j in jobs) if (j != null) yield return j;
                }
        }

        private static bool HasKey(object o, string key)
        {
            try { Data.Field(o.GetType(), key); return true; }
            catch (MissingMemberException) { return false; }
        }

        // ----- Aspects -----

        private object AddAspect(string tag)
        {
            var type = _game.TypeForTag(tag);
            var aspect = Activator.CreateInstance(type, Entity);
            PutAspect(tag, aspect);
            return aspect;
        }

        /// <summary>Puts an aspect (a new one, or one removed before: undo) on the entity.</summary>
        public void PutAspect(string tag, object aspect)
        {
            var type = _game.TypeForTag(tag);
            var set = Entity.GetType().GetMethods().Single(m => m.Name == "SetAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            GameRuntime.Invoke(set.MakeGenericMethod(type), Entity, aspect);
        }

        /// <summary>Takes an aspect off; returns it (to put back on undo), or null if there was none.</summary>
        public object RemoveAspect(string tag)
        {
            var type = _game.TypeForTag(tag);
            var aspect = Aspect(tag);
            if (aspect == null) return null;
            var remove = Entity.GetType().GetMethods().First(m => m.Name == "RemoveAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            GameRuntime.Invoke(remove.MakeGenericMethod(type), Entity);
            return aspect;
        }

        // ----- Owner -----

        public object Owner => Aspect("PEA");

        /// <summary>Makes it owned: protectors in the area who see someone else use it turn hostile (the game's usual choice).</summary>
        /// <summary>
        /// Makes it owned, as the game's own owned things are (cc22): protectors in the area who see someone else use it turn
        /// hostile (PEA:PBM 1), with the message "Your actions have provoked hostilities." (PEA:SPE). A container also gets the
        /// protection mode 3 (CEA3:CPM: taking or putting items provokes; 0, the palette's, never does: seen in the game,
        /// 2026-11-01).
        /// </summary>
        public object AddOwner()
        {
            var owner = Owner ?? AddAspect("PEA");
            HostilityMode = 1;
            owner.Set("PEA:SPE", true);
            if (Container != null && ProtectionMode == 0) ProtectionMode = 3;
            return owner;
        }

        /// <summary>A container's protection (CEA3:CPM, eCONPM): 0 none, 1 opening, putting and taking provoke, 2 taking, 3
        /// putting and taking (c7j: m0, kk, kl).</summary>
        public int ProtectionMode
        {
            get => Container == null ? 0 : Convert.ToInt32(Container.Get("CEA3:CPM"));
            set => Container.Set("CEA3:CPM", Enum.ToObject(Data.Field(Container.GetType(), "CEA3:CPM").FieldType, value));
        }

        public List<string> OwnerList(string key) => (List<string>)(Owner ?? throw new InvalidOperationException("not owned")).Get(key);

        public int HostilityMode
        {
            get => Owner == null ? 0 : Convert.ToInt32(Owner.Get("PEA:PBM"));
            set => Owner.Set("PEA:PBM", Enum.ToObject(Data.Field(Owner.GetType(), "PEA:PBM").FieldType, value));
        }

        // ----- Lock -----

        public object Lock => Aspect("LEA");

        /// <summary>Adds a lock: locked, mechanical, can be picked with Lockpicking <paramref name="skill"/>.</summary>
        public object AddLock(int skill = 50)
        {
            var l = Lock ?? AddAspect("LEA");
            Locked = true;
            Pickable = true;
            RequiredSkill = skill;
            return l;
        }

        public bool Locked { get => (bool)Lock.Get("LEA:L"); set => Lock.Set("LEA:L", value); }
        /// <summary>Electronic locks are hacked (Hacking), mechanical ones picked (Lockpicking).</summary>
        public bool Electronic
        {
            get => Lock.Get("LEA:LT").ToString() == "Electronic";
            set => Lock.Set("LEA:LT", Enum.Parse(Data.Field(Lock.GetType(), "LEA:LT").FieldType, value ? "Electronic" : "Mechanical"));
        }
        /// <summary>Whether the skill can open it (else only the key).</summary>
        public bool Pickable { get => (bool)Lock.Get("LEA:L1"); set => Lock.Set("LEA:L1", value); }
        public int RequiredSkill { get => (int)Lock.Get("LEA:RLS"); set => Lock.Set("LEA:RLS", Math.Max(0, value)); }
        /// <summary>The code of the item that opens it (null: no key).</summary>
        public string KeyCode { get => Lock.Get("LEA:KC") as string; set => Lock.Set("LEA:KC", string.IsNullOrWhiteSpace(value) ? null : value.Trim()); }
        /// <summary>The key is used up when it opens the lock.</summary>
        public bool KeyConsumed { get => (bool)Lock.Get("LEA:CK"); set => Lock.Set("LEA:CK", value); }
        /// <summary>The key can lock it again.</summary>
        public bool Relockable { get => (bool)Lock.Get("LEA:R"); set => Lock.Set("LEA:R", value); }
        /// <summary>Jobs when it is unlocked (LEA:OUJ).</summary>
        public IList OnUnlock => JobList(Lock, "LEA:OUJ");

        // ----- Contents -----

        public object Container => Aspect("CEA3");
        private object ItemContainerObject => Container?.Get("CEA3:IC");
        private Type _itemType;
        private Type ItemType => _itemType ?? (_itemType = Items.ItemType(_game.Assembly.GetTypes()));

        public List<GearItem> Contents
            => ItemContainerObject == null ? new List<GearItem>() : ItemContainer.Items(ItemContainerObject, ItemType).Select(i => NpcGear.Wrap(i, null)).ToList();

        /// <summary>Puts <paramref name="stacks"/> of the item at a library path in the container (a stackable item joins a stack
        /// of it already there, as when the player puts it in).</summary>
        public void AddItem(string itemPath, int stacks)
        {
            if (Container.Get("CEA3:IC") == null) Container.Set("CEA3:IC", Activator.CreateInstance(_game.TypeForTag("IC")));
            ItemContainer.Add(ItemContainerObject, ItemType, new Items(_game).Make(itemPath, stacks));
        }

        /// <summary>Takes out an item as <see cref="Contents"/> lists it.</summary>
        public void RemoveItem(GearItem item) => ItemContainer.Remove(ItemContainerObject, ItemType, item.Item);

        /// <summary>The contents as they are (the items and their stack counts), to put back with <see cref="RestoreContents"/> (undo).</summary>
        public List<(object Item, int Stacks)> SnapshotContents() => Contents.Select(i => (i.Item, i.Stacks)).ToList();

        public void RestoreContents(List<(object Item, int Stacks)> snapshot)
        {
            if (ItemContainerObject == null) return;
            foreach (var i in Contents) ItemContainer.Remove(ItemContainerObject, ItemType, i.Item);
            foreach (var (item, stacks) in snapshot)
            {
                item.SetProp("Stacks", stacks);
                ItemContainer.Add(ItemContainerObject, ItemType, item, merge: false);
            }
        }

        /// <summary>The container's random loot (GICEA:OS → IOS:O), rolled by the game the first time it is opened.</summary>
        public IList RandomLoot => Aspect("GICEA")?.Get("GICEA:OS")?.Get("IOS:O") as IList;

        /// <summary>A random loot entry in words: "2 × MedicalDrugs, level 1 to 15" (an item range generator, IRG), else as NPCs' random gear.</summary>
        public string Describe(object lootEntry)
        {
            var generator = lootEntry.Get("IO:G");
            if (generator == null || !_game.TypeForTag("IRG").IsInstanceOfType(generator)) return NpcGear.DescribeEntry(_game, lootEntry);
            var chance = Convert.ToSingle(lootEntry.Get("IO:C"));
            return $"{lootEntry.Get("IO:A")} × random {generator.Get("IRG:IR")} item, level {generator.Get("IGB:ML")} to {generator.Get("IGB:ML1")}" + (chance < 1 ? $", {chance * 100:0}% chance" : "");
        }

        /// <summary>The item categories random loot rolls from (the game's ItemRange: Medical, Firearms, Food, Trash...).</summary>
        public static List<string> LootCategories(GameRuntime game)
            => Enum.GetNames(Data.Field(game.TypeForTag("IRG"), "IRG:IR").FieldType).Where(n => n != "None" && n != "Test" && n != "GlobalUniques").ToList();

        /// <summary>
        /// Adds random loot: <paramref name="count"/> items of a category (<see cref="LootCategories"/>), of item level
        /// <paramref name="minLevel"/> to <paramref name="maxLevel"/>, with a chance (0 to 1). The game rolls it the first time the
        /// container is opened (GICEA, as cc22's desks: MedicalDrugs, level 1 to 15, 2 items). Returns the entry (to remove on undo).
        /// </summary>
        public object AddRandomLoot(string category, int minLevel, int maxLevel, int count, float chance = 1f)
        {
            if (Container == null) throw new InvalidOperationException("only containers have loot");
            var gicea = Aspect("GICEA");
            if (gicea == null)
            {
                gicea = AddAspect("GICEA");
                // A seed of its own, as the game gives a new container (ery.mx: from the entity's and the area's ids).
                gicea.Set("GICEA:S", ((Guid)Entity.Get("E2:I")).GetHashCode() / 2 + (Entity.Prop("Area")?.Get("E2:N") as string ?? "").GetHashCode() / 2);
            }
            var set = gicea.Get("GICEA:OS");
            if (set == null) { set = Activator.CreateInstance(_game.TypeForTag("IOS")); gicea.Set("GICEA:OS", set); }
            if (set.Get("IOS:O") == null) set.Set("IOS:O", Activator.CreateInstance(Data.Field(set.GetType(), "IOS:O").FieldType));
            var irg = _game.TypeForTag("IRG");
            var range = Enum.Parse(Data.Field(irg, "IRG:IR").FieldType, category, true);
            var generator = Activator.CreateInstance(irg, range);
            generator.Set("IGB:ML", Math.Max(1, minLevel));
            generator.Set("IGB:ML1", Math.Max(Math.Max(1, minLevel), maxLevel));
            var entry = Activator.CreateInstance(_game.TypeForTag("IO"));
            entry.Set("IO:G", generator);
            entry.Set("IO:C", Math.Max(0f, Math.Min(1f, chance)));
            entry.Set("IO:A", Math.Max(1, count));
            ((IList)set.Get("IOS:O")).Add(entry);
            return entry;
        }

        // ----- Opening -----

        public string OpenSound { get => Usable.Get("OCUEA:OS") as string; set => Usable.Set("OCUEA:OS", string.IsNullOrWhiteSpace(value) ? null : value.Trim()); }
        public string CloseSound { get => Usable.Get("OCUEA:CS") as string; set => Usable.Set("OCUEA:CS", string.IsNullOrWhiteSpace(value) ? null : value.Trim()); }
        /// <summary>Jobs when opened (OCUEA:OOJ) and closed (OCUEA:OCJ): the trigger jobs.</summary>
        public IList OnOpen => JobList(Usable, "OCUEA:OOJ");
        public IList OnClose => JobList(Usable, "OCUEA:OCJ");

        private static IList JobList(object aspect, string key)
        {
            var list = aspect.Get(key) as IList;
            if (list == null)
            {
                list = (IList)Activator.CreateInstance(Data.Field(aspect.GetType(), key).FieldType);
                aspect.Set(key, list);
            }
            return list;
        }
    }
}
