using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Plain words for an item's codes, for windows and previews: weapon kinds (WI:WT, the serialized number of an obfuscated
    /// enum, read from the game's weapons), animation sets (WI:WVM), effect kinds (serialization tags), weapon attacks, effect
    /// numbers. Anything not listed falls back to the code itself.
    /// </summary>
    public static class ItemWords
    {
        private static readonly Dictionary<int, string> Kinds = new Dictionary<int, string>
        {
            [0] = "Pistol", [1] = "SMG", [2] = "Assault rifle", [3] = "Sniper rifle", [4] = "Shotgun", [5] = "Crossbow", [6] = "Melee weapon",
            [7] = "Grenade launcher", [9] = "Machine gun", [10] = "Minigun", [11] = "Rocket launcher",
        };

        private static readonly Dictionary<string, string> Looks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [""] = "fists", ["p"] = "pistol", ["ep"] = "energy pistol", ["ap"] = "chemical pistol", ["sm"] = "SMG", ["ra"] = "assault rifle",
            ["ak"] = "assault rifle", ["rs"] = "sniper rifle", ["x"] = "crossbow", ["c"] = "club swings", ["s"] = "sledgehammer swings",
            ["k"] = "knife stabs", ["xpblm"] = "sword swings", ["xpbls"] = "spear thrusts", ["xpblsa"] = "shotgun", ["xpblsg"] = "shotgun",
            ["xphwg"] = "grenade launcher", ["xphwgg"] = "minigun", ["xphwmg"] = "machine gun", ["xphwr"] = "rocket launcher",
        };

        /// <summary>"Melee weapon · club swings", "Machine gun · machine gun".</summary>
        public static string WeaponKind(ItemDefinition item)
        {
            if (!item.IsWeapon) return null;
            var kind = Kinds.TryGetValue(item.WeaponKind, out var k) ? k : $"Weapon kind {item.WeaponKind}";
            var look = item.WeaponLook ?? "";
            return $"{kind} · {(Looks.TryGetValue(look, out var l) ? l : $"animations '{look}'")}";
        }

        public static bool IsMelee(ItemDefinition item) => item.IsWeapon && item.WeaponKind == 6;

        /// <summary>What an item is, in a few words: "Melee weapon · club swings", "Armor (helmet)", "Equipment".</summary>
        public static string Kind(ItemDefinition item)
        {
            if (item.IsWeapon) return WeaponKind(item);
            switch (item.Tag)
            {
                case "HI": return "Helmet or goggles";
                case "ASI": return "Armor";
                case "BI": return "Boots";
                case "BI1": return "Belt";
            }
            if (item.IsArmor) return "Worn gear";
            return item.IsEquippable ? "Equipment" : "Item";
        }

        private static readonly Dictionary<string, string> EffectTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DE1"] = "Night vision", ["MBAFE"] = "Attribute bonus", ["MSFE1"] = "Skill bonus", ["MSPE1"] = "Skill bonus (% of base)",
            ["MSFE2"] = "Skill group bonus", ["MMSE"] = "Movement speed", ["MMPE"] = "Movement points", ["MMSCE"] = "Movement speed and points",
            ["MAPE"] = "Action points", ["MHF"] = "Health", ["MHP"] = "Health (%)", ["MFFE"] = "Fortitude", ["MRPE"] = "Resolve", ["MIFE"] = "Initiative",
            ["MDFE"] = "Dodge", ["MDPE"] = "Dodge (%)", ["MEFE"] = "Evasion", ["MDPE2"] = "Detection (%)", ["MDTFE"] = "Detection when (un)focused",
            ["MDTM"] = "Damage taken by type", ["M42"] = "Explosion damage taken", ["M52"] = "Chance to be critically hit", ["I01"] = "Immunity",
            ["MQSNE"] = "Utility slots", ["MCC"] = "Carry capacity", ["2AC"] = "Healing received", ["M27"] = "Psi cost", ["M25"] = "Psi critical chance",
            ["M26"] = "Psi critical damage", ["MPRFE"] = "Psi regeneration", ["MPSSLEF"] = "Psi slots", ["MCDPE"] = "An ability's damage",
            ["C68"] = "Special attack damage", ["C22"] = "Critical chance of a weapon group", ["MAWSCHC"] = "Critical chance of a weapon type",
            ["MAWSBDE"] = "Damage of a weapon type", ["MAWSAS"] = "Attack speed of a weapon type", ["MASE"] = "Weapon attack AP cost",
            ["MWS"] = "AP cost of a weapon kind", ["MPACPCE"] = "Psi cost by ability category", ["JSSME"] = "Jet ski stability",
        };

        /// <summary>"Attribute bonus", or the tag when it has no name here.</summary>
        public static string EffectTitle(string tag) => EffectTitles.TryGetValue(tag ?? "", out var t) ? t : tag;

        /// <summary>For pickers: "Attribute bonus — e.g. Perception decreased by 1 (MBAFE)".</summary>
        public static string EffectChoice(EffectKind kind)
        {
            var example = (kind.Examples.FirstOrDefault() ?? "").Split(new[] { " — " }, StringSplitOptions.None)[0];
            var title = EffectTitle(kind.Tag);
            return title == kind.Tag ? $"{example} ({kind.Tag})" : $"{title} — e.g. {example} ({kind.Tag})";
        }

        /// <summary>The tag in an <see cref="EffectChoice"/> text (the last parenthesis), or the text itself.</summary>
        public static string TagOfChoice(string text)
        {
            var m = Regex.Match(text ?? "", @"\(([^()]+)\)\s*$");
            return m.Success ? m.Groups[1].Value : (text ?? "").Trim();
        }

        private static readonly Dictionary<string, string> ParameterNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["V"] = "amount", ["A"] = "amount", ["M"] = "modifier", ["SN"] = "skill", ["BAN"] = "attribute", ["NOS"] = "slots", ["skillName"] = "skill",
            ["baseAbilityName"] = "attribute", ["damageType"] = "damage type", ["psiSchool"] = "psi school", ["disableInStealth"] = "not in stealth",
            ["ignoreImmunity"] = "ignore immunity", ["nullifyPreviousBonuses"] = "replace other bonuses", ["applyPenalties"] = "apply penalties",
        };

        public static string Parameter(EffectParameter p) => ParameterNames.TryGetValue(p.Name, out var n) ? n : p.Name;

        private static readonly Dictionary<string, string> Attacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["shotgun"] = "pellets in a cone (shotguns)", ["machineGun"] = "machine gun bursts", ["minigun"] = "minigun spray",
            ["rocketLauncher"] = "rockets", ["grenadeLauncher"] = "grenades", ["incendiaryBlob"] = "burning blob (the incendiary traps')",
            ["iceProjectile"] = "ice projectile (creatures)", ["sporeProjectile"] = "spores (creatures)", ["soundGun"] = "sound wave",
            ["blackArrow"] = "Black Arrow's shot", ["xal-001"] = "XAL-001's shot", ["bostonBotCold"] = "freezing blast (robots)",
        };

        /// <summary>"incendiaryBlob — burning blob (the incendiary traps')".</summary>
        public static string Attack(string name) => string.IsNullOrEmpty(name) ? "(none)" : Attacks.TryGetValue(name, out var t) ? $"{name} — {t}" : name;

        /// <summary>The attack name in an <see cref="Attack"/> text.</summary>
        public static string AttackOfChoice(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text == "(none)") return null;
            var i = text.IndexOf(" — ", StringComparison.Ordinal);
            return i < 0 ? text : text.Substring(0, i);
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// The item roughly as the game's tooltip lists it (the game draws it with its own fonts and colours): each line a kind
        /// (title, plain, good, bad, equip, ability, note, value) and its text.
        /// </summary>
        public static List<(string Style, string Text)> Tooltip(ItemDefinition item)
        {
            var lines = new List<(string, string)> { ("title", item.Name ?? "") , ("note", Kind(item)) };
            string P(double v) => (v * 100).ToString("0.#", Inv) + "%";
            if (item.IsWeapon)
            {
                foreach (var d in item.Damage) lines.Add(("plain", $"Damage: {d.Min}-{d.Max}" + (d.Type != "Mechanical" ? $" ({d.Type.ToLowerInvariant()})" : "")));
                lines.Add(("plain", $"Base action points: {item.ActionPoints} AP"));
                lines.Add(("plain", IsMelee(item) || item.Range <= 0 ? "Range: melee" : $"Range: {item.Range.ToString("0.#", Inv)} (optimal: {item.OptimalRange.ToString("0.#", Inv)})"));
                if (item.SpreadAngle.HasValue) lines.Add(("plain", $"Spread angle: {item.SpreadAngle}"));
                if (item.Precision != 0) lines.Add((item.Precision < 0 ? "bad" : "plain", $"Precision: {(item.Precision > 0 ? "+" : "")}{P(item.Precision)}"));
                if (item.BurstShots > 0) lines.Add(("plain", $"Burst shots: +{item.BurstShots}"));
                lines.Add(("plain", $"Critical chance: {P(item.CritChance)}"));
                lines.Add(("plain", $"Critical damage bonus: {P(item.CritDamage)}"));
                if (item.Strength > 0) lines.Add(("plain", $"Minimal strength: {item.Strength}"));
                if (item.Magazine > 0) lines.Add(("plain", $"Magazine capacity: {item.Magazine}"));
                if (item.EnergyPerShot > 0) lines.Add(("plain", $"Energy usage per shot: {item.EnergyPerShot.ToString("0.#", Inv)}"));
                foreach (var h in item.OnHit) lines.Add(("good", $"On hit: {h.Name} ({P(h.Chance)}{(h.Power != 1 ? $", power {h.Power}" : "")})"));
                if (item.SpecialAttack != null) lines.Add(("note", "Fires: " + Attack(item.SpecialAttack)));
            }
            if (item.IsArmor)
            {
                var r = item.Resistances;
                if (r.Count > 0)
                {
                    lines.Add(("plain", "Resistances:"));
                    foreach (var x in r) lines.Add(("plain", $"   {x.Type}: {x.Threshold}/{(x.Percent * 100).ToString("0", Inv)}%"));
                }
                if (item.ArmorPenalty > 0) lines.Add(("bad", $"Armor penalty: {(item.ArmorPenalty * 100).ToString("0", Inv)}%"));
                if (item.ArmorStrength > 0) lines.Add(("plain", $"Minimal strength: {item.ArmorStrength}"));
            }
            foreach (var e in item.Effects) lines.Add(("equip", "Equip: " + e.Words));
            var abilities = item.Abilities;
            if (abilities.Count > 0)
            {
                lines.Add(("plain", "Special abilities:"));
                var all = ItemAbilities.All(item.Game);
                foreach (var a in abilities) lines.Add(("ability", "   " + (all.TryGetValue(a, out var info) && !string.IsNullOrEmpty(info.Title) ? info.Title : a)));
            }
            if (item.Use is ItemUse use)
            {
                var what = use.Script == CampaignScripts.Mount ? "mounts a vehicle" : use.Script == CampaignScripts.Buff ? "gives a buff" : use.Script == CampaignScripts.RemoveBuff ? "ends a buff"
                    : use.Script != null ? "runs a script" : "runs jobs";
                lines.Add(("ability", $"Use: {use.Title} ({use.ActionPoints} AP{(use.Consumed ? ", used up" : "")}): {what}"));
                if (!string.IsNullOrEmpty(use.Description)) lines.Add(("note", "   " + use.Description));
                foreach (var e in use.Parameters.Where(p => p.Key.StartsWith(CampaignScripts.EffectPrefix, StringComparison.Ordinal) && p.Value != null).Select(p => p.Value))
                    lines.Add(("equip", "   " + StaticEffects.Words(e)));
            }
            if (!string.IsNullOrEmpty(item.Description)) lines.Add(("description", item.Description));
            lines.Add(("weight", $"Weight: {item.Weight.ToString("0.00", Inv)}"));
            if (item.Value.HasValue) lines.Add(("value", $"Value: {item.Value.Value.ToString("0", Inv)}"));
            return lines;
        }
    }
}
