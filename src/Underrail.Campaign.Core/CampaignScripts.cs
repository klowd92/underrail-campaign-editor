using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// The campaign plugin's scripts: general building blocks campaigns configure with data. The game runs named scripts from a
    /// static registry (name → delegate (entity, entity, Dictionary&lt;string, object&gt;)): the XJL job, an item's usage job
    /// (UsageJob, script name and parameters) and a status effect's applied/expired/removed action (whose job lookup falls back
    /// to the registry) all call them. The plugin adds these names; without it they do nothing, and saves hold only game types.
    /// This file is compiled into the tools and the plugin: the names, the parameters, and every link into the game's code the
    /// scripts use (<see cref="ScriptLinks"/>), which <c>ctool bindings</c> checks offline.
    /// </summary>
    public static class CampaignScripts
    {
        /// <summary>The scripts' names start with the mod's id (UnderRailWorks' rule for named scripts). Campaigns made before
        /// Dec 2026 name them with <see cref="LegacyPrefix"/> ("Campaign.Buff"): both loaders add those names too.</summary>
        public const string Prefix = "CampaignRuntime.";
        public const string LegacyPrefix = "Campaign.";
        /// <summary>A status effect (the game's generic food effect, F09) with the given static effects: for minutes, or until
        /// removed (0). Toggle: using it again removes it.</summary>
        public const string Buff = "CampaignRuntime.Buff";
        public const string RemoveBuff = "CampaignRuntime.RemoveBuff";
        /// <summary>Mount (or, when riding, dismount): the look becomes another body, a riding buff applies; one fuel item buys
        /// some minutes of riding, then the next is used up, and without fuel the rider gets off.</summary>
        public const string Mount = "CampaignRuntime.Mount";
        /// <summary>The riding buff's expiry action: refuel or dismount. (A status effect's actions run through the creature
        /// aspect's private void (string, status effect, context), which looks up action types, not scripts: the plugin patches it
        /// so names starting with the prefix run here.)</summary>
        public const string MountExpired = "CampaignRuntime.MountExpired";
        /// <summary>The riding buff's removal action: the old look back.</summary>
        public const string MountRemoved = "CampaignRuntime.MountRemoved";

        public static readonly string[] All = { Buff, RemoveBuff, Mount, MountExpired, MountRemoved };
        /// <summary>The names campaigns made before Dec 2026 use (Campaign.Buff...), each the same script as its new name.</summary>
        public static readonly string[] Legacy = All.Select(n => LegacyPrefix + n.Substring(Prefix.Length)).ToArray();
        /// <summary>Every name the loaders add: the current ones and the old ones.</summary>
        public static readonly string[] Registered = All.Concat(Legacy).ToArray();
        /// <summary>A script name as the current one (Campaign.Buff → CampaignRuntime.Buff); others as they are.</summary>
        public static string Canonical(string name)
            => name != null && name.StartsWith(LegacyPrefix, StringComparison.Ordinal) && !name.StartsWith(Prefix, StringComparison.Ordinal)
                ? Prefix + name.Substring(LegacyPrefix.Length) : name;
        /// <summary>Whether a name is one of the campaign scripts, by either prefix.</summary>
        public static bool IsCampaignScript(string name)
            => name != null && (name.StartsWith(Prefix, StringComparison.Ordinal) || name.StartsWith(LegacyPrefix, StringComparison.Ordinal));

        // Parameters (the usage job's property collection; effects as effect0, effect1, ...: game effect objects).
        public const string Name = "name", Code = "code", Icon = "icon", Minutes = "minutes", Description = "description", Toggle = "toggle",
            EffectPrefix = "effect", Look = "look", LookSprites = "lookSprites", Fuel = "fuel", MinutesPerFuel = "minutesPerFuel";

        /// <summary>A weapon's definition property: its own attacks (Attack, Burst, Aimed Shot...) are off while it is in the active
        /// hand; only the abilities it grants fire it (a flamer's flame).</summary>
        public const string OwnAttacksOff = "CampaignOwnAttacksOff";

        /// <summary>Buff codes are prefixed so they never collide with the game's (food, "Dreadnought Piloting").</summary>
        public static string BuffCode(string code) => "campaign." + code;

        /// <summary>The rider's state, in the character's custom properties.</summary>
        public const string MountState = "CampaignMount";
    }

    /// <summary>
    /// Every link into the game's code the plugin's scripts use, found by serialization tag, real name or a unique signature.
    /// Each throws when it doesn't find exactly one match, naming what it looked for.
    /// </summary>
    public sealed class ScriptLinks
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private const BindingFlags Inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        public ScriptLinks(Assembly game, Func<string, Type> tag)
        {
            var types = SafeTypes(game);

            // The named-script registry: a static class with a static Dictionary<string, D> and a static (string) → D lookup,
            // D a delegate (X, X, Dictionary<string, object>).
            bool IsScript(Type d) => typeof(Delegate).IsAssignableFrom(d) && d.GetMethod("Invoke") is MethodInfo inv && inv.ReturnType == typeof(void)
                && inv.GetParameters().Length == 3 && inv.GetParameters()[2].ParameterType == typeof(Dictionary<string, object>)
                && inv.GetParameters()[0].ParameterType == inv.GetParameters()[1].ParameterType;
            var lookups = types.Where(t => t.IsAbstract && t.IsSealed).SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(m => IsScript(m.ReturnType) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(string) })).ToList();
            ScriptLookup = One(lookups, "the named-script lookup: a static (string) → delegate (X, X, Dictionary<string, object>)");
            ScriptDelegate = ScriptLookup.ReturnType;
            ScriptTable = One(ScriptLookup.DeclaringType.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                .Where(f => f.FieldType == typeof(Dictionary<,>).MakeGenericType(typeof(string), ScriptDelegate)), "the named-script table");

            // Status effects: the generic food effect F09, constructor (code, name, icon, effects[], dynamic effects[], description, minutes).
            Buff = tag("F09");
            BuffConstructor = One(Buff.GetConstructors().Where(c => c.GetParameters().Length == 7 && c.GetParameters().Take(3).All(p => p.ParameterType == typeof(string))
                && c.GetParameters()[3].ParameterType.IsArray && c.GetParameters()[5].ParameterType == typeof(string) && c.GetParameters()[6].ParameterType == typeof(int)),
                "the food effect's constructor (string, string, string, effect[], dynamic effect[], string, int)");
            var statusBase = Buff.BaseType;
            while (statusBase != null && statusBase.GetProperty("ExpiredAction", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) == null) statusBase = statusBase.BaseType;
            StatusEffect = statusBase ?? throw new MissingMemberException("the status effect base (real property ExpiredAction)");
            CodeField = FieldReadBy(StatusEffect.GetProperty("Code").GetGetMethod()) ?? throw new MissingMemberException("the field behind the status effect's Code");
            StaticEffects = StatusEffect.GetProperty("StaticEffects") ?? throw new MissingMemberException("the status effect's StaticEffects");

            // A character's status effects: its real property StatusEffects; add (effect, bool, bool, bool); remove void (effect); Get<T>.
            var character = types.Single(t => t.GetProperty("StatusEffects", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) != null
                && t.GetProperty("CustomProperties", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) != null && t.GetProperty("Bag", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) != null);
            Character = character;
            var statuses = character.GetProperty("StatusEffects").PropertyType;
            StatusAdd = One(statuses.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { StatusEffect, typeof(bool), typeof(bool), typeof(bool) })),
                "adding a status effect (effect, bool, bool, bool)");
            StatusRemove = One(statuses.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.ReturnType == typeof(void) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { StatusEffect })),
                "removing a status effect void (effect)");
            StatusGet = statuses.GetMethod("Get", BindingFlags.Public | BindingFlags.Instance) ?? throw new MissingMemberException("the status effects' Get<T>");

            // The creature aspect (CEA): its character (CEA:C, a wrapper whose SAP:V is the character) and its look (CEA:M) with
            // the public void (string) that sets it and refreshes the sprites.
            Creature = tag("CEA");
            CharacterHolder = Il.FieldForKeyInHierarchy(Creature, "CEA:C");
            var lookField = Il.FieldForKeyInHierarchy(Creature, "CEA:M");
            LookField = lookField;
            StatusActions = One(Creature.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => m.ReturnType == typeof(void)
                && m.GetParameters().Length == 3 && m.GetParameters()[0].ParameterType == typeof(string) && m.GetParameters()[1].ParameterType == StatusEffect
                && m.GetParameters()[2].ParameterType != typeof(Dictionary<string, object>)), "the creature's status effect action runner void (string, status effect, context)");
            LookSetter = One(Creature.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => m.ReturnType == typeof(void)
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(string) })
                && Il.Read(m).Any(i => i.OpCode == OpCodes.Stfld && SafeField(m.Module, i.Token) == lookField)), "the creature's look setter void (string) storing CEA:M");

            // Items in a bag: the item base (real names Id, Stacks, DefinitionProvider, IsLibraryItem), its definition's code I:C.
            Item = types.Single(t => new[] { "Id", "Stacks", "DefinitionProvider", "IsLibraryItem" }.All(p => t.GetProperty(p, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) != null));
            ItemCode = Il.FieldForKeyInHierarchy(tag("I"), "I:C");
            var bag = character.GetProperty("Bag").PropertyType;
            BagItems = One(bag.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.GetParameters().Length == 0 && m.ReturnType == typeof(List<>).MakeGenericType(Item)), "the bag's item list");
            BagRemove = One(bag.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.ReturnType == typeof(bool) && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == Item && Il.LoadsString(m, "item")), "the bag's remove bool (item)");

            // Weapon-bound abilities. Capabilities (the real-named property Value of a capability reference CR); the game's weapon
            // attacks share a base (the base of the AimedShot capability) whose usable-check (public bool (context)), AP and range
            // (protected int / float (context)) override the capability base's. Creature abilities (the robots' Flamethrower) don't.
            Capability = tag("CR").GetProperty("Value").PropertyType;
            var capabilityTypes = types.Where(t => !t.IsAbstract && Capability.IsAssignableFrom(t)).ToList();
            string NameOf(Type t) => t.GetCustomAttributesData().Where(a => a.AttributeType.Assembly == game && a.ConstructorArguments.Count == 1 && a.ConstructorArguments[0].Value is string)
                .Select(a => (string)a.ConstructorArguments[0].Value).FirstOrDefault(n => { try { return tag(n) != t; } catch (Exception) { return true; } });
            CapabilityNames = capabilityTypes.Select(t => (t, n: NameOf(t))).Where(x => x.n != null).GroupBy(x => x.n, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().t, StringComparer.OrdinalIgnoreCase);
            WeaponAttack = (CapabilityNames.TryGetValue("AimedShot", out var aimed) ? aimed : throw new MissingMemberException("the AimedShot capability")).BaseType;
            var usable = One(WeaponAttack.GetMethods(Inst | BindingFlags.DeclaredOnly).Where(m => m.IsPublic && m.ReturnType == typeof(bool) && m.GetParameters().Length == 1),
                "the weapon attacks' usable-check bool (context)");
            Context = usable.GetParameters()[0].ParameterType;
            Usable = usable.GetBaseDefinition();
            ApCost = One(WeaponAttack.GetMethods(Inst | BindingFlags.DeclaredOnly).Where(m => !m.IsPublic && m.ReturnType == typeof(int) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { Context })),
                "the weapon attacks' AP cost int (context)").GetBaseDefinition();
            Range = One(WeaponAttack.GetMethods(Inst | BindingFlags.DeclaredOnly).Where(m => !m.IsPublic && m.ReturnType == typeof(float) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { Context })),
                "the weapon attacks' range float (context)").GetBaseDefinition();
            ContextCharacter = One((Context.IsInterface ? Context.GetMethods() : Context.GetMethods(Inst)).Where(m => m.GetParameters().Length == 0 && m.ReturnType == Character),
                "the context's character () → character");
            TechnicalName = Capability.GetProperty("TechnicalName") ?? throw new MissingMemberException("the capability's TechnicalName");

            // An ability's animation: the weapon attacks' base declares a virtual (context, character) → descriptor whose string
            // fields are CharacterState numbers (wind-up, release, channel...). The robots' flamethrower answers with the psi
            // states (the hands), a gun attack with none.
            var attackBase = WeaponAttack.BaseType;
            AbilityAnimation = One(attackBase.GetMethods(Inst | BindingFlags.DeclaredOnly).Where(m => m.IsVirtual && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { Context, Character })
                && m.ReturnType.IsClass && m.ReturnType.GetFields(Inst).Count(f => f.FieldType == typeof(string)) >= 4 && m.ReturnType.GetFields(Inst).Any(f => f.FieldType == typeof(int?))),
                "an ability's animation (context, character) → descriptor");
            CharacterState = types.Single(t => t.IsEnum && t.Name == "CharacterState");


            // The active weapon: the character's Offense (real) holds the active hand (a WeaponKey field) and a short method
            // returning the weapon in it (the other one returns the other hand's).
            var offense = character.GetProperty("Offense").PropertyType;
            var weaponKey = types.Single(t => t.IsEnum && t.Name == "WeaponKey");
            var byKey = One(offense.GetMethods(Inst).Where(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { weaponKey }) && Item.IsAssignableFrom(m.ReturnType)),
                "the offense's weapon (WeaponKey) → weapon");
            var handField = One(offense.GetFields(Inst).Where(f => f.FieldType == weaponKey), "the offense's active hand field");
            ActiveWeapon = offense.GetMethods(Inst).Where(m => m.GetParameters().Length == 0 && m.ReturnType == byKey.ReturnType
                    && Il.Read(m).Any(i => i.OpCode == OpCodes.Ldfld && SafeField(m.Module, i.Token) == handField))
                .OrderBy(m => Il.Read(m).Count).FirstOrDefault() ?? throw new MissingMemberException("the offense's active weapon () → weapon");
            Offense = character.GetProperty("Offense");
            WeaponByHand = byKey;
            Hands = Enum.GetValues(weaponKey).Cast<object>().ToList();
            AbilitiesOf = Il.FieldForKeyInHierarchy(tag("EI"), "EI:QC");
            WeaponAp = Il.FieldForKeyInHierarchy(tag("WI"), "WI:AP");
            WeaponRange = Il.FieldForKeyInHierarchy(tag("WI"), "WI:MR");
            WeaponDamage = Il.FieldForKeyInHierarchy(tag("WI"), "WI:D");

            // The flame's hit carrier (TB0b): built from the attacker's creature aspect, it keeps the damage under LPS0b:B.
            FlameHit = tag("TB0b");
            FlameHitConstructor = One(FlameHit.GetConstructors(Inst).Where(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == Creature),
                "the flame hit's constructor (creature aspect)");
            FlameDamage = Il.FieldForKeyInHierarchy(FlameHit, "LPS0b:B");

            // The icon set: a static Dictionary<string, entry (ID)> filled by a public static void () that loads Icons\Icons.iconSet.
            var iconEntry = tag("ID");
            IconTable = One(types.SelectMany(t => t.IsGenericTypeDefinition ? new FieldInfo[0] : t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .Where(f => f.FieldType == typeof(Dictionary<,>).MakeGenericType(typeof(string), iconEntry)), "the icon set's table");
            var table = IconTable;
            IconSetLoad = One(table.DeclaringType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 0
                && Il.Read(m).Any(i => i.OpCode == OpCodes.Stsfld && SafeField(m.Module, i.Token) == table)), "the icon set's loader void ()");
            IconSet = tag("ISD");
            IconSetEntries = Il.FieldForKeyInHierarchy(IconSet, "ISD:I");
            IconName = Il.FieldForKeyInHierarchy(iconEntry, "ID:N");

            // An ability's icon name: the icon set's lookup for an ability (a static method of the icon table's class taking the
            // context's proxy) asks the proxy for a parameterless string, which asks the capability (context) → string.
            var iconClass = IconTable.DeclaringType;
            MethodBase proxyIcon = null;
            foreach (var m in iconClass.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.GetParameters().Length >= 1 && Context.IsAssignableFrom(m.GetParameters()[0].ParameterType) && m.GetParameters()[0].ParameterType != Context))
            {
                var proxy = m.GetParameters()[0].ParameterType;
                foreach (var ins in Il.Read(m).Where(i => i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt))
                {
                    MethodBase callee; try { callee = m.Module.ResolveMethod(ins.Token); } catch (ArgumentException) { continue; }
                    if (callee is MethodInfo mi && mi.ReturnType == typeof(string) && mi.GetParameters().Length == 0 && mi.DeclaringType.IsAssignableFrom(proxy)
                        && Il.Calls(mi, c => c is MethodInfo ci && ci.ReturnType == typeof(string) && Capability.IsAssignableFrom(ci.DeclaringType)
                            && ci.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { Context })))
                    { proxyIcon = mi; break; }
                }
                if (proxyIcon != null) break;
            }
            if (proxyIcon == null) throw new MissingMethodException("the ability proxy's icon name");
            MethodInfo iconOf = null;
            foreach (var ins in Il.Read(proxyIcon).Where(i => i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt))
            {
                MethodBase callee; try { callee = proxyIcon.Module.ResolveMethod(ins.Token); } catch (ArgumentException) { continue; }
                if (callee is MethodInfo ci && ci.ReturnType == typeof(string) && Capability.IsAssignableFrom(ci.DeclaringType) && ci.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { Context }))
                { iconOf = ci.GetBaseDefinition(); break; }
            }
            AbilityIcon = iconOf ?? throw new MissingMethodException("the capability's icon name (context) → string");

            // Random loot: the static (ItemRange) → List<entry> table (one per category, built anew on each call); an entry's
            // constructor (generator, weight, count, min level, max level, string, Func<bool>); the item generator IR (item, bool,
            // bool); the item factory static (string library path) → item.
            var itemRange = types.Single(t => t.IsEnum && t.Name == "ItemRange");
            LootTable = One(types.SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .Where(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { itemRange }) && m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(List<>)),
                "the loot table (ItemRange) → List<entry>");
            var entry = LootTable.ReturnType.GetGenericArguments()[0];
            LootEntry = One(entry.GetConstructors().Where(c => c.GetParameters().Length == 7 && c.GetParameters()[1].ParameterType == typeof(int) && c.GetParameters()[5].ParameterType == typeof(string)),
                "the loot entry's constructor (generator, int, int, int, int, string, Func<bool>)");
            LootGenerator = One(tag("IR").GetConstructors().Where(c => c.GetParameters().Length == 3 && c.GetParameters()[0].ParameterType.IsAssignableFrom(Item) && c.GetParameters()[1].ParameterType == typeof(bool)),
                "the item generator IR (item, bool, bool)");
            ItemFactory = One(types.SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .Where(m => m.ReturnType == Item && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(string) })), "the item factory (string) → item");
            ItemProperties = Il.FieldForKeyInHierarchy(tag("I"), "I:CP");

            // Messages over a character's head: GMSN (text, colour, string, bool), shown by a static void (entity, message base).
            var message = tag("GMSN");
            Message = One(message.GetConstructors().Where(c => c.GetParameters().Length == 4 && c.GetParameters()[0].ParameterType == typeof(string) && c.GetParameters()[3].ParameterType == typeof(bool)),
                "the message's constructor (string, colour, string, bool)");
            ShowMessage = One(types.Where(t => t.IsAbstract && t.IsSealed).SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType.IsInterface
                    && m.GetParameters()[1].ParameterType.IsAssignableFrom(message) && m.GetParameters()[1].ParameterType != typeof(ISerializable)
                    && m.GetParameters()[0].ParameterType.IsClass && m.GetParameters()[0].ParameterType.IsAssignableFrom(Creature.GetProperty("Entity")?.PropertyType ?? m.GetParameters()[0].ParameterType)),
                "showing a message over an entity (entity, message)");
            WeaponLook = Il.FieldForKeyInHierarchy(tag("WI"), "WI:WVM");

            // The game's serializer clones effects (Clone<T>, a real name).
            Clone = types.Single(t => t.GetMethod("DeserializeFromBinaryFileCompressed") != null).GetMethod("Clone");
        }

        public MethodInfo ScriptLookup { get; }
        public Type ScriptDelegate { get; }
        public FieldInfo ScriptTable { get; }
        public Type Buff { get; }
        public ConstructorInfo BuffConstructor { get; }
        public Type StatusEffect { get; }
        public FieldInfo CodeField { get; }
        public PropertyInfo StaticEffects { get; }
        public Type Character { get; }
        public MethodInfo StatusAdd { get; }
        public MethodInfo StatusRemove { get; }
        public MethodInfo StatusGet { get; }
        public Type Creature { get; }
        public FieldInfo CharacterHolder { get; }
        public FieldInfo LookField { get; }
        public MethodInfo LookSetter { get; }
        public MethodInfo StatusActions { get; }
        public Type Item { get; }
        public FieldInfo ItemCode { get; }
        public MethodInfo BagItems { get; }
        public MethodInfo BagRemove { get; }
        public MethodInfo Clone { get; }
        public ConstructorInfo Message { get; }
        public MethodInfo ShowMessage { get; }
        public FieldInfo WeaponLook { get; }

        /// <summary>A red message over an entity (as the game's "You're already piloting").</summary>
        public void Say(object entity, string text)
        {
            if (entity == null || !ShowMessage.GetParameters()[0].ParameterType.IsInstanceOfType(entity)) return;
            var colourType = Message.GetParameters()[1].ParameterType;
            var red = colourType.GetProperty("Red", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null) ?? Activator.CreateInstance(colourType);
            ShowMessage.Invoke(null, new[] { entity, Message.Invoke(new object[] { text, red, null, false }) });
        }

        /// <summary>The animation set ("p", "xphwmg"...; "" for none) of the weapon in the character's active hand.</summary>
        public string ActiveWeaponLook(object character)
        {
            var weapon = ActiveWeaponOf(character);
            var definition = weapon?.GetType().GetProperty("Definition")?.GetValue(weapon, null);
            return definition != null && WeaponLook.DeclaringType.IsInstanceOfType(definition) ? WeaponLook.GetValue(definition) as string ?? "" : "";
        }

        /// <summary>Whether an item definition carries a campaign property set to true.</summary>
        public bool Flag(object definition, string property)
        {
            var props = definition == null ? null : ItemProperties.GetValue(definition);
            return props?.GetType().GetMethod("GetPropertyValue")?.Invoke(props, new object[] { property }) is bool b && b;
        }
        public MethodInfo LootTable { get; }
        public ConstructorInfo LootEntry { get; }
        public ConstructorInfo LootGenerator { get; }
        public MethodInfo ItemFactory { get; }
        public FieldInfo ItemProperties { get; }

        /// <summary>A loot table entry for a library item: its generator (one item made from the path), weight, levels.</summary>
        public object MakeLootEntry(string libraryPath, int weight, int minLevel, int maxLevel)
        {
            var item = ItemFactory.Invoke(null, new object[] { libraryPath }) ?? throw new ArgumentException($"no item {libraryPath}");
            var generator = LootGenerator.Invoke(new[] { item, (object)false, false });
            return LootEntry.Invoke(new[] { generator, (object)weight, 1, minLevel, maxLevel, null, null });
        }
        public FieldInfo IconTable { get; }
        public MethodInfo IconSetLoad { get; }
        public Type IconSet { get; }
        public FieldInfo IconSetEntries { get; }
        public FieldInfo IconName { get; }
        public Type Capability { get; }
        /// <summary>Capability name (the name attribute) → its type.</summary>
        public Dictionary<string, Type> CapabilityNames { get; }
        public Type WeaponAttack { get; }
        public Type Context { get; }
        /// <summary>An ability's animation: (context, character) → descriptor of CharacterState numbers.</summary>
        public MethodInfo AbilityAnimation { get; }
        /// <summary>The game's CharacterState enum (real name): Attack1, FinishPsi, ChannelPsi...</summary>
        public Type CharacterState { get; }
        /// <summary>An ability's icon name in the icon set: (context) → string (null: no icon).</summary>
        public MethodInfo AbilityIcon { get; }
        public MethodInfo Usable { get; }
        public MethodInfo ApCost { get; }
        public MethodInfo Range { get; }
        public MethodInfo ContextCharacter { get; }
        public PropertyInfo TechnicalName { get; }
        public PropertyInfo Offense { get; }
        public MethodInfo ActiveWeapon { get; }
        public MethodInfo WeaponByHand { get; }
        public List<object> Hands { get; }

        /// <summary>The weapons in both hands (nulls left out).</summary>
        public List<object> WeaponsOf(object character)
        {
            var offense = character == null ? null : Offense.GetValue(character, null);
            if (offense == null) return new List<object>();
            return Hands.Select(h => { try { return WeaponByHand.Invoke(offense, new[] { h }); } catch (TargetInvocationException) { return null; } }).Where(w => w != null).ToList();
        }
        public FieldInfo AbilitiesOf { get; }
        public FieldInfo WeaponAp { get; }
        public FieldInfo WeaponRange { get; }
        public FieldInfo WeaponDamage { get; }
        public Type FlameHit { get; }
        public ConstructorInfo FlameHitConstructor { get; }
        public FieldInfo FlameDamage { get; }

        /// <summary>The override of a capability base method a type declares (its AP cost or range), or null.</summary>
        public MethodInfo OverrideOf(Type type, MethodInfo baseMethod)
            => type.GetMethods(Inst | BindingFlags.DeclaredOnly).FirstOrDefault(m => m.GetBaseDefinition() == baseMethod && m.DeclaringType == type);

        /// <summary>The weapon in the character's active hand, or null.</summary>
        public object ActiveWeaponOf(object character)
        {
            var offense = character == null ? null : Offense.GetValue(character, null);
            return offense == null ? null : ActiveWeapon.Invoke(offense, null);
        }

        /// <summary>Whether an item (instance) grants the ability with this technical name (its definition's EI:QC).</summary>
        public bool Grants(object item, string ability)
        {
            var definition = item?.GetType().GetProperty("Definition")?.GetValue(item, null);
            if (definition == null || !Equippable(definition)) return false;
            return ((IEnumerable)AbilitiesOf.GetValue(definition) ?? new object[0]).Cast<object>()
                .Any(r => string.Equals(r.GetType().GetProperty("CapabilityFullTypeName")?.GetValue(r, null) as string, ability, StringComparison.OrdinalIgnoreCase));
        }

        private bool Equippable(object definition) => AbilitiesOf.DeclaringType.IsInstanceOfType(definition);

        /// <summary>The weapon numbers of an item instance's definition: AP, range, first damage range (the game's struct).</summary>
        public (int Ap, float Range, object Damage) WeaponNumbers(object weapon)
        {
            var definition = weapon.GetType().GetProperty("Definition").GetValue(weapon, null);
            var damage = (WeaponDamage.GetValue(definition) as IEnumerable)?.Cast<object>().FirstOrDefault();
            return (Convert.ToInt32(WeaponAp.GetValue(definition)), Convert.ToSingle(WeaponRange.GetValue(definition)), damage);
        }

        /// <summary>The effect type a buff's static effects are (the constructor's effect array's element type).</summary>
        public Type EffectType => BuffConstructor.GetParameters()[3].ParameterType.GetElementType();

        // ----- Using them (the plugin's scripts; the tools check them in bindings) -----

        /// <summary>The creature aspect of an entity (its real property Aspects), or null.</summary>
        public object CreatureOf(object entity)
        {
            if (entity == null) return null;
            var aspects = entity.GetType().GetProperty("Aspects")?.GetValue(entity, null) as IEnumerable;
            return aspects?.Cast<object>().FirstOrDefault(a => Creature.IsInstanceOfType(a));
        }

        /// <summary>The character of a creature aspect: CEA:C holds a provider (declared as the game's IProvider&lt;character&gt;: a
        /// serialized wrapper in data files, a live reference in the game) whose one method returns it.</summary>
        public object CharacterOf(object creature)
        {
            var holder = creature == null ? null : CharacterHolder.GetValue(creature);
            if (holder == null) return null;
            var provider = CharacterHolder.FieldType;
            var get = provider.IsInterface ? provider.GetMethods().Single(m => m.GetParameters().Length == 0 && m.ReturnType != typeof(void))
                : provider.GetInterfaces().Where(i => i.IsGenericType && i.GetMethods().Length == 1).Select(i => i.GetMethods()[0]).First();
            return get.Invoke(holder, null);
        }

        public object StatusEffectsOf(object character) => character.GetType().GetProperty("StatusEffects").GetValue(character, null);
        public object CustomPropertiesOf(object character) => character.GetType().GetProperty("CustomProperties").GetValue(character, null);

        /// <summary>The character's active campaign buffs with this code (food effects whose Code is campaign.&lt;code&gt;).</summary>
        public List<object> Buffs(object character, string code)
            => ((IEnumerable)StatusGet.MakeGenericMethod(Buff).Invoke(StatusEffectsOf(character), null)).Cast<object>()
                .Where(b => string.Equals(CodeField.GetValue(b) as string, CampaignScripts.BuffCode(code), StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>A new buff: the food effect made with the given effects, its code set to campaign.&lt;code&gt;, lasting minutes (0: until removed).</summary>
        public object MakeBuff(string code, string name, string icon, IEnumerable<object> effects, string description, int minutes)
        {
            var array = Array.CreateInstance(EffectType, 0);
            var list = effects.Select(e => Clone.MakeGenericMethod(e.GetType()).Invoke(null, new[] { e })).ToList();
            var typed = Array.CreateInstance(EffectType, list.Count);
            for (int i = 0; i < list.Count; i++) typed.SetValue(list[i], i);
            var dynamicEffects = Array.CreateInstance(BuffConstructor.GetParameters()[4].ParameterType.GetElementType(), 0);
            var buff = BuffConstructor.Invoke(new object[] { code, name, icon, typed, dynamicEffects, description, 0 });
            CodeField.SetValue(buff, CampaignScripts.BuffCode(code));
            Buff.GetProperty("Duration").SetValue(buff, Math.Max(0, minutes) * 60000, null);
            return buff;
        }

        public void AddBuff(object character, object buff) => StatusAdd.Invoke(StatusEffectsOf(character), new[] { buff, (object)false, false, false });
        public void RemoveStatus(object character, object buff) => StatusRemove.Invoke(StatusEffectsOf(character), new[] { buff });

        public string LookOf(object creature) => LookField.GetValue(creature) as string;
        public void SetLook(object creature, string look) => LookSetter.Invoke(creature, new object[] { look });

        /// <summary>Uses up one item with this code from the character's bag; false when there is none.</summary>
        public bool UseUp(object character, string code)
        {
            var bag = character.GetType().GetProperty("Bag").GetValue(character, null);
            foreach (var item in ((IEnumerable)BagItems.Invoke(bag, null)).Cast<object>())
            {
                var definition = item.GetType().GetProperty("Definition")?.GetValue(item, null);
                if (definition == null || !string.Equals(ItemCode.GetValue(definition) as string, code, StringComparison.OrdinalIgnoreCase)) continue;
                var stacks = item.GetType().GetProperty("Stacks");
                int n = (int)stacks.GetValue(item, null);
                if (n > 1) stacks.SetValue(item, n - 1, null);
                else BagRemove.Invoke(bag, new[] { item });
                return true;
            }
            return false;
        }

        // ----- Helpers -----

        private static T One<T>(IEnumerable<T> found, string what)
        {
            var list = found.ToList();
            if (list.Count != 1) throw new MissingMemberException($"{what}: expected one, found {list.Count}");
            return list[0];
        }

        private static FieldInfo FieldReadBy(MethodInfo getter)
            => getter == null ? null : Il.Read(getter).Where(i => i.OpCode == OpCodes.Ldfld).Select(i => SafeField(getter.Module, i.Token)).FirstOrDefault(f => f != null);

        private static FieldInfo SafeField(Module module, int token)
        {
            try { return module.ResolveField(token); }
            catch (ArgumentException) { return null; }
        }

        private static Type[] SafeTypes(Assembly game)
        {
            try { return game.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null).ToArray(); }
        }
    }
}
