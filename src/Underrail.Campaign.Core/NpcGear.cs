using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    /// <summary>An item an NPC carries (Slot null) or wears (Slot: Armor, Helmet, Belt, Boots, ShieldEmitter, Weapon1,
    /// Weapon2, Quick0...).</summary>
    public sealed class GearItem
    {
        public object Item;
        public string Slot;
        public string Name;
        public string Path;
        public int Stacks;
        public override string ToString() => Stacks > 1 ? $"{Name} ({Stacks})" : Name;
    }

    /// <summary>An entry of the NPC's random gear (CD:DL, IOS:O of IO): a generator rolled when the game first creates the NPC.</summary>
    public sealed class RandomGear
    {
        public object Entry;
        public string Words;
    }

    /// <summary>
    /// What an NPC carries and wears, from its character definition: the character's Bag and Gear (real names, the same
    /// objects as the player's in a save: see the save editor's Inventory tab) and the definition's random gear (CD:DL).
    /// Items are the game's own instances (made by <see cref="Items.Make"/>), so they save with the definition.
    /// </summary>
    public sealed class NpcGear
    {
        /// <summary>Wearable slots, in the order <see cref="Equip"/> tries them (quick slots take any item, so they come last).</summary>
        public static readonly string[] Slots = { "Weapon1", "Weapon2", "Armor", "Helmet", "Belt", "Boots", "ShieldEmitter" };

        private readonly GameRuntime _game;
        private readonly Npc _npc;
        private readonly Type _item;

        public NpcGear(GameRuntime game, Npc npc)
        {
            _game = game;
            _npc = npc;
            _item = Items.ItemType(game.Assembly.GetTypes());
        }

        private object Bag => _npc.Character.Prop("Bag");
        private object Gear => _npc.Character.Prop("Gear");

        // ----- Carried -----

        public List<GearItem> Carried
        {
            get
            {
                return ItemContainer.Items(Bag, _item).Select(i => Wrap(i, null)).ToList();
            }
        }

        /// <summary>Adds <paramref name="stacks"/> of the item at a library path to the bag (stackable items merge, as when the
        /// game picks loot up).</summary>
        public void Add(string itemPath, int stacks) => AddToBag(new Items(_game).Make(itemPath, stacks));

        public void Remove(GearItem item)
        {
            if (item.Slot != null) { SetSlot(item.Slot, null); return; }
            ItemContainer.Remove(Bag, _item, item.Item);
        }

        public void SetStacks(GearItem item, int stacks) => item.Item.SetProp("Stacks", Math.Max(1, stacks));

        // ----- Worn -----

        public List<GearItem> Worn
        {
            get
            {
                var map = SlotMap();
                return map.Keys.Cast<string>().ToList().Where(k => map[k] != null).Select(k => Wrap(map[k], k)).ToList();
            }
        }

        /// <summary>Moves a carried item into the first slot it fits (an empty one first; else it replaces what is there, which
        /// goes to the bag; items no other slot takes go to a quick slot). Returns the slot, or null when it fits none.</summary>
        public string Equip(GearItem carried)
        {
            var map = SlotMap();
            var quick = map.Keys.Cast<string>().Where(k => k.StartsWith("Quick", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            var fits = Slots.Where(s => map.Contains(s) && Fits(s, carried.Item)).ToList();
            var slot = fits.FirstOrDefault(s => map[s] == null) ?? fits.FirstOrDefault()
                ?? quick.FirstOrDefault(s => map[s] == null);
            if (slot == null) return null;
            var old = map[slot];
            Remove(carried);
            SetSlot(slot, carried.Item);
            if (old != null) AddToBag(old);
            return slot;
        }

        /// <summary>Takes the item off and puts it in the bag.</summary>
        public void Unequip(GearItem worn)
        {
            SetSlot(worn.Slot, null);
            AddToBag(worn.Item);
        }

        // ----- Random gear -----

        public List<RandomGear> Random
            => ((IEnumerable)_npc.Definition.Get("CD:DL")?.Get("IOS:O") ?? new object[0]).Cast<object>().Select(e => new RandomGear { Entry = e, Words = Describe(e) }).ToList();

        public void RemoveRandom(RandomGear entry) => ((IList)_npc.Definition.Get("CD:DL").Get("IOS:O")).Remove(entry.Entry);

        /// <summary>A random gear entry in words: its generator (tag and values), chance, whether it is worn, lootable.</summary>
        public string Describe(object entry) => DescribeEntry(_game, entry);

        /// <summary>An item-generator entry (IO: a character's random gear, a store shipment's random items) in words.</summary>
        public static string DescribeEntry(GameRuntime _game, object entry)
        {
            var generator = entry.Prop("Generator");
            var values = new List<string>();
            for (var t = generator?.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var v = f.GetValue(generator);
                    if (v is string s && s.Length > 0) values.Add(s);
                    else if (v != null && (v.GetType().IsEnum || v is int)) values.Add(Convert.ToString(v, CultureInfo.InvariantCulture));
                }
            var chance = Convert.ToSingle(entry.Prop("Chance"), CultureInfo.InvariantCulture);
            var equip = entry.Prop("AutoEquipMode")?.ToString();
            return $"{GeneratorName(_game, generator)}" + (values.Count > 0 ? $" ({string.Join(", ", values)})" : "")
                + (chance < 1 ? $", {chance * 100:0}% chance" : "")
                + (equip != null && equip != "None" ? $", worn ({equip})" : "")
                + ((bool)entry.Prop("Lootable") ? "" : ", not lootable");
        }

        /// <summary>A generator's own display name (a constant on its class, e.g. LG's "Lockpick Generator"), else its tag.</summary>
        public static string GeneratorName(GameRuntime game, object generator)
        {
            for (var t = generator?.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                var name = t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => f.GetRawConstantValue() as string)
                    .FirstOrDefault(v => v != null && v.EndsWith("Generator", StringComparison.Ordinal));
                if (name != null) return name;
            }
            return Data.TagOf(game, generator?.GetType()) ?? "?";
        }

        // ----- Internals -----

        internal static GearItem Wrap(object item, string slot)
        {
            var definition = item.Prop("Definition");
            var provider = item.Prop("DefinitionProvider");
            // A library item names its file (LIDP:P); an item made on the spot (Carnifex's own weapons) carries its definition
            // inside (IIDP:D) and has no path: shown by name, it can still be worn, taken off or removed.
            string path = null;
            if (provider != null)
                try { path = Il.FieldForKeyInHierarchy(provider.GetType(), "LIDP:P").GetValue(provider) as string; }
                catch (MissingMemberException) { }
            return new GearItem
            {
                Item = item, Slot = slot, Path = path, Stacks = (int)item.Prop("Stacks"),
                Name = (definition?.Get("I:N") as string) ?? path ?? "?",
            };
        }

        private void AddToBag(object item) => ItemContainer.Add(Bag, _item, item);

        /// <summary>The gear's Dictionary&lt;string slot, item&gt; X(bool): false lists the slots (true would also take everything off).</summary>
        private IDictionary SlotMap()
        {
            var get = Method(Gear, m => m.ReturnType == typeof(Dictionary<,>).MakeGenericType(typeof(string), _item)
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(bool) }));
            return (IDictionary)GameRuntime.Invoke(get, Gear, false);
        }

        /// <summary>Sets one slot through the gear's void X(Dictionary&lt;string, item&gt;), which fills every slot from the map
        /// (an item of the wrong kind for a slot ends up empty there).</summary>
        private void SetSlot(string slot, object item)
        {
            var map = SlotMap();
            map[slot] = item;
            var set = Method(Gear, m => m.ReturnType == typeof(void)
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(Dictionary<,>).MakeGenericType(typeof(string), _item) }));
            GameRuntime.Invoke(set, Gear, map);
        }

        /// <summary>Whether the slot takes the item: tried on a copy of the gear's map, then put back.</summary>
        private bool Fits(string slot, object item)
        {
            var before = SlotMap();
            SetSlot(slot, item);
            bool fits = SlotMap()[slot] == item;
            var set = Method(Gear, m => m.ReturnType == typeof(void)
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(Dictionary<,>).MakeGenericType(typeof(string), _item) }));
            GameRuntime.Invoke(set, Gear, before);
            return fits;
        }

        private static MethodInfo Method(object target, Func<MethodInfo, bool> predicate)
            => target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Single(predicate);
    }

    /// <summary>The game's item container (tag IC: a character's bag, a store shipment, a give-items job): list, add, remove.</summary>
    public static class ItemContainer
    {
        /// <summary>List&lt;item&gt; X().</summary>
        public static List<object> Items(object container, Type item)
            => ((IEnumerable)Method(container, m => m.GetParameters().Length == 0 && m.ReturnType == typeof(List<>).MakeGenericType(item)).Invoke(container, null)).Cast<object>().ToList();

        /// <summary>void X(item, bool merge): stackable items merge into a stack already there.</summary>
        public static void Add(object container, Type item, object instance, bool merge = true)
            => GameRuntime.Invoke(Method(container, m => m.ReturnType == typeof(void) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { item, typeof(bool) })), container, instance, merge);

        /// <summary>The bool X(item) that checks its argument named "item" (the other one is Contains).</summary>
        public static void Remove(object container, Type item, object instance)
            => GameRuntime.Invoke(container.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.ReturnType == typeof(bool) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == item)
                .Single(m => Il.LoadsString(m, "item")), container, instance);

        private static MethodInfo Method(object target, Func<MethodInfo, bool> predicate)
            => target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Single(predicate);
    }
}
