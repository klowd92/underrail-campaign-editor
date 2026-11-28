using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    /// <summary>One number or choice of an effect: its serialization key (MSFE:V), the real property name when one survived
    /// (WeaponSpeedModification), and its type (int, float, double, bool, string, an enum such as DamageType).</summary>
    public sealed class EffectParameter
    {
        public string Key;
        public string RealName;
        public FieldInfo Field;
        public Type Type => Field.FieldType;
        /// <summary>What the description names it: the real name in camelCase, else the key's last part (V, SN...).</summary>
        public string Name;
        /// <summary>Numbers, yes/no, text and enums can be set; lists and sets are kept as copied.</summary>
        public bool Editable
        {
            get
            {
                var t = Nullable.GetUnderlyingType(Type) ?? Type;
                return t.IsPrimitive || t.IsEnum || t == typeof(string);
            }
        }
        public string TypeName
        {
            get
            {
                var t = Nullable.GetUnderlyingType(Type) ?? Type;
                if (t.IsEnum) return string.Join("|", Enum.GetNames(t).Take(12)) + (Enum.GetNames(t).Length > 12 ? "|..." : "");
                if (t == typeof(int) || t == typeof(long) || t == typeof(short)) return "whole number";
                if (t == typeof(float) || t == typeof(double)) return "number";
                if (t == typeof(bool)) return "true|false";
                if (t == typeof(string)) return "text";
                return "(kept)";
            }
        }
        public override string ToString() => $"{Name} ({TypeName})";
    }

    /// <summary>A kind of static effect (an effect class with a serialization tag: MSFE1 skill bonus, DE1 night vision...),
    /// what can be set on it, and how the game's items use it.</summary>
    public sealed class EffectKind
    {
        public string Tag;
        public Type Type;
        public List<EffectParameter> Parameters = new List<EffectParameter>();
        /// <summary>Tooltip lines of this kind on the game's items, with the item (e.g. "+15 Persuasion — JKK Tactical Vest").</summary>
        public List<string> Examples = new List<string>();
        public int Uses;
        /// <summary>One of the game's own effects of this kind (without a condition when there is one): new effects start as a copy.</summary>
        public object Sample;
        /// <summary>A parameter by its name, key or real name; "value" also names a parameter keyed ...:V when that is the only one.</summary>
        public EffectParameter Parameter(string name)
            => Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.RealName, name, StringComparison.OrdinalIgnoreCase))
               ?? (string.Equals(name, "value", StringComparison.OrdinalIgnoreCase) && Parameters.Count(p => p.Key.EndsWith(":V")) == 1 ? Parameters.First(p => p.Key.EndsWith(":V")) : null);
        public override string ToString() => Tag;
    }

    /// <summary>An effect on an item, in words (the game's own tooltip line) and its numbers.</summary>
    public sealed class ItemEffect
    {
        public object Effect;
        public EffectKind Kind;
        public string Words;
        public Dictionary<string, string> Values = new Dictionary<string, string>();
        public override string ToString() => $"{Words} [{Kind.Tag}{(Values.Count > 0 ? " " + string.Join(", ", Values.Select(v => $"{v.Key} {v.Value}")) : "")}]";
    }

    /// <summary>
    /// Static effects: what equipping an item does (EI:SE, the game's List of the effect base class, legacy name _StaticEffects).
    /// Each effect class has a serialization tag and a public constructor without arguments; its numbers are the fields its
    /// GetObjectData writes (beyond the base's SE2:P priority, SE2:C condition, SE2:V visibility). The game writes the tooltip
    /// line in the class's ToString (a real name), so the tools describe effects in the game's words. Kinds the game's items
    /// use are listed with examples (<c>ctool effects</c>); every tagged effect class can be made.
    /// </summary>
    public static class StaticEffects
    {
        private static readonly Dictionary<string, Dictionary<string, EffectKind>> KindCache = new Dictionary<string, Dictionary<string, EffectKind>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The effect base class: the element type of the equippable item's EI:SE list.</summary>
        public static Type BaseType(GameRuntime game) => Data.Field(game.TypeForTag("EI"), "EI:SE").FieldType.GetGenericArguments()[0];

        /// <summary>Every kind of static effect, by tag, with its parameters and (for those the game's items use) examples.</summary>
        public static Dictionary<string, EffectKind> Kinds(GameRuntime game)
        {
            lock (KindCache)
            {
                if (KindCache.TryGetValue(game.DataDirectory, out var cached)) return cached;
                var baseType = BaseType(game);
                var result = new Dictionary<string, EffectKind>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in game.Assembly.GetTypes().Where(t => !t.IsAbstract && baseType.IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null))
                {
                    var tag = Data.TagOf(game, t);
                    if (tag == null) continue;
                    var kind = new EffectKind { Tag = tag, Type = t };
                    var chain = new List<Type>();
                    for (var c = t; c != null && c != baseType; c = c.BaseType) chain.Insert(0, c);
                    foreach (var c in chain)
                        foreach (var (key, field) in Il.KeyedFields(c))
                        {
                            if (kind.Parameters.Any(p => p.Key == key)) continue;
                            var real = Il.PropertyReading(t, field);
                            var name = real != null ? char.ToLowerInvariant(real.Name[0]) + real.Name.Substring(1) : key.Substring(key.IndexOf(':') + 1);
                            kind.Parameters.Add(new EffectParameter { Key = key, Field = field, RealName = real?.Name, Name = name });
                        }
                    result[tag] = kind;
                }
                // How the game's items use them.
                var files = Directory.GetFiles(Path.Combine(game.DataDirectory, ItemDefinition.Folder), "*.item", SearchOption.AllDirectories);
                var found = new System.Collections.Concurrent.ConcurrentBag<(string tag, string words, string item, object effect)>();
                System.Threading.Tasks.Parallel.ForEach(files, f =>
                {
                    try
                    {
                        var item = ItemDefinition.Open(game, f);
                        foreach (var e in On(item.Definition)) found.Add((Data.TagOf(game, e.GetType()), Words(e), item.Name, e));
                    }
                    catch (Exception) { }
                });
                foreach (var g in found.Where(x => x.tag != null && result.ContainsKey(x.tag)).GroupBy(x => x.tag))
                {
                    var kind = result[g.Key];
                    kind.Uses = g.Count();
                    kind.Sample = g.Select(x => x.effect).OrderBy(x => x.Get("SE2:C") == null ? 0 : 1).First();
                    kind.Examples = g.GroupBy(x => x.words).OrderByDescending(x => x.Count()).Take(4)
                        .Select(x => $"{x.Key} — {string.Join(", ", x.Select(y => y.item).Distinct().Take(2))}").ToList();
                }
                return KindCache[game.DataDirectory] = result;
            }
        }

        /// <summary>The effects list of an item definition (empty for items that aren't equippable).</summary>
        internal static IList On(object definition)
        {
            try { return definition.Get("EI:SE") as IList ?? new object[0]; }
            catch (MissingMemberException) { return new object[0]; }
        }

        /// <summary>The game's tooltip line for an effect (its ToString), e.g. "+15 Persuasion".</summary>
        public static string Words(object effect)
        {
            try { return effect.ToString(); }
            catch (Exception ex) { return $"({effect.GetType().Name}: {ex.GetBaseException().Message})"; }
        }

        public static ItemEffect Describe(GameRuntime game, object effect)
        {
            var tag = Data.TagOf(game, effect.GetType());
            var kind = tag != null && Kinds(game).TryGetValue(tag, out var k) ? k : new EffectKind { Tag = tag ?? effect.GetType().Name, Type = effect.GetType() };
            var result = new ItemEffect { Effect = effect, Kind = kind, Words = Words(effect) };
            foreach (var p in kind.Parameters)
            {
                var v = p.Field.GetValue(effect);
                result.Values[p.Name] = v == null ? "none" : v is IEnumerable e && !(v is string) ? "[" + string.Join(", ", e.Cast<object>()) + "]"
                    : Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return result;
        }

        /// <summary>A new effect of a kind (tag), its parameters set by name (camelCase real name, key, or key's last part).</summary>
        public static object Make(GameRuntime game, string tag, IDictionary<string, object> values)
        {
            if (!Kinds(game).TryGetValue(tag ?? "", out var kind))
                throw new ArgumentException($"no effect kind '{tag}' (ctool effects lists them)");
            object effect;
            if (kind.Sample != null)
            {
                // A copy of the game's own (its lists and defaults as the game makes them), without its condition.
                effect = game.Clone(kind.Sample, kind.Tag);
                effect.Set("SE2:C", null);
                effect.Set("SE2:V", false);
            }
            else effect = Activator.CreateInstance(kind.Type);
            foreach (var kv in values ?? new Dictionary<string, object>())
                Set(kind, effect, kv.Key, kv.Value);
            return effect;
        }

        /// <summary>Sets one parameter of an effect, converting the value to the field's type.</summary>
        public static void Set(EffectKind kind, object effect, string name, object value)
        {
            var p = kind.Parameter(name) ?? throw new ArgumentException($"effect {kind.Tag} has no '{name}' (it has: {string.Join(", ", kind.Parameters.Select(x => x.Name))})");
            if (!p.Editable) throw new ArgumentException($"effect {kind.Tag}: '{p.Name}' is a {p.Type.Name}, kept as copied; it can't be set here");
            var t = Nullable.GetUnderlyingType(p.Type) ?? p.Type;
            object converted;
            if (value == null) converted = Nullable.GetUnderlyingType(p.Type) != null || !p.Type.IsValueType ? null : throw new ArgumentException($"effect {kind.Tag}: '{p.Name}' needs a value");
            else if (t.IsEnum)
            {
                var text = Convert.ToString(value, CultureInfo.InvariantCulture);
                var n = Enum.GetNames(t).FirstOrDefault(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"effect {kind.Tag}: '{p.Name}' is one of {string.Join(", ", Enum.GetNames(t))}, not '{text}'");
                converted = Enum.Parse(t, n);
            }
            else
            {
                try { converted = Convert.ChangeType(value, t, CultureInfo.InvariantCulture); }
                catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is OverflowException)
                { throw new ArgumentException($"effect {kind.Tag}: '{p.Name}' is a {p.TypeName}, not '{value}'"); }
            }
            p.Field.SetValue(effect, converted);
        }

    }
}

