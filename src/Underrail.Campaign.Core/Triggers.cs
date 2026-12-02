using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// A script trigger (tag JTR, the game's "job trigger"): a rectangle that, when someone enters (or leaves), runs jobs if its
    /// condition holds. From its code: JTR:C condition (the dialogs' kinds), JTR:EJ jobs on entering, JTR:XJ on leaving,
    /// JTR:R repeat (off: runs once, then switches itself off), JTR:U switch off when the condition fails, JTR:PO player only.
    /// </summary>
    public sealed class ScriptTrigger
    {
        internal ScriptTrigger(object trigger) => Trigger = trigger;

        public object Trigger { get; }
        public string Name { get => (string)Trigger.Prop("Name"); set => Trigger.SetProp("Name", value); }
        public object Condition { get => Trigger.Get("JTR:C"); set => Trigger.Set("JTR:C", value); }
        public bool Repeat { get => (bool)Trigger.Get("JTR:R"); set => Trigger.Set("JTR:R", value); }
        public bool PlayerOnly { get => (bool)Trigger.Get("JTR:PO"); set => Trigger.Set("JTR:PO", value); }
        public IList OnEnter => (IList)Trigger.Get("JTR:EJ");
        public IList OnLeave => (IList)Trigger.Get("JTR:XJ");
    }

    /// <summary>
    /// A guarded area (GTR, the game's class a1w): when a character of a target faction (GTR:T, usually "player") is inside, every
    /// non-passive NPC of a guard faction (GTR:G) or listed by entity id (GTR:E) who sees them, within GTR:D tiles if more than 0,
    /// turns hostile. GTR:R repeat; GTR:C a condition (kept, not edited here).
    /// </summary>
    public sealed class GuardedArea
    {
        internal GuardedArea(object trigger) => Trigger = trigger;

        public object Trigger { get; }
        public List<string> Guards => (List<string>)Trigger.Get("GTR:G");
        public List<string> Targets => (List<string>)Trigger.Get("GTR:T");
        public bool Repeat { get => (bool)Trigger.Get("GTR:R"); set => Trigger.Set("GTR:R", value); }
        /// <summary>How far (tiles) a guard may be; 0: anywhere they can see the intruder from.</summary>
        public int Range { get => (int)Trigger.Get("GTR:D"); set => Trigger.Set("GTR:D", Math.Max(0, value)); }
    }

    /// <summary>
    /// Script triggers and their jobs (the game's trigger actions). Jobs made here: set variables (SGPJ, the game's global
    /// properties: the dialogs' context.&lt;name&gt; variables), start a dialog with an NPC (SIJ), start / complete / fail a quest
    /// (SQJ0, CQJ0, FQJ0). Others are kept and described by tag and values.
    /// </summary>
    public sealed class TriggerLogic
    {
        private readonly GameRuntime _game;

        public TriggerLogic(GameRuntime game) => _game = game;

        public bool IsScriptTrigger(object trigger) => trigger != null && _game.TypeForTag("JTR").IsInstanceOfType(trigger);

        public ScriptTrigger View(object trigger) => IsScriptTrigger(trigger) ? new ScriptTrigger(trigger) : null;

        /// <summary>A new script trigger in an area: player only, once, nothing to do yet.</summary>
        public ScriptTrigger Add(object area, string name, Point location, int width, int height)
        {
            var t = Activator.CreateInstance(_game.TypeForTag("JTR"));
            t.SetProp("Name", name);
            t.SetProp("Location", location);
            t.SetProp("Size", Activator.CreateInstance(_game.TypeForTag("S"), width, height));
            t.SetProp("Layer", 0);
            t.SetProp("Area", area);
            t.Set("JTR:R", false);
            t.Set("JTR:PO", true);
            foreach (var key in new[] { "JTR:EJ", "JTR:XJ", "JTR:MJ", "JTR:TJ" })
                if (t.Get(key) == null) t.Set(key, Activator.CreateInstance(Data.Field(t.GetType(), key).FieldType));
            ((IList)area.Prop("Triggers")).Add(t);
            return new ScriptTrigger(t);
        }

        public bool IsGuardedArea(object trigger) => trigger != null && _game.TypeForTag("GTR").IsInstanceOfType(trigger);

        public GuardedArea Guarded(object trigger) => IsGuardedArea(trigger) ? new GuardedArea(trigger) : null;

        /// <summary>
        /// A new guarded area, as the game's (cc22's GuardedBurglar1): the player is the target, every time, no range limit.
        /// <paramref name="index"/>: where in the area's trigger list (to replace another trigger in place), -1 at the end.
        /// </summary>
        public GuardedArea AddGuardedArea(object area, string name, Point location, int width, int height, IEnumerable<string> guards, int index = -1)
        {
            var t = Activator.CreateInstance(_game.TypeForTag("GTR"));
            t.SetProp("Name", name);
            t.SetProp("Location", location);
            t.SetProp("Size", Activator.CreateInstance(_game.TypeForTag("S"), width, height));
            t.SetProp("Layer", 0);
            t.SetProp("Area", area);
            var g = new GuardedArea(t) { Repeat = true };
            t.Set("GTR:P", true);
            g.Targets.Add("player");
            g.Guards.AddRange(guards ?? Enumerable.Empty<string>());
            var list = (IList)area.Prop("Triggers");
            if (index >= 0 && index <= list.Count) list.Insert(index, t); else list.Add(t);
            return g;
        }

        // ----- Jobs -----

        /// <summary>Sets game variables: yes/no (bool) or numbers (int). Names as dialogs write them (context.x) or bare (x).</summary>
        public object SetVariable(string variable, object value) => Job("SGPJ", j =>
        {
            var properties = j.Get("SGPJ:P");
            if (properties == null)
            {
                properties = Activator.CreateInstance(_game.Assembly.GetType("Ouroboros.Common.Data.PropertyCollection", true));
                j.Set("SGPJ:P", properties);
            }
            properties.GetType().GetMethod("SetPropertyValue").Invoke(properties, new[] { Bare(variable), value });
        });

        /// <summary>Starts a dialog (path below data\Dialogs) with the placed NPC whose entity id is <paramref name="npc"/>.
        /// Without one, <paramref name="speaker"/> (SIJ:OIAN, the speaker's name) must be set: the game's job (a72.ym in 1.3.1.2)
        /// then takes the speaker from its second argument and dereferences it: null from a script trigger (a crash); a usable
        /// object hands itself, a layer entity, which works. A null partner is fine past that point (the dialog controller checks).</summary>
        public object StartDialog(string dialog, Guid? npc, string speaker = null)
        {
            if (npc == null && string.IsNullOrEmpty(speaker))
                throw new ArgumentException("a dialog without an NPC needs a speaker name (the game crashes otherwise)");
            return Job("SIJ", j => { j.Set("SIJ:D", dialog); j.Set("SIJ:O", npc); if (speaker != null) j.Set("SIJ:OIAN", speaker); });
        }

        public object StartQuest(string quest) => Job("SQJ0", j => j.Set("SQJ0:QN", quest));
        public object CompleteQuest(string quest) => Job("CQJ0", j => j.Set("CQJ0:QN", quest));
        public object FailQuest(string quest) => Job("FQJ0", j => j.Set("FQJ0:QN", quest));

        /// <summary>Takes whoever entered to a zone, arriving at a waypoint (ZTJ, the job the game's scripted events use; its
        /// destination is an LR, like exits and the dialog action ZTA).</summary>
        /// <summary>Heals the one the job acts on (the trigger's enterer, the item's user) by an amount of health (the game's HJ).</summary>
        public object Heal(int amount) => Job("HJ", j => j.Set("HJ:A", amount));

        /// <summary>Changes a character's faction (the game's CSFJ: a placed NPC by entity id, else the one the job acts on), e.g.
        /// to a hostile faction so the NPC fights.</summary>
        public object SetFaction(string faction, Guid? npc) => Job("CSFJ", j => { j.Set("CSFJ:TF", faction); if (npc != null) j.Set("CSFJ:I", npc); });

        public object TravelTo(string zone, string waypoint) => Job("ZTJ", j => j.Set("ZTJ:D", Activator.CreateInstance(_game.TypeForTag("LR"), zone, waypoint)));

        /// <summary>Gives the player <paramref name="count"/> of the item at a library path (data\Rules\Items\&lt;path&gt;.item), as
        /// the game's jobs do: GIJ:SI an item container (IC) holding the item, GIJ:GT the player's party (the enum's 4th value,
        /// what the game's dialogs use), GIJ:PEFP on (the "item received" message).</summary>
        public object GiveItem(string itemPath, int count) => Job("GIJ", j =>
        {
            var container = j.Get("GIJ:SI") ?? Activator.CreateInstance(_game.TypeForTag("IC"));
            var item = new Items(_game).Make(itemPath, count);
            var add = container.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                .Single(m => m.ReturnType == typeof(void) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { Items.ItemType(_game.Assembly.GetTypes()), typeof(bool) }));
            add.Invoke(container, new object[] { item, false });
            j.Set("GIJ:SI", container);
            j.Set("GIJ:GT", Enum.ToObject(Data.Field(j.GetType(), "GIJ:GT").FieldType, PlayerParty));
            j.Set("GIJ:PEFP", true);
        });

        /// <summary>GIJ:GT, who receives: 3 = the player's party (the game's dialogs: all 119 that give items use it).</summary>
        public const int PlayerParty = 3;

        /// <summary>A job in words.</summary>
        public string Describe(object job, Func<Guid, string> entityName = null)
        {
            if (job == null) return "nothing";
            switch (Data.TagOf(_game, job.GetType()))
            {
                case "SGPJ":
                    var props = job.Get("SGPJ:P")?.Get("PC:P").Items().Select(p => $"set context.{p.Get("P:N")} to {Value(p.Get("P:V"))}").ToList() ?? new List<string>();
                    return props.Count == 0 ? "set no variables" : string.Join("; ", props);
                case "SIJ":
                    var npc = job.Get("SIJ:O") as Guid?;
                    var speaker = job.Get("SIJ:OIAN") as string;
                    return $"start dialog {job.Get("SIJ:D")}" + (npc != null ? $" with {entityName?.Invoke(npc.Value) ?? npc.Value.ToString()}"
                        : !string.IsNullOrEmpty(speaker) ? (string.IsNullOrWhiteSpace(speaker) ? " as narration" : $" as narration by '{speaker}'")
                        : " with nobody (crashes the game: no speaker name)");
                case "SQJ0": return $"start quest {job.Get("SQJ0:QN")}";
                case "ZTJ": return $"take them to {job.Get("ZTJ:D")?.Get("LR:LI")} (waypoint {job.Get("ZTJ:D")?.Get("LR:EI")})";
                case "GIJ":
                    var given = (job.Get("GIJ:SI") as IEnumerable)?.Cast<object>().ToList() ?? ItemsIn(job.Get("GIJ:SI"));
                    var words = given.Select(i => $"{i.Prop("Stacks")} × {ItemName(i)}").ToList();
                    return words.Count == 0 ? "give items (from a list)" : "give " + string.Join(", ", words) + (Convert.ToInt32(job.Get("GIJ:GT")) == PlayerParty ? "" : " (to the one who entered)");
                case "CQJ0": return $"complete quest {job.Get("CQJ0:QN")}";
                case "FQJ0": return $"fail quest {job.Get("FQJ0:QN")}";
                case "XJL": return $"run script {job.Get("XJL:J")}";
                case "PCJ": return $"play cutscene {job.Get("PCJ:CWP")}";
                case "SEJ": return $"spawn {job.Get("SEJ:BP")}";
                case "HJ": return $"heal {job.Get("HJ:A")}";
                case "CSFJ":
                    var who = job.Get("CSFJ:I") is Guid g ? (entityName?.Invoke(g) ?? g.ToString()) : "them";
                    return $"set {who}'s faction to {job.Get("CSFJ:TF")}";
                case "SGV":
                case "SGV2":
                    var tag = Data.TagOf(_game, job.GetType());
                    var count = (job.Get(tag + ":E") as IList)?.Count ?? 0;
                    return $"{((bool)job.Get(tag + ":V") ? "show" : "hide")} {count} parts of the map (roofs, walls)";
                default: return $"game job {Data.TagOf(_game, job.GetType())}";
            }
        }

        private static List<object> ItemsIn(object container)
        {
            if (container == null) return new List<object>();
            var m = container.GetType().GetMethods().FirstOrDefault(x => x.GetParameters().Length == 0 && x.ReturnType.IsGenericType && x.ReturnType.GetGenericTypeDefinition() == typeof(List<>));
            return m == null ? new List<object>() : ((IEnumerable)m.Invoke(container, null)).Cast<object>().ToList();
        }

        private string ItemName(object item)
        {
            var path = item.Prop("DefinitionProvider")?.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                .Where(f => f.FieldType == typeof(string)).Select(f => f.GetValue(item.Prop("DefinitionProvider")) as string).FirstOrDefault(v => v != null);
            var info = path == null ? null : new Items(_game).Find(path);
            return info != null ? $"{info.Name} ({info.Path})" : path ?? "an item";
        }

        /// <summary>Game variables are the global properties: a dialog's context.x is the property x.</summary>
        public static string Bare(string variable) => variable.StartsWith("context.", StringComparison.Ordinal) ? variable.Substring("context.".Length) : variable;

        private static string Value(object v) => v is bool b ? (b ? "yes" : "no") : Convert.ToString(v, CultureInfo.InvariantCulture);

        private object Job(string tag, Action<object> fill)
        {
            var j = Activator.CreateInstance(_game.TypeForTag(tag));
            fill(j);
            return j;
        }
    }
}
