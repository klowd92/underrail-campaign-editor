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
            var source = CampaignAssets.LoadImage(pictureFile);
            var icon = FitIcon(source);
            var sheet = new uint[(IconSize + 2) * (IconSize + 2)];
            for (int y = 0; y < IconSize; y++)
                for (int x = 0; x < IconSize; x++)
                    sheet[(y + 1) * (IconSize + 2) + x + 1] = icon[y * IconSize + x];
            var file = IconFile(campaignFolder, id);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Xnb.WriteTexture(file, IconSize + 2, IconSize + 2, sheet);
            return IconName(Campaign(campaignFolder), id);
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