namespace Underrail.Campaign.Core
{
    /// <summary>A capability an item can grant (a special attack or use: "Chainsaw", "cleave", "ThreadBotFlamethrowerAttack").</summary>
    public sealed class AbilityInfo
    {
        public string Name;          // the registry name items use (EI:QC → CR:CFTN), case as the attribute has it
        public string Title;         // the game's display name (LocalizedName / Name)
        public Type Type;
        public List<string> GrantedBy = new List<string>();   // game items naming it
        public override string ToString() => Title != null && !string.Equals(Title, Name, StringComparison.OrdinalIgnoreCase) ? $"{Name} ({Title})" : Name;
    }

    /// <summary>
    /// Capabilities: the game's registry maps a lower-case name to an instance of every capability class (base type: the type of the
    /// real-named property Value of the capability reference, tag CR) that carries the one-string name attribute. Equippable items
    /// grant them through EI:QC, a list of capability references (CR:CFTN the name): weapons their special attacks (Chainsaw,
    /// cleave), tokens the Dreadnought's (ShootDreadnoughtRocket), bolts their shots, consumables their use. The tools rebuild
    /// the registry the same way (the game's needs a service they don't run).
    /// </summary>
    public static class ItemAbilities
    {
        private static readonly Dictionary<string, Dictionary<string, AbilityInfo>> Cache = new Dictionary<string, Dictionary<string, AbilityInfo>>(StringComparer.OrdinalIgnoreCase);

