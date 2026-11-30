using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Runtime
{
    /// <summary>
    /// Creature abilities on campaign weapons (the robots' Flamethrower on a flamer), made to behave as weapon attacks: usable only
    /// while a weapon granting it is in the active hand (as the game's own weapon attacks), with that weapon's AP cost, range and
    /// damage. Only abilities campaign weapons grant (their definitions' EI:QC) are patched, and only a character whose weapon
    /// grants one is affected: the robots keep their own.
    /// </summary>
    public static class WeaponAbilities
    {
        private static ScriptLinks _links;
        private static readonly Dictionary<Type, string> Bound = new Dictionary<Type, string>();
        private const string Flamethrower = "ThreadBotFlamethrowerAttack";

        private static Harmony _harmony;
        private static ICampaignHost Host;
        private static Func<string, Type> _tag;
        private static bool _scanned;

        /// <summary>At start-up only the shared usable-check is patched; the campaign weapons are read (the game's serializer is
        /// ready by then) and their abilities' AP cost, range and damage patched on its first call.</summary>
        public static void Install(ScriptLinks links, Harmony harmony, ICampaignHost host)
        {
            _links = links; _harmony = harmony; Host = host; _tag = host.Game.Tag;
            Patch(harmony, "weapon-bound abilities: usable from the active hand", links.Usable, nameof(OnlyFromActiveWeapon));
            // Declared once on the abilities' base (no ability overrides it): checks the type against Bound, then the hand.
            Patch(harmony, "weapon-bound abilities: the gun's firing animation", links.AbilityAnimation, nameof(GunAnimation));
        }

        private static void Scan()
        {
            _scanned = true;
            try
            {
                foreach (var name in CampaignWeaponAbilities(Host.Campaigns, _tag))
                {
                    if (!_links.CapabilityNames.TryGetValue(name, out var type) || _links.WeaponAttack.IsAssignableFrom(type)) continue;   // the game's weapon attacks already behave
                    Bound[type] = name;
                }
                foreach (var kv in Bound.ToList())
                {
                    if (_links.OverrideOf(kv.Key, _links.ApCost) is MethodInfo ap) Patch(_harmony, $"weapon-bound {kv.Value}: AP cost", ap, nameof(WeaponApCost));
                    if (_links.OverrideOf(kv.Key, _links.Range) is MethodInfo range) Patch(_harmony, $"weapon-bound {kv.Value}: range", range, nameof(WeaponRange));
                }
                if (Bound.ContainsValue(Flamethrower)) Patch(_harmony, "weapon-bound Flamethrower: damage", _links.FlameHitConstructor, nameof(FlameDamage));
                // Icons: an ability whose icon name is none (the robots' flamethrower) gets its technical name, which a campaign's
                // icons (data\icons\campaign.iconset) can name. The override, or the base when the type has none.
                foreach (var kv in Bound.ToList())
                    Patch(_harmony, $"weapon-bound {kv.Value}: icon", _links.OverrideOf(kv.Key, _links.AbilityIcon) ?? _links.AbilityIcon, nameof(CampaignIcon));
                Host.Info($"Weapon-bound abilities: {(Bound.Count == 0 ? "none" : string.Join(", ", Bound.Values))}");
            }
            catch (Exception ex) { Host.Error($"Could not set up weapon-bound abilities: {ex.GetBaseException()}"); }
        }

        private static void Patch(Harmony harmony, string what, MethodBase target, string postfix)
        {
            try
            {
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(WeaponAbilities).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic)));
                Host.Info($"Patched {what}: {target.DeclaringType.Name}.{target.Name}");
            }
            catch (Exception ex) { Host.Error($"Could not patch {what}: {ex.GetBaseException().Message}"); }
        }

        /// <summary>The abilities campaign weapons grant: every campaign's data\Rules\Items\**\*.item read as the game reads them.</summary>
        private static HashSet<string> CampaignWeaponAbilities(IReadOnlyList<string> campaigns, Func<string, Type> tag)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var weapon = tag("WI");
            foreach (var campaign in campaigns)
            {
                var folder = Path.Combine(campaign, @"data\Rules\Items");
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.GetFiles(folder, "*.item", SearchOption.AllDirectories))
                {
                    try
                    {
                        var definition = Host.Game.Read(file, tag("I"));
                        if (!weapon.IsInstanceOfType(definition)) continue;
                        foreach (var r in ((IEnumerable)_links.AbilitiesOf.GetValue(definition) ?? new object[0]).Cast<object>())
                            if (r.GetType().GetProperty("CapabilityFullTypeName")?.GetValue(r, null) is string n) names.Add(n);
                    }
                    catch (Exception ex) { Host.Warn($"Could not read {file}: {ex.GetBaseException().Message}"); }
                }
            }
            return names;
        }

        /// <summary>The weapon granting the ability that is in the character's active hand; whether some equipped weapon grants it.</summary>
        private static object GrantingWeapon(object character, string ability, out bool anyGrants)
        {
            anyGrants = false;
            var active = _links.ActiveWeaponOf(character);
            if (active != null && _links.Grants(active, ability)) { anyGrants = true; return active; }
            anyGrants = _links.WeaponsOf(character).Any(w => _links.Grants(w, ability));
            return null;
        }

        private static object CharacterOfContext(object context)
        {
            try { return context == null ? null : _links.ContextCharacter.Invoke(context, null); }
            catch (Exception) { return null; }
        }

        private static void OnlyFromActiveWeapon(object __instance, object __0, ref bool __result)
        {
            if (!_scanned) Scan();
            if (!__result || __instance == null) return;
            if (_links.WeaponAttack.IsInstanceOfType(__instance)) { OwnAttacks(__instance, __0, ref __result); return; }
            if (!Bound.TryGetValue(__instance.GetType(), out var name)) return;
            try
            {
                var character = CharacterOfContext(__0);
                if (character == null) return;
                if (GrantingWeapon(character, name, out var anyGrants) == null && anyGrants) __result = false;   // only the other hand's weapon has it
            }
            catch (Exception ex) { Host.Error($"Weapon-bound {name}: {ex.GetBaseException().Message}"); }
        }

        /// <summary>A weapon whose own attacks are off (a flamer): its type's attacks (Attack, Burst, Aimed Shot) can't be used
        /// while it is in the active hand; attacks it grants itself (EI:QC) can.</summary>
        private static void OwnAttacks(object attack, object context, ref bool result)
        {
            try
            {
                var weapon = _links.ActiveWeaponOf(CharacterOfContext(context));
                var definition = weapon?.GetType().GetProperty("Definition")?.GetValue(weapon, null);
                if (definition == null || !_links.Flag(definition, CampaignScripts.OwnAttacksOff)) return;
                var name = _links.TechnicalName.GetValue(attack, null) as string;
                if (!_links.Grants(weapon, name)) result = false;
            }
            catch (Exception ex) { Host.Error($"Own attacks: {ex.GetBaseException().Message}"); }
        }

        /// <summary>A bound ability with no icon of its own: its technical name, when the icon set has an icon by that name (a
        /// campaign's, from data\icons\campaign.iconset). The Gear list and the ability bar show it.</summary>
        private static void CampaignIcon(object __instance, ref string __result)
        {
            if (!string.IsNullOrEmpty(__result) || __instance == null || !Bound.TryGetValue(__instance.GetType(), out var name)) return;
            try
            {
                var table = _links.IconTable.GetValue(null) as IDictionary;
                if (table != null && (table.Contains(name) || table.Contains(name.ToLowerInvariant()))) __result = name;
            }
            catch (Exception ex) { Host.Error($"Weapon-bound {name} icon: {ex.GetBaseException().Message}"); }
        }

        private static readonly string[] PsiStates = { "CastingPsi", "FinishPsi", "ChannelPsi" };

        /// <summary>A bound ability fired from a weapon in the active hand: the character fires the weapon (CharacterState Attack1)
        /// instead of the psi poses the creature ability was made with (the robots' flamethrower: the hands). Only the descriptor's
        /// states change; the ability's effect (the flame) is the same.</summary>
        private static void GunAnimation(object __instance, object __0, object __1, object __result)
        {
            if (__result == null || __instance == null || !Bound.TryGetValue(__instance.GetType(), out var name)) return;
            try
            {
                var character = __1 ?? CharacterOfContext(__0);
                if (character == null || GrantingWeapon(character, name, out _) == null) return;
                var states = _links.CharacterState;
                var psi = new HashSet<string>(PsiStates.Select(n => Convert.ToInt32(Enum.Parse(states, n)).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                var attack = Convert.ToInt32(Enum.Parse(states, "Attack1")).ToString(System.Globalization.CultureInfo.InvariantCulture);
                foreach (var f in __result.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(f => f.FieldType == typeof(string)))
                    if (f.GetValue(__result) is string v && psi.Contains(v)) f.SetValue(__result, attack);
            }
            catch (Exception ex) { Host.Error($"Weapon-bound {name} animation: {ex.GetBaseException().Message}"); }
        }

        private static void WeaponApCost(object __instance, object __0, ref int __result)
        {
            if (__instance == null || !Bound.TryGetValue(__instance.GetType(), out var name)) return;
            var weapon = GrantingWeapon(CharacterOfContext(__0), name, out _);
            if (weapon != null) __result = _links.WeaponNumbers(weapon).Ap;
        }

        private static void WeaponRange(object __instance, object __0, ref float __result)
        {
            if (__instance == null || !Bound.TryGetValue(__instance.GetType(), out var name)) return;
            var weapon = GrantingWeapon(CharacterOfContext(__0), name, out _);
            if (weapon != null && _links.WeaponNumbers(weapon).Range > 0) __result = _links.WeaponNumbers(weapon).Range;
        }

        /// <summary>The flame's hit carrier, made from the attacker's creature aspect: the active weapon's damage, when it grants the flamethrower.</summary>
        private static void FlameDamage(object __instance, object __0)
        {
            try
            {
                var weapon = GrantingWeapon(_links.CharacterOf(__0), Flamethrower, out _);
                var damage = weapon == null ? null : _links.WeaponNumbers(weapon).Damage;
                if (damage != null) _links.FlameDamage.SetValue(__instance, damage);
            }
            catch (Exception ex) { Host.Error($"Weapon-bound Flamethrower damage: {ex.GetBaseException().Message}"); }
        }
    }
}
