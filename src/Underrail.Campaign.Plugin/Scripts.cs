using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Plugin
{
    /// <summary>
    /// The campaign scripts (<see cref="CampaignScripts"/>): added to the game's named-script table before its first lookup, as
    /// delegates of the game's own type that call <see cref="Run"/>. Items' uses, XJL jobs and status effects' actions run them.
    /// Every link into the game's code is in <see cref="ScriptLinks"/> (shared with the tools' bindings check).
    /// </summary>
    internal static class CampaignScriptHost
    {
        private static ScriptLinks _links;
        private static bool _registered;

        public static void Install(ScriptLinks links) => _links = links;

        /// <summary>Before the game's first named-script lookup: let the game fill its table (a lookup of a name it doesn't
        /// have), then add the campaign scripts.</summary>
        internal static void EnsureScripts(MethodBase __originalMethod)
        {
            if (_registered || _links == null) return;
            _registered = true;
            try
            {
                __originalMethod.Invoke(null, new object[] { CampaignScripts.Prefix + "init" });
                var table = (IDictionary)_links.ScriptTable.GetValue(null);
                foreach (var name in CampaignScripts.All) table[name] = MakeDelegate(name);
                CampaignPlugin.Logger.LogInfo($"Campaign scripts: {string.Join(", ", CampaignScripts.All)}");
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"Could not add the campaign scripts: {ex.GetBaseException()}");
            }
        }

        /// <summary>A delegate of the game's script type: (a, b, args) → Run(a, b, args, name).</summary>
        private static Delegate MakeDelegate(string name)
        {
            var invoke = _links.ScriptDelegate.GetMethod("Invoke");
            var ps = invoke.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
            var body = Expression.Call(typeof(CampaignScriptHost).GetMethod(nameof(Run), BindingFlags.Static | BindingFlags.Public),
                Expression.Convert(ps[0], typeof(object)), Expression.Convert(ps[1], typeof(object)), ps[2], Expression.Constant(name));
            return Expression.Lambda(_links.ScriptDelegate, body, ps).Compile();
        }

        public static void Run(object a, object b, Dictionary<string, object> args, string name)
        {
            try
            {
                args = args ?? new Dictionary<string, object>();
                var entity = new[] { b, a }.FirstOrDefault(IsPlayer) ?? new[] { b, a }.FirstOrDefault(e => _links.CharacterOf(_links.CreatureOf(e)) != null);
                var creature = _links.CreatureOf(entity);
                var character = _links.CharacterOf(creature);
                if (character == null) { CampaignPlugin.Logger.LogWarning($"{name}: no character to act on"); return; }
                switch (name)
                {
                    case CampaignScripts.Buff: Buff(character, args); break;
                    case CampaignScripts.RemoveBuff: RemoveBuff(character, Text(args, CampaignScripts.Code)); break;
                    case CampaignScripts.Mount: Mount(entity, character, creature, args); break;
                    case CampaignScripts.MountExpired: MountExpired(character, creature, args); break;
                    case CampaignScripts.MountRemoved: MountRemoved(character, creature, args); break;
                }
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"{name} failed: {ex.GetBaseException()}");
            }
        }

        /// <summary>A campaign buff's action (its expiry or removal), from the creature aspect whose status effect it is.</summary>
        public static void RunStatusAction(object creature, string name, object statusEffect)
        {
            try
            {
                var character = _links.CharacterOf(creature);
                if (character == null) { CampaignPlugin.Logger.LogWarning($"{name}: no character to act on"); return; }
                var args = new Dictionary<string, object> { ["StatusEffect"] = statusEffect };
                switch (name)
                {
                    case CampaignScripts.MountExpired: MountExpired(character, creature, args); break;
                    case CampaignScripts.MountRemoved: MountRemoved(character, creature, args); break;
                    default: CampaignPlugin.Logger.LogWarning($"{name}: not a status effect action"); break;
                }
            }
            catch (Exception ex)
            {
                CampaignPlugin.Logger.LogError($"{name} failed: {ex.GetBaseException()}");
            }
        }

        private static bool IsPlayer(object entity)
            => entity != null && entity.GetType().GetProperty("IsPlayer")?.GetValue(entity, null) is bool p && p;

        // ----- Buffs -----

        private static void Buff(object character, Dictionary<string, object> args)
        {
            var code = Text(args, CampaignScripts.Code);
            var existing = _links.Buffs(character, code);
            if (existing.Count > 0)
            {
                foreach (var e in existing) _links.RemoveStatus(character, e);
                if (Flag(args, CampaignScripts.Toggle)) { CampaignPlugin.Logger.LogInfo($"Buff {code} off"); return; }
            }
            var buff = _links.MakeBuff(code, Text(args, CampaignScripts.Name), Text(args, CampaignScripts.Icon), Effects(args), Text(args, CampaignScripts.Description),
                Number(args, CampaignScripts.Minutes));
            _links.AddBuff(character, buff);
            CampaignPlugin.Logger.LogInfo($"Buff {code} on ({Number(args, CampaignScripts.Minutes)} min)");
        }

        private static void RemoveBuff(object character, string code)
        {
            foreach (var e in _links.Buffs(character, code)) _links.RemoveStatus(character, e);
        }

        // ----- Mounts -----

        // The rider's state in the character's custom properties: "code|look before|item use's arguments are kept on the buff".
        private static void Mount(object entity, object character, object creature, Dictionary<string, object> args)
        {
            var code = Text(args, CampaignScripts.Code);
            // Riding (the buff is on), or still in the vehicle's look without it (the buff ended some other way): get off.
            if (_links.Buffs(character, code).Count > 0 || Get(_links.CustomPropertiesOf(character), CampaignScripts.MountState) != null)
            {
                Dismount(character, creature, code);
                return;
            }
            // The borrowed body must have sprites for the weapon in hand, or the rider is drawn as nothing.
            var sprites = Text(args, CampaignScripts.LookSprites);
            var weaponLook = _links.ActiveWeaponLook(character);
            if (sprites.Length > 0 && !HasSprites(sprites, weaponLook))
            {
                CampaignPlugin.Logger.LogInfo($"{code}: the look {sprites} has no sprites for the weapon look '{weaponLook}'");
                _links.Say(entity, "Put that weapon away to ride");
                return;
            }
            if (!Refuel(character, args, out var message)) { CampaignPlugin.Logger.LogInfo(message); _links.Say(entity, message); return; }
            Ride(character, creature, args);
        }

        /// <summary>The riding buff ran out: the next fuel item (a new buff with the same effects), or off the vehicle.</summary>
        private static void MountExpired(object character, object creature, Dictionary<string, object> args)
        {
            var buff = args.TryGetValue("StatusEffect", out var s) ? s : null;
            var buffCode = buff == null ? null : _links.CodeField.GetValue(buff) as string;
            var ride = buffCode == null ? null : Get(_links.CustomPropertiesOf(character), RideKey(buffCode)) as string;
            if (ride == null) { RestoreLook(character, creature); return; }
            var rideArgs = Unpack(buffCode.Substring("campaign.".Length), ride);
            if (!Refuel(character, rideArgs, out var message)) { CampaignPlugin.Logger.LogInfo($"{message}: off {rideArgs[CampaignScripts.Code]}"); Say(character, message); RestoreLook(character, creature); return; }
            CampaignPlugin.Logger.LogInfo($"Refuelled {rideArgs[CampaignScripts.Code]}");
            var effects = ((IEnumerable)_links.StaticEffects.GetValue(buff, null)).Cast<object>().ToList();
            for (int i = 0; i < effects.Count; i++) rideArgs[CampaignScripts.EffectPrefix + i] = effects[i];
            Ride(character, creature, rideArgs);
        }

        /// <summary>The riding buff was removed (dismounting, or by the game): the old look back, unless another ride goes on.</summary>
        private static void MountRemoved(object character, object creature, Dictionary<string, object> args)
        {
            var buff = args.TryGetValue("StatusEffect", out var s) ? s : null;
            var buffCode = buff == null ? null : _links.CodeField.GetValue(buff) as string;
            if (buffCode != null && _links.Buffs(character, buffCode.Substring("campaign.".Length)).Any(b => !ReferenceEquals(b, buff))) return;
            RestoreLook(character, creature);
        }

        private static void Dismount(object character, object creature, string code)
        {
            foreach (var e in _links.Buffs(character, code)) _links.RemoveStatus(character, e);
            RestoreLook(character, creature);
            CampaignPlugin.Logger.LogInfo($"Dismounted {code}");
        }

        private static void Ride(object character, object creature, Dictionary<string, object> args)
        {
            var code = Text(args, CampaignScripts.Code);
            var look = Text(args, CampaignScripts.Look);
            // The look to come back to (kept across refuels: only the first ride stores it).
            var props = _links.CustomPropertiesOf(character);
            if (Get(props, CampaignScripts.MountState) == null) Set(props, CampaignScripts.MountState, _links.LookOf(creature) ?? "");
            if (!string.IsNullOrEmpty(look)) _links.SetLook(creature, look);
            var minutes = string.IsNullOrEmpty(Text(args, CampaignScripts.Fuel)) ? 0 : Number(args, CampaignScripts.MinutesPerFuel);
            var buff = _links.MakeBuff(code, Text(args, CampaignScripts.Name), Text(args, CampaignScripts.Icon), Effects(args), Text(args, CampaignScripts.Description), minutes);
            _links.StatusEffect.GetProperty("ExpiredAction").SetValue(buff, CampaignScripts.MountExpired, null);
            _links.StatusEffect.GetProperty("RemovedAction").SetValue(buff, CampaignScripts.MountRemoved, null);
            // For refuelling when this buff runs out (its expiry action gets the buff, not the item): plain text only, as
            // the character's custom properties go into the save.
            Set(_links.CustomPropertiesOf(character), RideKey(CampaignScripts.BuffCode(code)), Pack(args));
            _links.AddBuff(character, buff);
            CampaignPlugin.Logger.LogInfo($"Riding {code}{(minutes > 0 ? $" ({minutes} min of fuel)" : "")}");
        }

        private static readonly string[] RideFields = { CampaignScripts.Look, CampaignScripts.Fuel, CampaignScripts.MinutesPerFuel, CampaignScripts.Name, CampaignScripts.Icon, CampaignScripts.Description };
        private const char Separator = '\u001f';
        private static string Pack(Dictionary<string, object> args) => string.Join(Separator.ToString(), RideFields.Select(f => Text(args, f).Replace(Separator, ' ')));
        private static Dictionary<string, object> Unpack(string code, string packed)
        {
            var parts = packed.Split(Separator);
            var args = new Dictionary<string, object> { [CampaignScripts.Code] = code };
            for (int i = 0; i < RideFields.Length && i < parts.Length; i++) args[RideFields[i]] = parts[i];
            return args;
        }

        /// <summary>Whether a sprite folder (Locale\Creatures\&lt;sprites&gt;) has the idle frames for a weapon look (id_&lt;look&gt;; id).</summary>
        private static bool HasSprites(string sprites, string weaponLook)
        {
            var asset = System.IO.Path.Combine(@"Locale\Creatures", sprites, weaponLook.Length > 0 ? "id_" + weaponLook : "id") + ".xnb";
            return CampaignPlugin.Overlay.Find(asset) != null || System.IO.File.Exists(System.IO.Path.Combine(CampaignPlugin.Overlay.DataRoot, asset));
        }

        private static string RideKey(string buffCode) => CampaignScripts.MountState + ":" + buffCode;

        private static bool Refuel(object character, Dictionary<string, object> args, out string message)
        {
            message = null;
            var fuel = Text(args, CampaignScripts.Fuel);
            if (string.IsNullOrEmpty(fuel) || Number(args, CampaignScripts.MinutesPerFuel) <= 0) return true;
            if (_links.UseUp(character, fuel)) return true;
            message = "Out of fuel";
            return false;
        }

        private static void RestoreLook(object character, object creature)
        {
            var props = _links.CustomPropertiesOf(character);
            if (Get(props, CampaignScripts.MountState) is string look)
            {
                if (look.Length > 0) _links.SetLook(creature, look);
                props.GetType().GetMethod("RemoveProperty").Invoke(props, new object[] { CampaignScripts.MountState });
            }
        }

        // ----- Helpers -----

        /// <summary>A message over the character's head: not wired yet (the log has it).</summary>
        private static void Say(object character, string message) { }

        private static object Get(object props, string name) => props.GetType().GetMethod("GetPropertyValue").Invoke(props, new object[] { name });
        private static void Set(object props, string name, object value) => props.GetType().GetMethod("SetPropertyValue").Invoke(props, new[] { name, value });

        private static string Text(Dictionary<string, object> args, string key) => args.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        private static int Number(Dictionary<string, object> args, string key)
            => args.TryGetValue(key, out var v) && v != null && int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        private static bool Flag(Dictionary<string, object> args, string key) => args.TryGetValue(key, out var v) && v is bool f && f;

        private static List<object> Effects(Dictionary<string, object> args)
            => args.Where(kv => kv.Key.StartsWith(CampaignScripts.EffectPrefix, StringComparison.Ordinal) && kv.Value != null && _links.EffectType.IsInstanceOfType(kv.Value))
                .OrderBy(kv => int.TryParse(kv.Key.Substring(CampaignScripts.EffectPrefix.Length), out var n) ? n : 0).Select(kv => kv.Value).ToList();
    }
}