        public static Type CapabilityType(GameRuntime game) => Data.Property(game.TypeForTag("CR"), "Value").PropertyType;

        /// <summary>Every capability by name (case-insensitive), with the game's items that grant it.</summary>
        public static Dictionary<string, AbilityInfo> All(GameRuntime game)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(game.DataDirectory, out var cached)) return cached;
                var baseType = CapabilityType(game);
                var result = new Dictionary<string, AbilityInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in game.Assembly.GetTypes().Where(t => !t.IsAbstract && baseType.IsAssignableFrom(t)))
                {
                    var name = t.GetCustomAttributesData().Where(a => a.AttributeType.Assembly == game.Assembly && a.ConstructorArguments.Count == 1 && a.ConstructorArguments[0].Value is string)
                        .Select(a => (string)a.ConstructorArguments[0].Value).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s) && !IsTagOf(game, s, t));
                    if (name == null) continue;
                    string title = null;
                    try
                    {
                        if (t.GetConstructor(Type.EmptyTypes) is ConstructorInfo c)
                        {
                            var instance = c.Invoke(null);
                            try { title = instance.Prop("LocalizedName") as string; } catch (Exception) { }
                            if (string.IsNullOrEmpty(title)) try { title = instance.Prop("Name") as string; } catch (Exception) { }
                        }
                    }
                    catch (Exception) { }
                    result[name] = new AbilityInfo { Name = name, Title = title, Type = t };
                }
                var files = Directory.GetFiles(Path.Combine(game.DataDirectory, ItemDefinition.Folder), "*.item", SearchOption.AllDirectories);
                var found = new System.Collections.Concurrent.ConcurrentBag<(string ability, string item)>();
                System.Threading.Tasks.Parallel.ForEach(files, f =>
                {
                    try
                    {
                        var item = ItemDefinition.Open(game, f);
                        foreach (var a in item.Abilities) found.Add((a, item.Name));
                    }
                    catch (Exception) { }
                });
                foreach (var g in found.GroupBy(x => x.ability, StringComparer.OrdinalIgnoreCase))
                    if (result.TryGetValue(g.Key, out var info)) info.GrantedBy = g.Select(x => x.item).Distinct().OrderBy(x => x).ToList();
                return Cache[game.DataDirectory] = result;
            }
        }

        /// <summary>Whether <paramref name="s"/> is <paramref name="t"/>'s serialization tag (not its capability name).</summary>
        private static bool IsTagOf(GameRuntime game, string s, Type t)
        {
            try { return game.TypeForTag(s) == t; }
            catch (Exception) { return false; }   // the binder throws a plain Exception for unknown tags
        }

        /// <summary>A capability reference (CR) naming an ability: the game's own constructor (string).</summary>
        internal static object Reference(GameRuntime game, string name)
        {
            var cr = game.TypeForTag("CR");
            var make = cr.GetConstructor(new[] { typeof(string) }) ?? throw new MissingMethodException("capability reference constructor (string)");
            return make.Invoke(new object[] { name });
        }
    }
}
