using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Core
{
    /// <summary>A weapon's damage: a range and a damage type (the game's real enum DamageType: Mechanical, Heat, Cold...).</summary>
    public sealed class ItemDamage
    {
        public int Min, Max;
        public string Type;
        public override string ToString() => $"{Min}-{Max} {Type}";
    }

    /// <summary>What using an item does: a title ("Untwining") and description shown on its use, the time and action points it
    /// takes, whether the item is used up, the character's animation while using it, and either game jobs (travel, give items,
    /// set a variable, start a dialog... run in order) or a named script with parameters (the campaign plugin's: Campaign.*).</summary>
    public sealed class ItemUse
    {
        public string Title, Description, Animation, Script;
        public int Milliseconds = 1000, ActionPoints;
        public bool Consumed;
        public List<object> Jobs = new List<object>();
        public Dictionary<string, object> Parameters = new Dictionary<string, object>();
    }

    /// <summary>A loot table entry for a campaign item: the category, its weight among the category's items (the game's are 1 to
    /// 300; most 1 to 10), and the levels of the loot it appears in.</summary>
    public sealed class ItemLoot
    {
        public string Category;
        public int Weight = 3, MinLevel = 0, MaxLevel = int.MaxValue;
        public override string ToString() => $"{Category}:{Weight}:{MinLevel}:{MaxLevel}";

        public static List<ItemLoot> Parse(string text)
            => (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split(':')).Where(p => p.Length == 4)
                .Select(p => new ItemLoot { Category = p[0], Weight = int.Parse(p[1], CultureInfo.InvariantCulture), MinLevel = int.Parse(p[2], CultureInfo.InvariantCulture), MaxLevel = int.Parse(p[3], CultureInfo.InvariantCulture) })
                .ToList();
    }

    /// <summary>Armor's resistance to a damage type: a threshold (taken off each hit) and a percent (0..1) of the rest.</summary>
    public sealed class ItemResistance
    {
        public string Type;
        public int Threshold;
        public double Percent;
        public override string ToString() => $"{Type} {Threshold}/{(Percent * 100).ToString("0.#", CultureInfo.InvariantCulture)}%";
    }

    /// <summary>An effect a weapon causes on hit (the game's HitEffectReference: a named effect such as "bleedingWound",
    /// a chance 0..1, a power, and whether the tooltip shows it).</summary>
    public sealed class ItemHitEffect
    {
        public string Name;
        public double Chance;
        public int Power = 1;
        public bool Visible = true;
        public override string ToString() => $"{Name} {Chance:0.##}{(Power != 1 ? $" power {Power}" : "")}";
    }

    /// <summary>
    /// An item definition (data\Rules\Items\**\*.item, gzipped, root tag I): the base fields every item has (I:C code, I:N name,
    /// I:D description, I:VM icon, I:L level, I:CV value, I:W weight, I:MS stack size) and, for weapons (tag WI), the numbers the
    /// game's tooltip shows. A new item starts as a copy of a game item ("like"), so its kind, animations, sounds and anything
    /// not listed here stay as the game made them. Field keys: RESEARCH.md, New items.
    /// </summary>
    public sealed class ItemDefinition
    {
        public const string Folder = @"Rules\Items";

        private ItemDefinition(GameRuntime game, object definition) { Game = game; Definition = definition; }

        public GameRuntime Game { get; }
        public object Definition { get; }

        public static ItemDefinition Open(GameRuntime game, string file) => new ItemDefinition(game, game.Read(file, "I"));

        /// <summary>A game item by its library path (weapons\steelcrowbar), read from the game's data folder.</summary>
        public static ItemDefinition FromGame(GameRuntime game, string libraryPath)
        {
            var file = Path.Combine(game.DataDirectory, Folder, libraryPath + ".item");
            if (!File.Exists(file)) throw new FileNotFoundException($"No game item {libraryPath} (data\\{Folder}\\{libraryPath}.item).", file);
            return Open(game, file);
        }

        /// <summary>Saves gzipped, as the game's own item files are (its loader reads them compressed).</summary>
        public void Save(string file) => Game.Write(file, "I", Definition, compressed: true);

        /// <summary>A deep copy (the game's serializer), to make a new item from this one.</summary>
        public ItemDefinition Copy() => new ItemDefinition(Game, Game.Clone(Definition, "I"));

        // ----- Every item -----

        public string Code { get => (string)Definition.Get("I:C"); set => Definition.Set("I:C", value); }
        public string Name { get => (string)Definition.Get("I:N"); set => Definition.Set("I:N", value); }
        public string Description { get => (string)Definition.Get("I:D"); set => Definition.Set("I:D", value); }
        /// <summary>"sheet.index": data\icons\&lt;sheet&gt;.xnb, picture <c>index</c> (10 per row, 33×33 with a 1-pixel border).</summary>
        public string Icon { get => (string)Definition.Get("I:VM"); set => Definition.Set("I:VM", value); }
        /// <summary>The item's level; the game derives the weapon skill it asks for from it.</summary>
        public int Level { get => Convert.ToInt32(Definition.Get("I:L")); set => SetNumber("I:L", value); }
        public double? Value { get => Definition.Get("I:CV") as double?; set => Definition.Set("I:CV", value); }
        public double Weight { get => Convert.ToDouble(Definition.Get("I:W")); set => SetNumber("I:W", value); }
        public int StackSize { get => Convert.ToInt32(Definition.Get("I:MS")); set => SetNumber("I:MS", value); }

        /// <summary>The definition's serialization tag: WI weapon, AI1 armor, HI helmet, ... (Data.TagOf).</summary>
        public string Tag => Data.TagOf(Game, Definition.GetType());
        public bool IsWeapon => Game.TypeForTag("WI").IsInstanceOfType(Definition);

        // ----- Weapons (WI) -----

        public int ActionPoints { get => WeaponInt("WI:AP"); set => SetWeapon("WI:AP", value); }
        public double CritChance { get => WeaponDouble("WI:CSC"); set => SetWeapon("WI:CSC", value); }
        public double CritDamage { get => WeaponDouble("WI:CDB"); set => SetWeapon("WI:CDB", value); }
        public int Strength { get => WeaponInt("WI:MS"); set => SetWeapon("WI:MS", value); }
        public double Range { get => WeaponDouble("WI:MR"); set => SetWeapon("WI:MR", value); }
        public double OptimalRange { get => WeaponDouble("WI:OR"); set => SetWeapon("WI:OR", value); }
        public double Precision { get => WeaponDouble("WI:PB"); set => SetWeapon("WI:PB", value); }
        public int BurstShots { get => WeaponInt("WI:EB"); set => SetWeapon("WI:EB", value); }
        public double BurstPrecision { get => WeaponDouble("WI:BP"); set => SetWeapon("WI:BP", value); }
        public int Magazine { get => WeaponInt("WI:M"); set => SetWeapon("WI:M", value); }
        public double EnergyPerShot { get => WeaponDouble("WI:AU"); set => SetWeapon("WI:AU", value); }
        /// <summary>The animation set characters use with it ("p" pistol, "c" club, "s" sledgehammer, "k" knife...): it comes
        /// from the item the new one is like.</summary>
        public string WeaponLook => IsWeapon ? (string)Definition.Get("WI:WVM") : null;
        /// <summary>The weapon kind (the game's weapon type enum, a number: 0 pistol, 1 SMG, 2 assault rifle, 3 sniper rifle,
        /// 4 shotgun, 5 crossbow, 6 melee, 7 grenade launcher, 9 machine gun, from the game's own weapons).</summary>
        public int WeaponKind => IsWeapon ? Convert.ToInt32(Definition.Get("WI:WT")) : -1;
        /// <summary>The weapon's special firing behaviour (WI:CSA), an entry of the game's table of weapon attacks: "shotgun",
        /// "machineGun", "rocketLauncher", "incendiaryBlob"...; null for none.</summary>
        public string SpecialAttack
        {
            get => IsWeapon ? (string)Definition.Get("WI:CSA") : null;
            set
            {
                RequireWeapon("specialAttack");
                if (!string.IsNullOrEmpty(value) && !WeaponAttacks(Game).Contains(value))
                    throw new ArgumentException($"no weapon attack '{value}' (one of {string.Join(", ", WeaponAttacks(Game))})");
                Definition.Set("WI:CSA", string.IsNullOrEmpty(value) ? null : value);
            }
        }

        /// <summary>The cone pellets spread over, in degrees (WI:ASA; shotguns 45-60, machine guns ~40); null for none.</summary>
        public int? SpreadAngle
        {
            get => IsWeapon ? Definition.Get("WI:ASA") as int? : null;
            set { RequireWeapon("spreadAngle"); Definition.Set("WI:ASA", value); }
        }

        /// <summary>The names in the game's table of weapon attacks: the static class whose static Dictionary&lt;string, attack&gt; its
        /// static (string) → attack looks up (filled in its static constructor).</summary>
        public static List<string> WeaponAttacks(GameRuntime game)
        {
            const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var t in game.Assembly.GetTypes().Where(t => t.IsAbstract && t.IsSealed))
                foreach (var f in t.GetFields(all).Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                    && f.FieldType.GetGenericArguments()[0] == typeof(string) && f.FieldType.GetGenericArguments()[1].IsInterface))
                {
                    var value = f.FieldType.GetGenericArguments()[1];
                    if (!t.GetMethods(all).Any(m => m.ReturnType == value && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(string) }))) continue;
                    if (!(f.GetValue(null) is IDictionary table)) continue;
                    var keys = table.Keys.Cast<string>().ToList();
                    if (keys.Contains("shotgun") && keys.Contains("machineGun")) return keys;
                }
            throw new MissingMemberException("the table of weapon attacks (a static Dictionary<string, interface> holding shotgun and machineGun)");
        }

        public string ImpactSpeed
        {
            get => IsWeapon ? Definition.Get("WI:IS")?.ToString() : null;
            set { RequireWeapon("impactSpeed"); var f = Data.Field(Definition.GetType(), "WI:IS"); f.SetValue(Definition, ParseEnum(f.FieldType, value, "impact speed")); }
        }

        public List<ItemDamage> Damage
        {
            get
            {
                if (!IsWeapon) return new List<ItemDamage>();
                return ((IEnumerable)Definition.Get("WI:D") ?? new object[0]).Cast<object>().Select(d => new ItemDamage
                {
                    Min = (int)d.Prop("LowerBoundary"), Max = (int)d.Prop("UpperBoundary"), Type = d.Prop("DamageType").ToString(),
                }).ToList();
            }
            set
            {
                RequireWeapon("damage");
                var slot = Data.Field(Definition.GetType(), "WI:D");
                var list = (IList)Activator.CreateInstance(slot.FieldType);
                var entry = slot.FieldType.GetGenericArguments()[0];
                var damageType = entry.GetProperty("DamageType").PropertyType;
                var make = entry.GetConstructor(new[] { damageType, typeof(int), typeof(int) })
                    ?? throw new MissingMethodException("damage range constructor (DamageType, int, int)");
                foreach (var d in value)
                {
                    if (d.Min < 0 || d.Max < d.Min) throw new ArgumentException($"damage {d.Min}-{d.Max}: the lower end must be 0 or more and not above the upper end");
                    list.Add(make.Invoke(new[] { ParseEnum(damageType, d.Type ?? "Mechanical", "damage type"), d.Min, d.Max }));
                }
                slot.SetValue(Definition, list);
            }
        }

        public List<ItemHitEffect> OnHit
        {
            get
            {
                if (!IsWeapon) return new List<ItemHitEffect>();
                return ((IEnumerable)Definition.Get("WI:OHE") ?? new object[0]).Cast<object>().Select(h => new ItemHitEffect
                {
                    Name = (string)h.Prop("Name"), Chance = (double)h.Prop("Chance"), Power = (int)h.Prop("Power"), Visible = (bool)h.Prop("Visible"),
                }).ToList();
            }
            set
            {
                RequireWeapon("onHit");
                var slot = Data.Field(Definition.GetType(), "WI:OHE");
                var list = (IList)Activator.CreateInstance(slot.FieldType);
                var entry = slot.FieldType.GetGenericArguments()[0];
                var make = entry.GetConstructor(new[] { typeof(string), typeof(double), typeof(int), typeof(bool) })
                    ?? throw new MissingMethodException("hit effect constructor (string, double, int, bool)");
                foreach (var h in value)
                {
                    if (h.Chance < 0 || h.Chance > 1) throw new ArgumentException($"on-hit {h.Name}: the chance is 0 to 1 (0.25 = 25%)");
                    list.Add(make.Invoke(new object[] { h.Name, h.Chance, h.Power, h.Visible }));
                }
                slot.SetValue(Definition, list);
            }
        }

        // ----- What equipping it does (EI:SE) -----

        public bool IsEquippable => Game.TypeForTag("EI").IsInstanceOfType(Definition);

        /// <summary>The item's static effects in the game's words (empty for items that can't be equipped).</summary>
        public List<ItemEffect> Effects => StaticEffects.On(Definition).Cast<object>().Select(e => StaticEffects.Describe(Game, e)).ToList();

        public void AddEffect(object effect)
        {
            if (!IsEquippable) throw new InvalidOperationException($"effects are for things that are worn or held; {Name} is a {Tag}");
            var list = StaticEffects.On(Definition);
            if (list.IsReadOnly || list.IsFixedSize)
            {
                var field = Data.Field(Definition.GetType(), "EI:SE");
                list = (IList)Activator.CreateInstance(field.FieldType);
                field.SetValue(Definition, list);
            }
            list.Add(effect);
        }

        public void RemoveEffect(object effect) => StaticEffects.On(Definition).Remove(effect);

        public void ClearEffects()
        {
            if (IsEquippable) StaticEffects.On(Definition).Clear();
        }

        // ----- Using it (the generic "use" capability running a usage job, as the mushroom wreath does) -----

        public const string UseCapability = "genericUseJobItem";
        public const string UsageJobProperty = "UsageJob";
        /// <summary>The game item whose usage job new uses start as a copy of (animation, sounds, when it can be used).</summary>
        public const string UseTemplate = @"luxury\unique\mushroomwreath";

        /// <summary>What using the item does, or null when it has no such use (I:CS capability genericUseJobItem; the usage job
        /// IJD0 in the definition's properties I:CP under "UsageJob").</summary>
        public ItemUse Use
        {
            get
            {
                var job = UsageJob();
                if (job == null || !Capabilities.Contains(UseCapability, StringComparer.OrdinalIgnoreCase)) return null;
                var use = new ItemUse
                {
                    Title = job.GetVia("I") as string, Description = job.GetVia("T") as string, Animation = job.GetVia("G") as string,
                    Milliseconds = Convert.ToInt32(job.GetVia("A")), ActionPoints = Convert.ToInt32(job.GetVia("P")), Consumed = (bool)job.GetVia("Y"),
                    Script = job.GetVia("L") as string,
                };
                var jobObject = job.GetVia("J");
                if (jobObject != null)
                {
                    if (Data.TagOf(Game, jobObject.GetType()) == "QDJJ") use.Jobs.AddRange(((IEnumerable)jobObject.Get("QDJJ:J")).Cast<object>());
                    else use.Jobs.Add(jobObject);
                }
                if (job.GetVia("C") is object parameters)
                    foreach (var prop in ((IEnumerable)parameters.Prop("Properties") ?? new object[0]).Cast<object>())
                        use.Parameters[(string)prop.Prop("Name")] = prop.Prop("Value");
                return use;
            }
            set
            {
                var caps = Data.Field(Definition.GetType(), "I:CS");
                var capList = (IList)caps.GetValue(Definition);
                if (value == null)
                {
                    if (capList != null)
                        foreach (var c in capList.Cast<object>().Where(c => string.Equals(c.Get("CR:CFTN") as string, UseCapability, StringComparison.OrdinalIgnoreCase)).ToList()) capList.Remove(c);
                    var props = PropertyList();
                    foreach (var p in props.Cast<object>().Where(p => (string)p.Prop("Name") == UsageJobProperty).ToList()) props.Remove(p);
                    return;
                }
                if (value.Jobs.Count > 0 && !string.IsNullOrEmpty(value.Script)) throw new ArgumentException("a use runs jobs or a script, not both");
                if (capList == null) { capList = (IList)Activator.CreateInstance(caps.FieldType); caps.SetValue(Definition, capList); }
                // The new use replaces the item's own (a compass's reading, a hypo's healing): the game would offer both.
                foreach (var c in capList.Cast<object>().Where(c => !string.Equals(c.Get("CR:CFTN") as string, UseCapability, StringComparison.OrdinalIgnoreCase)).ToList()) capList.Remove(c);
                if (!Capabilities.Contains(UseCapability, StringComparer.OrdinalIgnoreCase)) capList.Add(ItemAbilities.Reference(Game, UseCapability));
                var job = UsageJob();
                if (job == null)
                {
                    var template = ItemDefinition.FromGame(Game, UseTemplate).UsageJob() ?? throw new InvalidOperationException($"the game's {UseTemplate} has no usage job to copy");
                    job = Game.Clone(template, "IJD0");
                    var prop = Activator.CreateInstance(Game.TypeForTag("P"));
                    prop.SetProp("Name", UsageJobProperty);
                    prop.SetProp("Value", job);
                    PropertyList().Add(prop);
                }
                job.SetVia("I", value.Title ?? "Using");
                job.SetVia("T", value.Description ?? "");
                if (!string.IsNullOrEmpty(value.Animation)) job.SetVia("G", value.Animation);
                job.SetVia("A", value.Milliseconds);
                job.SetVia("P", value.ActionPoints);
                job.SetVia("Y", value.Consumed);
                job.SetVia("L", string.IsNullOrEmpty(value.Script) ? null : value.Script);
                object jobObject = null;
                if (value.Jobs.Count == 1) jobObject = value.Jobs[0];
                else if (value.Jobs.Count > 1)
                {
                    jobObject = Activator.CreateInstance(Game.TypeForTag("QDJJ"));
                    var listField = Data.Field(jobObject.GetType(), "QDJJ:J");
                    var list = (IList)Activator.CreateInstance(listField.FieldType);
                    foreach (var j in value.Jobs) list.Add(j);
                    listField.SetValue(jobObject, list);
                }
                job.SetVia("J", jobObject);
                var parameters = Activator.CreateInstance(Game.TypeForTag("PC"));
                var plist = (IList)parameters.Prop("Properties");
                foreach (var kv in value.Parameters)
                {
                    var prop = Activator.CreateInstance(Game.TypeForTag("P"));
                    prop.SetProp("Name", kv.Key);
                    prop.SetProp("Value", kv.Value);
                    plist.Add(prop);
                }
                job.SetVia("C", parameters);
            }
        }

        // ----- Random loot (the campaign plugin adds the item to the game's loot tables) -----

        public const string LootProperty = "CampaignLoot";

        /// <summary>The loot categories (the game's ItemRange: Tech, Firearms, MedicalDrugs...) the item is rolled in, with a weight
        /// and the levels it appears at; stored as text in the definition's properties ("Tech:3:1:30;...").</summary>
        public List<ItemLoot> Loot
        {
            get
            {
                var text = PropertyList().Cast<object>().Where(p => (string)p.Prop("Name") == LootProperty).Select(p => p.Prop("Value") as string).FirstOrDefault();
                return ItemLoot.Parse(text);
            }
            set
            {
                var props = PropertyList();
                foreach (var p in props.Cast<object>().Where(p => (string)p.Prop("Name") == LootProperty).ToList()) props.Remove(p);
                if (value == null || value.Count == 0) return;
                var ranges = LootCategories(Game);
                foreach (var l in value)
                    if (!ranges.Contains(l.Category, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException($"no loot category '{l.Category}' (one of {string.Join(", ", ranges)})");
                var prop = Activator.CreateInstance(Game.TypeForTag("P"));
                prop.SetProp("Name", LootProperty);
                prop.SetProp("Value", string.Join(";", value.Select(l => l.ToString())));
                props.Add(prop);
            }
        }

        /// <summary>A campaign flag in the definition's properties (true sets it, false removes it).</summary>
        public void SetFlag(string name, bool on)
        {
            var props = PropertyList();
            foreach (var p in props.Cast<object>().Where(p => (string)p.Prop("Name") == name).ToList()) props.Remove(p);
            if (!on) return;
            var prop = Activator.CreateInstance(Game.TypeForTag("P"));
            prop.SetProp("Name", name);
            prop.SetProp("Value", true);
            props.Add(prop);
        }

        public bool HasFlag(string name) => PropertyList().Cast<object>().Any(p => (string)p.Prop("Name") == name && p.Prop("Value") is bool b && b);

        /// <summary>The game's loot categories (the real enum ItemRange of the item range generator IRG).</summary>
        public static string[] LootCategories(GameRuntime game) => Enum.GetNames(Data.Field(game.TypeForTag("IRG"), "IRG:IR").FieldType);

        /// <summary>The names of the capabilities every item has (I:CS: a bolt's shot, ammo's reload, a consumable's use).</summary>
        public List<string> Capabilities
            => ((IEnumerable)Definition.Get("I:CS") ?? new object[0]).Cast<object>().Select(r => r.Get("CR:CFTN") as string).Where(n => n != null).ToList();

        private IList PropertyList()
        {
            var pc = Definition.Get("I:CP");
            if (pc == null) { pc = Activator.CreateInstance(Game.TypeForTag("PC")); Definition.Set("I:CP", pc); }
            return (IList)pc.Prop("Properties");
        }

        private object UsageJob()
            => PropertyList().Cast<object>().Where(p => (string)p.Prop("Name") == UsageJobProperty).Select(p => p.Prop("Value")).FirstOrDefault();

        // ----- Abilities it grants (EI:QC: capability references, CR:CFTN the name) -----

        /// <summary>The names of the abilities the item grants (a weapon's special attacks, a token's use...).</summary>
        public List<string> Abilities
            => !IsEquippable ? new List<string>() : ((IEnumerable)Definition.Get("EI:QC") ?? new object[0]).Cast<object>().Select(r => r.Get("CR:CFTN") as string).Where(n => n != null).ToList();

        public void AddAbility(string name)
        {
            if (!IsEquippable) throw new InvalidOperationException($"abilities are for things that are worn or held; {Name} is a {Tag}");
            var known = ItemAbilities.All(Game);
            if (!known.TryGetValue(name ?? "", out var info)) throw new ArgumentException($"no ability '{name}' (ctool abilities lists them)");
            var field = Data.Field(Definition.GetType(), "EI:QC");
            var list = (IList)field.GetValue(Definition);
            if (list == null) { list = (IList)Activator.CreateInstance(field.FieldType); field.SetValue(Definition, list); }
            if (Abilities.Contains(info.Name, StringComparer.OrdinalIgnoreCase)) return;
            list.Add(ItemAbilities.Reference(Game, info.Name));
        }

        public void RemoveAbility(string name)
        {
            var list = IsEquippable ? (IList)Definition.Get("EI:QC") : null;
            if (list == null) return;
            foreach (var r in list.Cast<object>().Where(r => string.Equals(r.Get("CR:CFTN") as string, name, StringComparison.OrdinalIgnoreCase)).ToList()) list.Remove(r);
        }

        public void ClearAbilities() { if (IsEquippable) ((IList)Definition.Get("EI:QC"))?.Clear(); }

        // ----- Armor (AI1: armor, helmets, boots, belts...) -----

        public bool IsArmor => Game.TypeForTag("AI1").IsInstanceOfType(Definition);

        /// <summary>Damage resistances: per damage type a threshold (taken off each hit) and a percent (0..1) of the rest.</summary>
        public List<ItemResistance> Resistances
        {
            get
            {
                if (!IsArmor) return new List<ItemResistance>();
                return ((IEnumerable)Definition.Get("AI1:DR") ?? new object[0]).Cast<object>().Select(r => new ItemResistance
                {
                    Type = r.Get("T").ToString(), Threshold = Convert.ToInt32(r.Get("V")), Percent = Convert.ToDouble(r.Get("R")),
                }).ToList();
            }
            set
            {
                if (!IsArmor) throw new InvalidOperationException($"resistances are for armor; {Name} is a {Tag}");
                var slot = Data.Field(Definition.GetType(), "AI1:DR");
                var list = (IList)Activator.CreateInstance(slot.FieldType);
                var entry = slot.FieldType.GetGenericArguments()[0];
                var damageType = Data.Field(entry, "T").FieldType;
                var make = entry.GetConstructor(new[] { damageType, typeof(int), typeof(double) })
                    ?? throw new MissingMethodException("resistance constructor (DamageType, int, double)");
                foreach (var r in value)
                {
                    if (r.Threshold < 0 || r.Percent < 0 || r.Percent > 1) throw new ArgumentException($"resistance {r.Type}: a threshold of 0 or more and a percent from 0 to 1 (0.2 = 20%)");
                    if (value.Count(x => string.Equals(x.Type, r.Type, StringComparison.OrdinalIgnoreCase)) > 1) throw new ArgumentException($"resistance {r.Type} is given twice");
                    list.Add(make.Invoke(new[] { ParseEnum(damageType, r.Type ?? "Mechanical", "damage type"), r.Threshold, r.Percent }));
                }
                slot.SetValue(Definition, list);
            }
        }

        /// <summary>Armor penalty (0..1; the tooltip shows 0.15 as 15%): lowers dodge, evasion, stealth...</summary>
        public double ArmorPenalty
        {
            get => IsArmor ? Convert.ToDouble(Definition.Get("AI1:E")) : 0;
            set { if (!IsArmor) throw new InvalidOperationException($"an armor penalty is for armor; {Name} is a {Tag}"); SetNumber("AI1:E", value); }
        }

        /// <summary>The strength needed to wear it without penalties.</summary>
        public int ArmorStrength
        {
            get => IsArmor ? Convert.ToInt32(Definition.Get("AT1:S")) : 0;
            set { if (!IsArmor) throw new InvalidOperationException($"strength to wear is for armor; {Name} is a {Tag}"); SetNumber("AT1:S", value); }
        }

        /// <summary>The damage types a weapon can deal (the game's DamageType names).</summary>
        public static string[] DamageTypes(GameRuntime game)
        {
            var dr = game.TypeForTag("DR");
            return Enum.GetNames(dr.GetProperty("DamageType").PropertyType);
        }

        /// <summary>The impact speeds (the game's ImpactSpeed names).</summary>
        public static string[] ImpactSpeeds(GameRuntime game) => Enum.GetNames(Data.Field(game.TypeForTag("WI"), "WI:IS").FieldType);

        /// <summary>The tooltip's numbers in words, one per line.</summary>
        public List<string> Describe()
        {
            var lines = new List<string>
            {
                $"{Name} ({Tag}) — code {Code}",
                $"level {Level}, value {(Value.HasValue ? Value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "none")}, weight {Weight.ToString("0.##", CultureInfo.InvariantCulture)}, stack {StackSize}, icon {Icon}",
            };
            if (!string.IsNullOrEmpty(Description)) lines.Add("\"" + Description + "\"");
            if (IsWeapon)
            {
                string P(double v) => (v * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
                string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
                lines.Add($"weapon kind {WeaponKind}, look '{WeaponLook}', impact {ImpactSpeed}{(SpecialAttack != null ? $", attack '{SpecialAttack}'" : "")}{(SpreadAngle.HasValue ? $", spread {SpreadAngle} degrees" : "")}");
                lines.Add("damage " + string.Join(", ", Damage) + $"; AP {ActionPoints}; crit {P(CritChance)}, crit damage +{P(CritDamage)}");
                lines.Add($"strength {Strength}; range {N(Range)} (optimal {N(OptimalRange)}); precision {P(Precision)}; burst +{BurstShots} ({P(BurstPrecision)}); magazine {Magazine}; energy per shot {N(EnergyPerShot)}");
                var onHit = OnHit;
                if (onHit.Count > 0) lines.Add("on hit: " + string.Join(", ", onHit));
            }
            if (IsArmor)
            {
                var r = Resistances;
                lines.Add($"armor: resistances {(r.Count == 0 ? "none" : string.Join(", ", r))}; penalty {(ArmorPenalty * 100).ToString("0.#", CultureInfo.InvariantCulture)}%; strength {ArmorStrength}");
            }
            foreach (var e in Effects) lines.Add("when equipped: " + e);
            if (HasFlag(CampaignScripts.OwnAttacksOff)) lines.Add("own attacks off: only the abilities it grants fire it");
            foreach (var l in Loot) lines.Add($"random loot: {l.Category}, weight {l.Weight}, levels {l.MinLevel}-{(l.MaxLevel == int.MaxValue ? "any" : l.MaxLevel.ToString())}");
            if (Use is ItemUse use)
                lines.Add($"use: \"{use.Title}\" ({use.ActionPoints} AP, {use.Milliseconds / 1000.0:0.#} s{(use.Consumed ? ", used up" : "")}) → "
                    + (use.Script != null ? $"script {use.Script}" + (use.Parameters.Count > 0 ? " (" + string.Join(", ", use.Parameters.Select(p => $"{p.Key} {p.Value}")) + ")" : "")
                       : string.Join("; ", use.Jobs.Select(j => new TriggerLogic(Game).Describe(j)))));
            foreach (var a in Abilities) lines.Add("grants: " + (ItemAbilities.All(Game).TryGetValue(a, out var info) ? info.ToString() : a + " (unknown to the game)"));
            return lines;
        }

        private void RequireWeapon(string what)
        {
            if (!IsWeapon) throw new InvalidOperationException($"{what} is for weapons; {Name} is a {Tag}");
        }

        private int WeaponInt(string key) => IsWeapon ? Convert.ToInt32(Definition.Get(key) ?? 0) : 0;
        private double WeaponDouble(string key) => IsWeapon ? Convert.ToDouble(Definition.Get(key) ?? 0.0) : 0;

        private void SetWeapon(string key, double value)
        {
            RequireWeapon(key);
            SetNumber(key, value);
        }

        /// <summary>Sets a numeric field in its own type (int, float, double, or nullable of these).</summary>
        private void SetNumber(string key, double value)
        {
            var slot = Data.Field(Definition.GetType(), key);
            var type = Nullable.GetUnderlyingType(slot.FieldType) ?? slot.FieldType;
            slot.SetValue(Definition, Convert.ChangeType(value, type, CultureInfo.InvariantCulture));
        }

        private static object ParseEnum(Type type, string value, string what)
        {
            var name = Enum.GetNames(type).FirstOrDefault(n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"no {what} '{value}' (one of {string.Join(", ", Enum.GetNames(type))})");
            return Enum.Parse(type, name);
        }
    }

    /// <summary>
    /// A campaign's own items: data\Rules\Items\Custom\&lt;campaign&gt;\&lt;id&gt;.item (library path Custom\&lt;campaign&gt;\&lt;id&gt;,
    /// which the plugin's item loader finds) and an icon each, data\icons\Custom\&lt;campaign&gt;\&lt;id&gt;.xnb (one 33×33 picture;
    /// the item's icon is "Custom\&lt;campaign&gt;\&lt;id&gt;.0").
    /// </summary>
    public static class CampaignItems
    {
        public const int IconSize = 33;

        public static string Campaign(string campaignFolder) => Path.GetFileName(Path.GetFullPath(campaignFolder).TrimEnd('\\'));
        public static string LibraryPath(string campaign, string id) => $@"Custom\{campaign}\{id}";
        public static string File(string campaignFolder, string id)
            => Path.Combine(campaignFolder, "data", ItemDefinition.Folder, LibraryPath(Campaign(campaignFolder), id) + ".item");
        public static string Folder(string campaignFolder) => Path.Combine(campaignFolder, "data", ItemDefinition.Folder, "Custom", Campaign(campaignFolder));
        public static string IconName(string campaign, string id) => $@"Custom\{campaign}\{id}.0";
        public static string IconFile(string campaignFolder, string id)
            => Path.Combine(campaignFolder, @"data\icons\Custom", Campaign(campaignFolder), id + ".xnb");

        /// <summary>The ids of a campaign's items.</summary>
        public static List<string> Ids(string campaignFolder)
        {
            var folder = Folder(campaignFolder);
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.item").Select(Path.GetFileNameWithoutExtension).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
        }

        /// <summary>A new item made from a game item (or another campaign item): a copy with the campaign's library path, a
        /// code of its own (&lt;campaign&gt;_&lt;id&gt;, letters and digits) and the given name. Not saved yet.</summary>
        public static ItemDefinition Make(GameRuntime game, string campaignFolder, string id, string likePath, string name)
        {
            if (!CampaignAssets.IsValidId(id)) throw new ArgumentException($"item id '{id}': letters, digits, _ and - only");
            var like = Items.DefinitionFile(game, likePath) ?? throw new ArgumentException($"no item '{likePath}' to copy (ctool items <filter> lists them)");
            var item = ItemDefinition.Open(game, like).Copy();
            item.Code = Code(Campaign(campaignFolder), id);
            item.Name = name;
            return item;
        }

        /// <summary>The code "has item" and "take item" match: the campaign and the id, letters and digits only, lower case.</summary>
        public static string Code(string campaign, string id)
            => new string((campaign + "_" + id).Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray()).ToLowerInvariant();

        /// <summary>Saves an item and registers it, so the tools (stores, NPC gear, containers, give-item jobs) can make it.</summary>
        public static void Save(GameRuntime game, string campaignFolder, string id, ItemDefinition item)
        {
            var file = File(campaignFolder, id);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            item.Save(file);
            Items.Register(game, LibraryPath(Campaign(campaignFolder), id), file);
        }

        /// <summary>Deletes an item and its icon.</summary>
        public static void Delete(GameRuntime game, string campaignFolder, string id)
        {
            foreach (var f in new[] { File(campaignFolder, id), IconFile(campaignFolder, id) })
                if (System.IO.File.Exists(f)) System.IO.File.Delete(f);
            Items.Forget(LibraryPath(Campaign(campaignFolder), id));
        }

        /// <summary>Makes the icon from a picture: scaled to fit 33×33 (kept in proportion, centred, smooth when shrinking),
        /// written as a 35×35 texture with the picture at 1,1 as the game's icon sheets lay them out. Returns the icon name.</summary>
        public static string SaveIcon(string campaignFolder, string id, string pictureFile)
        {
            SaveIconTexture(IconFile(campaignFolder, id), pictureFile);
            return IconName(Campaign(campaignFolder), id);
        }

        /// <summary>A picture fitted into 33×33, written as a one-icon sheet (35×35, the picture at 1,1).</summary>
        internal static void SaveIconTexture(string file, string pictureFile)
        {
            var icon = FitIcon(CampaignAssets.LoadImage(pictureFile));
            var sheet = new uint[(IconSize + 2) * (IconSize + 2)];
            for (int y = 0; y < IconSize; y++)
                for (int x = 0; x < IconSize; x++)
                    sheet[(y + 1) * (IconSize + 2) + x + 1] = icon[y * IconSize + x];
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Xnb.WriteTexture(file, IconSize + 2, IconSize + 2, sheet);
        }

        /// <summary>A picture fitted into 33×33 premultiplied pixels: box-filtered when shrinking, nearest when enlarging (pixel art).</summary>
        internal static uint[] FitIcon(Texture source)
        {
            double scale = Math.Min((double)IconSize / source.Width, (double)IconSize / source.Height);
            int w = Math.Max(1, (int)Math.Round(source.Width * scale)), h = Math.Max(1, (int)Math.Round(source.Height * scale));
            int ox = (IconSize - w) / 2, oy = (IconSize - h) / 2;
            var result = new uint[IconSize * IconSize];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int x0 = (int)(x / scale), y0 = (int)(y / scale);
                    int x1 = Math.Max(x0 + 1, Math.Min(source.Width, (int)((x + 1) / scale)));
                    int y1 = Math.Max(y0 + 1, Math.Min(source.Height, (int)((y + 1) / scale)));
                    long r = 0, g = 0, b = 0, a = 0, n = 0;
                    for (int sy = y0; sy < y1 && sy < source.Height; sy++)
                        for (int sx = x0; sx < x1 && sx < source.Width; sx++)
                        {
                            uint p = source.Pixels[sy * source.Width + sx];
                            r += p & 0xFF; g += (p >> 8) & 0xFF; b += (p >> 16) & 0xFF; a += p >> 24; n++;
                        }
                    if (n == 0) continue;
                    result[(y + oy) * IconSize + x + ox] = (uint)(r / n) | ((uint)(g / n) << 8) | ((uint)(b / n) << 16) | ((uint)(a / n) << 24);
                }
            return result;
        }

        /// <summary>Icons the game composes in code, with no picture of their own: crafted weapons' frames and parts
        /// ("pistol.1.frame", "crossbow.2.parts") and bullets ("Ammo.Caliber_9_Std").</summary>
        public static bool IsComposedIcon(string icon)
            => icon != null && (icon.EndsWith(".frame", StringComparison.OrdinalIgnoreCase) || icon.EndsWith(".parts", StringComparison.OrdinalIgnoreCase)
                || icon.StartsWith("Ammo.Caliber_", StringComparison.OrdinalIgnoreCase));

        private static readonly Dictionary<string, Dictionary<string, List<(string Texture, int X, int Y, float Alpha)>>> IconSets
            = new Dictionary<string, Dictionary<string, List<(string, int, int, float)>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The game's named icons (data\icons\icons.iconset, tag ISD: ID:N name → layers IPD: IPD:TN texture in data\icons,
        /// IPD:P cell, IPD:A alpha), e.g. "Weapon.RollingPin". The game looks a name up there first, then reads "sheet.index".</summary>
        public static Dictionary<string, List<(string Texture, int X, int Y, float Alpha)>> NamedIcons(GameRuntime game)
        {
            lock (IconSets)
            {
                if (IconSets.TryGetValue(game.DataDirectory, out var cached)) return cached;
                var result = new Dictionary<string, List<(string, int, int, float)>>(StringComparer.OrdinalIgnoreCase);
                var file = Path.Combine(game.DataDirectory, @"Icons\Icons.iconSet");
                if (System.IO.File.Exists(file))
                    foreach (var icon in ((IEnumerable)game.Read(file, "ISD").Get("ISD:I")).Cast<object>())
                    {
                        var layers = ((IEnumerable)icon.Get("ID:P") ?? new object[0]).Cast<object>().Select(l =>
                        {
                            var point = (Microsoft.Xna.Framework.Point)l.Get("IPD:P");
                            return ((string)l.Get("IPD:TN"), point.X, point.Y, Convert.ToSingle(l.Get("IPD:A")));
                        }).ToList();
                        if (icon.Get("ID:N") is string name) result[name] = layers;
                    }
                return IconSets[game.DataDirectory] = result;
            }
        }

        /// <summary>An item's icon as a 33×33 texture, from the campaign's icons or the game's sheets (null when there is none):
        /// a named icon of the game's icon set (its layers drawn in order), or "sheet.index".</summary>
        public static Texture IconPicture(GameRuntime game, IEnumerable<string> campaignFolders, string icon)
        {
            if (string.IsNullOrEmpty(icon)) return null;
            foreach (var campaignFolder in campaignFolders ?? Enumerable.Empty<string>())
                if (CampaignIcons.Read(game, campaignFolder).TryGetValue(icon, out var own))
                {
                    var layer = ((IEnumerable)own.Get("ID:P")).Cast<object>().FirstOrDefault();
                    var point = layer == null ? default(Microsoft.Xna.Framework.Point) : (Microsoft.Xna.Framework.Point)layer.Get("IPD:P");
                    var cell = layer == null ? null : Cell(game, campaignFolders, "icons\\" + layer.Get("IPD:TN") + ".xnb", point.X + point.Y * 10);
                    return cell == null ? null : new Texture { Width = IconSize, Height = IconSize, Pixels = cell };
                }
            if (NamedIcons(game).TryGetValue(icon, out var layers))
            {
                var picture = new Texture { Width = IconSize, Height = IconSize, Pixels = new uint[IconSize * IconSize] };
                foreach (var (texture, cx, cy, alpha) in layers)
                {
                    var cell = Cell(game, campaignFolders, "icons\\" + texture + ".xnb", cx + cy * 10);
                    if (cell == null) return null;
                    for (int i = 0; i < cell.Length; i++)
                    {
                        // Premultiplied "over", the layer scaled by its alpha.
                        uint s = cell[i], d = picture.Pixels[i];
                        float a = (s >> 24) / 255f * alpha;
                        uint Ch(int shift) => (uint)Math.Min(255, Math.Round(((s >> shift) & 0xFF) * alpha + ((d >> shift) & 0xFF) * (1 - a)));
                        picture.Pixels[i] = Ch(0) | (Ch(8) << 8) | (Ch(16) << 16) | (Ch(24) << 24);
                    }
                }
                return picture;
            }
            var folder = "icons\\";
            if (icon[0] == '&') { icon = icon.Substring(1); folder = "gui\\icons\\"; }
            var dot = icon.LastIndexOf('.');
            if (dot < 0 || !int.TryParse(icon.Substring(dot + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)) return null;
            var pixels = Cell(game, campaignFolders, folder + icon.Substring(0, dot) + ".xnb", index);
            return pixels == null ? null : new Texture { Width = IconSize, Height = IconSize, Pixels = pixels };
        }

        private static readonly Dictionary<string, (DateTime, int, int, Microsoft.Xna.Framework.Color[])> Sheets = new Dictionary<string, (DateTime, int, int, Microsoft.Xna.Framework.Color[])>(StringComparer.OrdinalIgnoreCase);

        /// <summary>An icon sheet's pixels, read once (again when the file changes): item lists draw hundreds of icons.</summary>
        private static (int, int, Microsoft.Xna.Framework.Color[]) Sheet(string file)
        {
            var time = System.IO.File.GetLastWriteTimeUtc(file);
            lock (Sheets)
                if (Sheets.TryGetValue(file, out var c) && c.Item1 == time) return (c.Item2, c.Item3, c.Item4);
            var (w, h, pixels) = Xnb.ReadTexture(file);
            lock (Sheets) Sheets[file] = (time, w, h, pixels);
            return (w, h, pixels);
        }

        /// <summary>Picture <paramref name="index"/> of an icon sheet (10 per row, 33×33, 1-pixel borders), or null.</summary>
        private static uint[] Cell(GameRuntime game, IEnumerable<string> campaignFolders, string sheet, int index)
        {
            var file = (campaignFolders ?? Enumerable.Empty<string>()).Select(c => Path.Combine(c, "data", sheet)).FirstOrDefault(System.IO.File.Exists)
                ?? Path.Combine(game.DataDirectory, sheet);
            if (!System.IO.File.Exists(file)) return null;
            var (w, h, pixels) = Sheet(file);
            int left = (index % 10) * (IconSize + 1) + 1, top = (index / 10) * (IconSize + 1) + 1;
            if (left + IconSize > w || top + IconSize > h) return null;
            var result = new uint[IconSize * IconSize];
            for (int y = 0; y < IconSize; y++)
                for (int x = 0; x < IconSize; x++)
                    result[y * IconSize + x] = pixels[(top + y) * w + left + x].PackedValue;
            return result;
        }
    }
}

namespace Underrail.Campaign.Core
{
    /// <summary>What the game's own items use, to pick from: on-hit effect names (HitEffectReference names are looked up by the
    /// game's code; only those its weapons use are known to work).</summary>
    public static class ItemCatalog
    {
        private static readonly Dictionary<string, SortedDictionary<string, List<string>>> HitEffectCache = new Dictionary<string, SortedDictionary<string, List<string>>>();

        /// <summary>Every on-hit effect name on the game's weapons → the weapons (names) that have it.</summary>
        public static SortedDictionary<string, List<string>> HitEffects(GameRuntime game)
        {
            lock (HitEffectCache)
            {
                if (HitEffectCache.TryGetValue(game.DataDirectory, out var cached)) return cached;
                var files = Directory.GetFiles(Path.Combine(game.DataDirectory, ItemDefinition.Folder), "*.item", SearchOption.AllDirectories);
                var found = new System.Collections.Concurrent.ConcurrentBag<(string effect, string item)>();
                System.Threading.Tasks.Parallel.ForEach(files, f =>
                {
                    try
                    {
                        var item = ItemDefinition.Open(game, f);
                        if (!item.IsWeapon) return;
                        foreach (var h in item.OnHit) if (!string.IsNullOrEmpty(h.Name)) found.Add((h.Name, item.Name));
                    }
                    catch (Exception) { }
                });
                var result = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in found.GroupBy(x => x.effect, StringComparer.OrdinalIgnoreCase))
                    result[g.Key] = g.Select(x => x.item).Distinct().OrderBy(n => n).ToList();
                return HitEffectCache[game.DataDirectory] = result;
            }
        }
    }
}

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// A campaign's named icons: data\icons\campaign.iconset (the game's icon set format, ISD: entries ID with ID:N name, ID:S
    /// size, ID:P layers IPD: IPD:TN texture under data\Icons, IPD:P cell, IPD:A alpha), one picture each in
    /// data\icons\Custom\&lt;campaign&gt;\named\&lt;name&gt;.xnb. The plugin adds them to the game's icon set, so an ability's technical
    /// name ("ThreadBotFlamethrowerAttack") or a status icon gets a picture.
    /// </summary>
    public static class CampaignIcons
    {
        public const string RelativeFile = @"data\icons\campaign.iconset";

        public static string File(string campaignFolder) => Path.Combine(campaignFolder, RelativeFile);

        /// <summary>The campaign's named icons (name → its entry), empty when it has none.</summary>
        public static Dictionary<string, object> Read(GameRuntime game, string campaignFolder)
        {
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var file = File(campaignFolder);
            if (!System.IO.File.Exists(file)) return result;
            foreach (var e in ((IEnumerable)game.Read(file, "ISD").Get("ISD:I") ?? new object[0]).Cast<object>())
                if (e.Get("ID:N") is string n) result[n] = e;
            return result;
        }

        /// <summary>Adds (or replaces) a named icon from a picture (fitted into 33×33).</summary>
        public static void Add(GameRuntime game, string campaignFolder, string name, string pictureFile)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0 && !name.Contains(":"))
                throw new ArgumentException($"icon name '{name}'");
            var safe = new string(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' ? c : '_').ToArray());
            var texture = $@"Custom\{CampaignItems.Campaign(campaignFolder)}\named\{safe}";
            CampaignItems.SaveIconTexture(Path.Combine(campaignFolder, @"data\icons", texture + ".xnb"), pictureFile);

            // The game's own icon set gives the types: its root, an entry with one layer, cloned and changed.
            var gameSet = game.Read(Path.Combine(game.DataDirectory, @"Icons\Icons.iconSet"), "ISD");
            var template = ((IEnumerable)gameSet.Get("ISD:I")).Cast<object>().First(e => ((IEnumerable)e.Get("ID:P")).Cast<object>().Count() == 1);
            var entry = game.Clone(template, "ID");
            entry.Set("ID:N", name);
            var layer = ((IEnumerable)entry.Get("ID:P")).Cast<object>().Single();
            layer.Set("IPD:TN", texture);
            layer.Set("IPD:P", new Microsoft.Xna.Framework.Point(0, 0));
            layer.Set("IPD:A", 1f);

            var file = File(campaignFolder);
            var set = System.IO.File.Exists(file) ? game.Read(file, "ISD") : game.Clone(gameSet, "ISD");
            var list = (IList)set.Get("ISD:I");
            if (!System.IO.File.Exists(file)) list.Clear();
            foreach (var old in list.Cast<object>().Where(e => string.Equals(e.Get("ID:N") as string, name, StringComparison.OrdinalIgnoreCase)).ToList()) list.Remove(old);
            list.Add(entry);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            game.Write(file, "ISD", set, compressed: true);
        }
    }
}
