using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Editor
{
    /// <summary>The inspector's words for what the game's own content does: entities' aspects, triggers, waypoints.</summary>
    public partial class MainWindow
    {
        // ----- Entities -----

        /// <summary>The sprites an entity shows, by model, e.g. "Floor\BuildingShadowX ×6" (composites included).</summary>
        private string Looks(object entity)
        {
            var models = _renderer.SpriteAspects(entity).Select(a => a.Get("SEA:M") as string).Where(m => !string.IsNullOrEmpty(m)).ToList();
            if (models.Count == 0)
                return entity.Prop("Aspects").Items().FirstOrDefault(a => TagOf(a) == "CEA")?.Get("CEA:M") as string ?? TagOf(entity);
            var looks = string.Join(", ", models.GroupBy(m => m).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));
            return IsComposite(entity) ? "composite: " + looks : looks;
        }

        private bool IsComposite(object entity) => entity.Prop("Aspects").Items().Any(a => TagOf(a) == "CEA4");

        /// <summary>Whether all of an entity's sprites are the game editor's markers (Floor\MetaTiles...), which the game doesn't draw.</summary>
        private bool IsEditorMarker(object entity)
        {
            var models = _renderer.SpriteAspects(entity).Select(a => a.Get("SEA:M") as string).ToList();
            return models.Count > 0 && models.All(_renderer.IsEditorMarker);
        }

        /// <summary>What an aspect means in the game, in words (empty for aspects without anything to say).</summary>
        private string AspectWords(object aspect, string tag)
        {
            const string indent = "\n   ";
            try
            {
                switch (tag)
                {
                    case "CEA4":
                        return " composite: " + string.Join(", ", aspect.Get("CEA4:C").Items().Where(p => p != null)
                            .Select(p => p.Get("SEA:M") as string).GroupBy(m => m).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));
                    case "DEA":
                        return $" door: sounds {aspect.Get("OCUEA:OS") ?? "none"} / {aspect.Get("OCUEA:CS") ?? "none"}" + UseJobs(aspect, indent);
                    case "CEA3":
                        return $" container (opens an inventory): sounds {aspect.Get("OCUEA:OS") ?? "none"} / {aspect.Get("OCUEA:CS") ?? "none"}" + UseJobs(aspect, indent);
                    case "PEA":
                        {
                            var parts = new List<string>();
                            void Add(string label, string key) { var list = Strings(aspect.Get(key)); if (list.Count > 0) parts.Add($"{label} {string.Join(", ", list)}"); }
                            Add("owners", "PEA:O"); Add("owner factions", "PEA:OF"); Add("protectors", "PEA:P"); Add("protector factions", "PEA:PF");
                            int mode = Convert.ToInt32(aspect.Get("PEA:PBM"));
                            string[] modes = { "nobody reacts", "protectors in the area who see it turn hostile", "every protector in the zone turns hostile", "the protector factions turn hostile" };
                            return " owned property" + indent + (parts.Count == 0 ? "no owners" : string.Join(indent, parts))
                                + indent + "used by someone else: " + (mode >= 0 && mode < modes.Length ? modes[mode] : $"mode {mode}");
                        }
                    case "IEA":
                        {
                            // Settings of the NPC's behaviour (PatrolRoute: waypoints it walks between; GuardLoc: where it stands guard).
                            var props = Properties(aspect.Get("IEA:C")).Where(p => p.Value != null && !(p.Value is string v && v.Length == 0) && !(p.Value is ICollection c && c.Count == 0)).ToList();
                            return props.Count == 0 ? "" : " behaviour: " + string.Join("; ", props.Select(p => $"{p.Name} {Words(p.Value, p.Name == "PatrolRoute" ? " → " : ", ")}"));
                        }
                }
            }
            catch (MissingMemberException) { }
            catch (InvalidCastException) { }
            return "";
        }

        /// <summary>Jobs a door or container runs when opened or closed (OCUEA:OOJ / OCUEA:OCJ).</summary>
        private string UseJobs(object aspect, string indent)
        {
            var open = aspect.Get("OCUEA:OOJ") as IList; var close = aspect.Get("OCUEA:OCJ") as IList;
            string Jobs(IList jobs) => string.Join("; ", jobs.Cast<object>().Select(j => _triggers.Describe(j, EntityName)));
            return (open?.Count > 0 ? indent + "when opened: " + Jobs(open) : "") + (close?.Count > 0 ? indent + "when closed: " + Jobs(close) : "");
        }

        /// <summary>A property collection's properties (PC:P → P:N, P:V).</summary>
        private static IEnumerable<(string Name, object Value)> Properties(object collection)
            => (collection?.Get("PC:P") as IEnumerable)?.Cast<object>().Where(p => p != null).Select(p => (p.Get("P:N") as string, p.Get("P:V")))
               ?? Enumerable.Empty<(string, object)>();

        private static List<string> Strings(object list) => (list as IEnumerable)?.Cast<object>().Where(x => x != null).Select(x => x.ToString()).ToList() ?? new List<string>();

        private string Words(object value, string separator = ", ")
        {
            switch (value)
            {
                case null: return "none";
                case string s: return s;
                case Guid g: return EntityName(g);
                case IEnumerable list: { var items = list.Cast<object>().Select(x => Words(x)).ToList(); return items.Count == 0 ? "none" : string.Join(separator, items); }
                default: return value.GetType().IsPrimitive || value.GetType().IsEnum ? value.ToString() : TagOf(value);
            }
        }

        // ----- Triggers -----

        /// <summary>A readable name for the kinds of trigger the game's zones use.</summary>
        private string TriggerKind(object trigger)
        {
            switch (TagOf(trigger))
            {
                case "JTR": return "runs jobs";
                case "RLET": return "random event";
                case "SQT": return "quest";
                case "DT": return "dialog";
                case "GTR": return "guarded area";
                case "ZTT": return "exit";
                default: return TagOf(trigger);
            }
        }

        /// <summary>A trigger's name without the code the game's editor appends ("RandomLocaleEventTrigger_21de42ff-...").</summary>
        private static string ShortName(string name) => name == null ? "" : Regex.Replace(name, @"_[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$", "");

        /// <summary>What a trigger made with the game's editor does (guarded areas and random events in words, others field by field).</summary>
        private string TriggerWords(object t)
        {
            try
            {
                switch (TagOf(t))
                {
                    case "GTR":
                        {
                            // a1w: when a character of a target faction is in the rectangle, each non-passive NPC of the guard
                            // factions (or one of the listed NPCs) that sees them, within D tiles if D > 0, turns hostile.
                            var who = Strings(t.Get("GTR:G")).Select(f => $"faction {f}")
                                .Concat(((t.Get("GTR:E") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>()).OfType<Guid>().Select(EntityName)).ToList();
                            int range = Convert.ToInt32(t.Get("GTR:D"));
                            var targets = Strings(t.Get("GTR:T"));
                            var intruder = targets.Count == 1 && targets[0] == "player" ? "the player" : targets.Count == 0 ? "nobody (add an intruder faction)" : "someone of " + string.Join(" or ", targets);
                            return $"Guarded area. When {intruder} is inside it, every NPC of {(who.Count == 0 ? "nobody" : string.Join(", ", who))} "
                                + $"who sees them{(range > 0 ? $" within {range} tiles" : "")} turns hostile (passive NPCs don't). "
                                + ((bool)t.Get("GTR:R") ? "Every time." : "Only the first time, then it switches off.")
                                + (t.Get("GTR:C") != null ? " Only while its condition holds (set in the game's editor)." : "");
                        }
                    case "RLET":
                        return $"Random event spot: the game can stage a random event here (event categories: {Words(t.Get("RLET:C"))}), so what happens differs between playthroughs.";
                }
            }
            catch (MissingMemberException) { }
            catch (InvalidCastException) { }
            var fields = SerializedFields(t).Where(f => !f.Key.StartsWith("T:", StringComparison.Ordinal)).ToList();
            return $"A kind of trigger the editor doesn't describe yet ({TagOf(t)}). Its settings:\n"
                + (fields.Count == 0 ? "none" : string.Join("\n", fields.Select(f => $"  {f.Key} = {f.Value}")));
        }

        /// <summary>An object's settings as the game saves them (serialization key and value), for kinds without words yet.</summary>
        private List<KeyValuePair<string, string>> SerializedFields(object o)
        {
            var result = new List<KeyValuePair<string, string>>();
            if (!(o is ISerializable serializable)) return result;
            try
            {
                var info = new SerializationInfo(o.GetType(), new FormatterConverter());
                serializable.GetObjectData(info, new StreamingContext(StreamingContextStates.All));
                foreach (SerializationEntry e in info)
                    if (e.Value != null && !(e.Value is Delegate))
                        result.Add(new KeyValuePair<string, string>(e.Name, Words(e.Value)));
            }
            catch (Exception) { }
            return result;
        }

        // ----- Waypoints -----

        /// <summary>Who uses a waypoint by name: NPCs' patrol routes in this area, exits of this zone and of the zones the check read.</summary>
        private string WaypointWords(object waypoint)
        {
            var name = (string)waypoint.Prop("Name");
            var lines = new List<string>();
            var entities = _area.Prop("Entities").Items().ToList();
            if (_doc.Layer != null)
            {
                try { entities.AddRange(Zones.LayerEntities(_doc.Layer, _area).Cast<object>()); }
                catch (InvalidOperationException) { }
            }
            foreach (var e in entities)
                foreach (var aspect in e.Prop("Aspects").Items().Where(a => TagOf(a) == "IEA"))
                    foreach (var (prop, value) in Properties(aspect.Get("IEA:C")))
                        if (value is string s ? s == name : value is IEnumerable list && list.Cast<object>().Any(x => x as string == name))
                            lines.Add($"• {e.Get("E2:N") as string ?? "an NPC"} patrols it ({prop}: {Words(value, " → ")})");
            foreach (var t in _area.Prop("Triggers").Items().Where(_doc.IsExit))
            {
                var (zone, point) = _doc.ExitDestination(t);
                if (string.Equals(zone, _doc.Name, StringComparison.OrdinalIgnoreCase) && point == name) lines.Add($"• exit '{t.Prop("Name")}' in this zone arrives here");
            }
            foreach (var x in ZoneCheck.KnownExitsInto(_doc.Name, _catalog).Where(x => x.Waypoint == name))
                lines.Add($"• exit '{x.Exit}' in {x.From} arrives here");
            if (lines.Count == 0)
                lines.Add("Nothing found: no NPC of this area patrols it, and no exit in this zone, the campaign's zones or the zones this zone's exits lead to arrives here. Game scripts and dialogs may still use it by name.");
            if (IsGeneratedName(name))
                lines.Insert(0, "Its name is a code: the game's editor made it as a patrol point.");
            return string.Join("\n", lines);
        }
    }
}
