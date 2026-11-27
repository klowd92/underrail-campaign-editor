using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// The conditions and actions of dialogs (and triggers) that the editor makes and explains. All are game data, found by
    /// serialization tag and key, so they survive game updates. Others (scripted jobs, cutscenes, the game's many special checks)
    /// are kept as they are and described by their tag and values.
    /// </summary>
    public sealed class DialogLogic
    {
        private readonly GameRuntime _game;

        public DialogLogic(GameRuntime game) => _game = game;

        /// <summary>IntegerComparisonCondition's comparison (ICC:CT): 1 =, 2 &gt;, 3 &lt;, 4 &gt;=, 5 &lt;=, 6 ≠ (from its evaluation code).</summary>
        public static readonly string[] Comparisons = { "=", ">", "<", ">=", "<=", "≠" };

        // ----- Conditions -----

        /// <summary>The yes/no variable at <paramref name="path"/> (e.g. context.marta_met) is <paramref name="value"/>; unset counts as no.</summary>
        public object VariableIs(string path, bool value) => Condition("BC", c => { c.Set("CIC:P", path); c.Set("CIC:AD", true); c.Set("BC:V", value); });

        /// <summary>The number variable at <paramref name="path"/> compares to <paramref name="value"/> (unset counts as 0).</summary>
        public object NumberIs(string path, string comparison, int value) => Condition("ICC", c =>
        {
            c.Set("CIC:P", path); c.Set("CIC:AD", true); c.Set("ICC:V", value);
            c.Set("ICC:CT", Enum.ToObject(Data.Field(c.GetType(), "ICC:CT").FieldType, Array.IndexOf(Comparisons, comparison) + 1));
        });

        /// <summary>The player's skill (Persuasion, Intimidation, Mercantile, Hacking...) is at least <paramref name="value"/>.</summary>
        public object SkillAtLeast(string skill, int value) => Condition("MPMSC", c =>
        {
            c.Set("MPMSC:SN", Enum.Parse(Data.Field(c.GetType(), "MPMSC:SN").FieldType, skill, true));
            c.Set("MPMSC:MV", value);
        });

        /// <summary>The player's attribute (Strength, Intelligence...) is at least <paramref name="value"/>.</summary>
        public object AttributeAtLeast(string attribute, int value) => Condition("MPBAC", c =>
        {
            c.Set("MPBAC:BAN", Enum.Parse(Data.Field(c.GetType(), "MPBAC:BAN").FieldType, attribute, true));
            c.Set("MPBAC:MV", value);
        });

        /// <summary>The player carries at least <paramref name="count"/> of the item with code <paramref name="item"/>.</summary>
        public object HasItem(string item, int count) => Condition("PHIC", c => { c.Set("PHIC:IC", item); c.Set("PHIC:S", count); });

        public object PlayerGender(string gender) => Condition("PGC", c => c.Set("PGC:G", Enum.Parse(Data.Field(c.GetType(), "PGC:G").FieldType, gender, true)));

        /// <summary>All of (CAC) or any of (COC) the given conditions.</summary>
        public object Combine(bool all, IEnumerable<object> conditions) => Condition(all ? "CAC" : "COC", c =>
        {
            var list = (IList)c.Get("CC:EC");
            if (list == null) { list = (IList)Activator.CreateInstance(Data.Field(c.GetType(), "CC:EC").FieldType); c.Set("CC:EC", list); }
            foreach (var x in conditions) list.Add(x);
        });

        /// <summary>The conditions inside an all-of / any-of, or null for other conditions.</summary>
        public IList Parts(object condition) => IsTag(condition, "CC") ? (IList)condition.Get("CC:EC") : null;
        public bool IsAll(object condition) => IsTag(condition, "CAC");

        // ----- Actions -----

        public object SetVariable(string path, bool value) => Action("SBFV", a => { a.Set("SFVA:P", path); a.Set("SBFV:V", value); });
        public object SetNumber(string path, int value) => Action("SIFV", a => { a.Set("SFVA:P", path); a.Set("SIFV:V", value); });
        public object AddToNumber(string path, int value) => Action("MIFV", a => { a.Set("SFVA:P", path); a.Set("MIFV:V", value); });
        /// <summary>Starts the quest named <paramref name="quest"/> (data\Knowledge quests).</summary>
        public object StartQuest(string quest) => Action("SQA", a => a.Set("SQA:QN", quest));
        /// <summary>Completes a started quest: the journal moves it to done, the player gets its experience (C33).</summary>
        public object CompleteQuest(string quest) => Action("C33", a => a.Set("C33:QN", quest));
        /// <summary>Fails a started quest (C34).</summary>
        public object FailQuest(string quest) => Action("C34", a => a.Set("C34:QN", quest));
        public object TakeItem(string item, int count) => Action("RIFPA", a => { a.Set("RIFPA:IC", item); a.Set("RIFPA:S", count); });

        /// <summary>Gives the player <paramref name="count"/> of the item at a library path (e.g. currency\sgscredits), as the game's
        /// dialogs do it: a job action (EJA) running a give-items job (GIJ), see <see cref="TriggerLogic.GiveItem"/>.</summary>
        public object GiveItem(string itemPath, int count) => Action("EJA", a => a.Set("EJA:J", new TriggerLogic(_game).GiveItem(itemPath, count)));

        /// <summary>Takes the player to a zone, arriving at a waypoint (ZTA with an LR destination, like exits): a dialog
        /// can lead into a campaign's zones without an exit on the map.</summary>
        public object TravelTo(string zone, string waypoint) => Action("ZTA", a => a.Set("ZTA:D", Activator.CreateInstance(_game.TypeForTag("LR"), zone, waypoint)));

        /// <summary>Opens trading with the dialog's NPC (SBA): the NPC must be a merchant (a store, see <see cref="Merchants"/>).</summary>
        public object StartTrading() => Action("SBA", a => { });

        /// <summary>Gives the player experience (AE1). Classic experience only: with the oddity system the game gives nothing
        /// (oddity experience comes from oddities and quests).</summary>
        public object GiveExperience(int xp) => Action("AE1", a => a.Set("AE1:XP", xp));

        // ----- Words -----

        /// <summary>A condition or action in words, e.g. "context.marta_met is yes", "player's Persuasion ≥ 60".</summary>
        public string Describe(object o)
        {
            if (o == null) return "always";
            string Path() => (o.Get(IsTag(o, "CIC") ? "CIC:P" : "SFVA:P") as string) ?? "?";
            switch (Data.TagOf(_game, o.GetType()))
            {
                case "BC": return $"{Path()} is {((bool)o.Get("BC:V") ? "yes" : "no")}";
                case "ICC": return $"{Path()} {Comparisons[Math.Max(0, Math.Min(5, Convert.ToInt32(o.Get("ICC:CT"), CultureInfo.InvariantCulture) - 1))]} {o.Get("ICC:V")}";
                case "SC1": return $"{Path()} is \"{o.Get("SC1:V")}\"";
                case "MPMSC": return $"player's {Spaced(o.Get("MPMSC:SN"))} ≥ {o.Get("MPMSC:MV")}";
                case "MPBAC": return $"player's {Spaced(o.Get("MPBAC:BAN"))} ≥ {o.Get("MPBAC:MV")}";
                case "PHIC": return $"player has {o.Get("PHIC:S")} × {o.Get("PHIC:IC")}";
                case "PGC": return $"player is {o.Get("PGC:G")}".ToLowerInvariant();
                case "CAC":
                case "COC":
                    var parts = Parts(o)?.Cast<object>().Select(Describe).ToList() ?? new List<string>();
                    return parts.Count == 0 ? (IsAll(o) ? "all of: nothing" : "any of: nothing") : "(" + string.Join(IsAll(o) ? " and " : " or ", parts) + ")";
                case "SBFV": return $"set {Path()} to {((bool)o.Get("SBFV:V") ? "yes" : "no")}";
                case "SIFV": return $"set {Path()} to {o.Get("SIFV:V")}";
                case "MIFV": return $"add {o.Get("MIFV:V")} to {Path()}";
                case "SSFV": return $"set {Path()} to \"{o.Get("SSFV:V")}\"";
                case "SQA": return $"start quest {o.Get("SQA:QN")}";
                case "RIFPA": return $"take {o.Get("RIFPA:S")} × {o.Get("RIFPA:IC")} from the player";
                case "SBA": return "start trading (the NPC's store)";
                case "ZTA": return $"take the player to {o.Get("ZTA:D")?.Get("LR:LI")} (waypoint {o.Get("ZTA:D")?.Get("LR:EI")})";
                case "AE1": return $"give {o.Get("AE1:XP")} experience (classic only)";
                case "PIIAC": return $"player is {((bool)o.Get("PIIAC:I") ? "not " : "")}in area {o.Get("PIIAC:AN")}";
                case "C33": return $"complete quest {o.Get("C33:QN")}";
                case "C34": return $"fail quest {o.Get("C34:QN")}";
                case "PCA1": return $"play cutscene {o.Get("PCA1:WP")}";
                case "EJA":
                    var job = o.Get("EJA:J");
                    var jobTag = TagOf(job);
                    return jobTag == "XJL" ? $"run script {job.Get("XJL:J")}"
                        : jobTag == "GIJ" ? new TriggerLogic(_game).Describe(job)
                        : $"run game job {jobTag}" + (job != null && job.Get("J1:N") is string jn && jn.Length > 0 && !Guid.TryParse(jn, out _) ? $" \"{jn}\"" : "");
                default: return Generic(o);
            }
        }

        /// <summary>The kinds this editor makes, for pickers.</summary>
        public bool IsEditable(object o) => o != null && (IsGiveItems(o) || new[] { "BC", "ICC", "MPMSC", "MPBAC", "PHIC", "PGC", "SBFV", "SIFV", "MIFV", "SQA", "C33", "C34", "RIFPA", "AE1", "ZTA", "SBA" }
            .Contains(Data.TagOf(_game, o.GetType())));

        /// <summary>Also editable: a job action giving items (what <see cref="GiveItem"/> makes).</summary>
        private bool IsGiveItems(object o) => IsTag(o, "EJA") && TagOf(o.Get("EJA:J")) == "GIJ";

        public string TagOf(object o) => o == null ? null : Data.TagOf(_game, o.GetType());

        /// <summary>Names of the player's skills and attributes the checks accept (the game's enums).</summary>
        public string[] Skills => Enum.GetNames(Data.Field(_game.TypeForTag("MPMSC"), "MPMSC:SN").FieldType);
        public string[] Attributes => Enum.GetNames(Data.Field(_game.TypeForTag("MPBAC"), "MPBAC:BAN").FieldType);
        public string[] Genders => Enum.GetNames(Data.Field(_game.TypeForTag("PGC"), "PGC:G").FieldType);

        /// <summary>Variables (the paths of variable conditions and actions) used in a dialog, to offer them again.</summary>
        public IEnumerable<string> Variables(DialogDocument doc)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            void Add(object o)
            {
                if (o == null) return;
                if (IsTag(o, "CIC") && o.Get("CIC:P") is string p) found.Add(p);
                if (IsTag(o, "SFVA") && o.Get("SFVA:P") is string q) found.Add(q);
                if (Parts(o) is IList list) foreach (var x in list) Add(x);
            }
            foreach (var n in doc.Nodes())
            {
                Add(n.Condition);
                if (n.Actions != null) foreach (var a in n.Actions) Add(a);
            }
            return found.OrderBy(v => v, StringComparer.OrdinalIgnoreCase);
        }

        private object Condition(string tag, Action<object> fill)
        {
            var c = Activator.CreateInstance(_game.TypeForTag(tag));
            fill(c);
            return c;
        }

        private object Action(string tag, Action<object> fill)
        {
            var a = Activator.CreateInstance(_game.TypeForTag(tag));
            a.Set("BA:N", Guid.NewGuid().ToString());
            fill(a);
            return a;
        }

        private bool IsTag(object o, string tag) => o != null && _game.TypeForTag(tag).IsInstanceOfType(o);

        private static string Spaced(object enumValue)
        {
            var s = enumValue?.ToString() ?? "?";
            return string.Concat(s.Select((ch, i) => i > 0 && char.IsUpper(ch) && !char.IsUpper(s[i - 1]) ? " " + ch : ch.ToString()));
        }

        /// <summary>A condition or action the editor doesn't make: its tag and its simple values (texts, numbers, yes/no).</summary>
        private string Generic(object o)
        {
            var values = new List<string>();
            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var v = f.GetValue(o);
                    if (v is string s && s.Length > 0 && !Guid.TryParse(s, out _)) values.Add($"\"{s}\"");
                    else if (v != null && (v.GetType().IsPrimitive || v.GetType().IsEnum) && !(v is bool)) values.Add(Convert.ToString(v, CultureInfo.InvariantCulture));
                }
            return $"game {(IsTag(o, "BA") ? "action" : "condition")} {TagOf(o)}" + (values.Count > 0 ? ": " + string.Join(", ", values.Distinct().Take(6)) : "");
        }
    }
}
