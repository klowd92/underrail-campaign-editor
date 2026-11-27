using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Underrail.Campaign.Core;
using XPoint = Microsoft.Xna.Framework.Point;

namespace Underrail.Campaign.Editor
{
    /// <summary>Script triggers (the Trigger tool and the inspector's trigger panel): requirements and jobs, with undo.</summary>
    public partial class MainWindow
    {
        private TriggerLogic _triggerLogic;
        private DialogLogic _conditionLogic;
        private TriggerLogic _triggers => _triggerLogic ?? (_triggerLogic = new TriggerLogic(_game));
        private DialogLogic _conditions => _conditionLogic ?? (_conditionLogic = new DialogLogic(_game));
        private ScriptTrigger _script;

        private void AddScriptTrigger(int x, int y, int w, int h)
        {
            var t = _doc.AddScriptTrigger(_area, UniqueTriggerName("Trigger"), new XPoint(x, y), w, h);
            var trigger = t.Trigger;
            _undo.Add("adding a trigger",
                undo: () => { _doc.DeleteTrigger(_area, trigger); if (_selected == trigger) _selected = null; },
                redo: () => _doc.RestoreTrigger(_area, trigger));
            RefreshMarkers();
            Select(trigger);
            Changed();
            Status.Text = $"Trigger {t.Name} at {x},{y} ({w}×{h}). In the inspector: what it requires and what it does when the player steps in.";
        }

        private void FillScript(object trigger)
        {
            _script = _triggers.View(trigger);
            ScriptFields.Visibility = _script == null ? Visibility.Collapsed : Visibility.Visible;
            if (_script == null) return;
            ToGuardedButton.Visibility = _script.Condition == null && _script.OnEnter.Count == 0 && _script.OnLeave.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            // The pickers list this area's NPCs, the campaign's dialogs and the zone's variables: rebuild them for the selection.
            ScriptConditionMaker.Children.Clear(); EnterJobMaker.Children.Clear(); LeaveJobMaker.Children.Clear();
            BuildTriggerMakers();
            RepeatBox.IsChecked = _script.Repeat;
            PlayerOnlyBox.IsChecked = _script.PlayerOnly;
            var c = _script.Condition;
            var parts = c == null ? new List<object>() : _conditions.Parts(c)?.Cast<object>().ToList() ?? new List<object> { c };
            ScriptConditionList.ItemsSource = parts.Count == 0 ? new[] { Note("Always.") } : parts.Select(p => LogicRow(_conditions.Describe(p), () => RemoveScriptCondition(p))).ToList();
            ScriptAnyOfBox.Visibility = parts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            ScriptAnyOfBox.IsChecked = c != null && _conditions.Parts(c) != null && !_conditions.IsAll(c);
            EnterJobList.ItemsSource = JobRows(_script.OnEnter);
            LeaveJobList.ItemsSource = JobRows(_script.OnLeave);
        }

        private List<FrameworkElement> JobRows(IList jobs)
            => jobs == null || jobs.Count == 0 ? new List<FrameworkElement> { Note("Nothing.") }
                : jobs.Cast<object>().Select(j => LogicRow(_triggers.Describe(j, EntityName), () => ScriptEdit("removing a job", () => jobs.Remove(j), () => jobs.Add(j)))).ToList();

        /// <summary>A placed entity's name by id (the NPC a dialog job talks with).</summary>
        private string EntityName(Guid id)
        {
            var e = _scene?.Entities.FirstOrDefault(x => x.Get("E2:I") is Guid g && g == id);
            return e == null ? "an NPC not in this area" : (e.Get("E2:N") as string ?? "an NPC");
        }

        private FrameworkElement Note(string text) => new TextBlock { Text = text, Foreground = (Brush)FindResource("Dim") };

        private FrameworkElement LogicRow(string text, Action remove)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var x = new Button { Content = "", FontFamily = (FontFamily)FindResource("IconFont"), Padding = new Thickness(6, 2, 6, 2), ToolTip = "Remove" };
            x.Click += (s, e) => remove();
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
            row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        /// <summary>A change of the selected trigger's logic, with undo.</summary>
        private void ScriptEdit(string name, Action redo, Action undo)
        {
            redo();
            _undo.Add(name, undo: () => { undo(); _doc.TouchZone(); }, redo: () => { redo(); _doc.TouchZone(); });
            _doc.TouchZone();
            FillScript(_selected);
            Changed();
        }

        private void SetScriptCondition(object condition)
        {
            var s = _script;
            var before = s.Condition;
            ScriptEdit("changing a trigger's requirements", () => s.Condition = condition, () => s.Condition = before);
        }

        private void RemoveScriptCondition(object part)
        {
            var c = _script.Condition;
            var parts = _conditions.Parts(c)?.Cast<object>().Where(p => p != part).ToList();
            SetScriptCondition(parts == null || c == part ? null : parts.Count == 0 ? null : parts.Count == 1 ? parts[0] : _conditions.Combine(_conditions.IsAll(c), parts));
        }

        private void AddScriptCondition(object condition)
        {
            if (_script == null) return;
            var c = _script.Condition;
            SetScriptCondition(c == null ? condition : _conditions.Combine(_conditions.Parts(c) == null || _conditions.IsAll(c),
                (_conditions.Parts(c)?.Cast<object>() ?? new[] { c }).Concat(new[] { condition }).ToList()));
        }

        private void OnScriptAnyOf(object sender, RoutedEventArgs e)
        {
            var parts = _script == null ? null : _conditions.Parts(_script.Condition);
            if (parts == null) return;
            SetScriptCondition(_conditions.Combine(ScriptAnyOfBox.IsChecked != true, parts.Cast<object>().ToList()));
        }

        private void OnScriptFlags(object sender, RoutedEventArgs e)
        {
            if (_script == null) return;
            var s = _script;
            bool repeat = RepeatBox.IsChecked == true, player = PlayerOnlyBox.IsChecked == true, r0 = s.Repeat, p0 = s.PlayerOnly;
            ScriptEdit("changing a trigger", () => { s.Repeat = repeat; s.PlayerOnly = player; }, () => { s.Repeat = r0; s.PlayerOnly = p0; });
        }

        // ----- Pickers -----

        private List<string> _dialogNames = new List<string>();

        private void BuildTriggerMakers()
        {
            RefreshDialogNames();
            ScriptConditionMaker.Children.Add(UI.LogicMaker.Build(new[]
            {
                new UI.LogicKind("a yes/no variable is…", new[] { "variable", "yes/no" }, get => _conditions.VariableIs(get("variable"), get("yes/no") == "yes")),
                new UI.LogicKind("a number variable compares…", new[] { "variable", "comparison", "number" }, get => _conditions.NumberIs(get("variable"), get("comparison"), int.Parse(get("number")))),
                new UI.LogicKind("the player's skill is at least…", new[] { "skill", "number" }, get => _conditions.SkillAtLeast(get("skill"), int.Parse(get("number")))),
                new UI.LogicKind("the player's attribute is at least…", new[] { "attribute", "number" }, get => _conditions.AttributeAtLeast(get("attribute"), int.Parse(get("number")))),
                new UI.LogicKind("the player has an item", new[] { "item", "count" }, get => _conditions.HasItem(ItemRef(get("item"), false), int.Parse(get("count")))),
            }, AddScriptCondition, LogicChoices, TriggerVariables, t => Status.Text = t));
            EnterJobMaker.Children.Add(UI.LogicMaker.Build(JobKinds(), j => AddJob(_script?.OnEnter, j), LogicChoices, TriggerVariables, t => Status.Text = t));
            LeaveJobMaker.Children.Add(UI.LogicMaker.Build(JobKinds(), j => AddJob(_script?.OnLeave, j), LogicChoices, TriggerVariables, t => Status.Text = t));
        }

        private void RefreshDialogNames()
        {
            var root = Path.Combine(_game.DataDirectory, "Dialogs");
            _dialogNames = DialogNames(root);
        }

        private static List<string> DialogNames(string r) => Directory.Exists(r) ? Directory.GetFiles(r, "*.udlg", SearchOption.AllDirectories)
            .Select(f => Path.ChangeExtension(f.Substring(r.Length).TrimStart('\\'), null)).ToList() : new List<string>();

        private Items _itemCatalog;
        private Items ItemCatalog => _itemCatalog ?? (_itemCatalog = new Items(_game));

        /// <summary>An item picked or typed in a maker: its library path or its code.</summary>
        private string ItemRef(string text, bool path)
            => (ItemCatalog.Resolve(text) is ItemInfo i ? (path ? i.Path : i.Code) : null) ?? throw new ArgumentException($"no item '{text}' (pick one from the list)");

        /// <summary>The lists the makers offer for their choice fields.</summary>
        private IList<string> LogicChoices(string f)
        {
            switch (f)
            {
                case "skill": return _conditions.Skills;
                case "attribute": return _conditions.Attributes;
                case "gender": return _conditions.Genders;
                case "dialog": return DialogNames(Path.Combine(CampaignFolder, "data", "Dialogs")).Concat(_dialogNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                case "npc": return new[] { Narration }.Concat(Npcs().Select(n => n.Label)).ToList();
                case "quest": return CampaignQuests.Names(_game, CampaignFolder);
                case "item": return ItemCatalog.Labels();
                case "zone": return ZoneDocument.Catalog(_game, Directory.Exists(CampaignFolder) ? new[] { CampaignFolder } : new string[0]).Select(z => z.Name).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                case "faction": return Factions();
                case "npc id": return NpcCharacterIds();
                case "category": return PlacedObject.LootCategories(_game);
                case "patrol point": return _doc == null ? new List<string>() : _doc.Waypoints(_area).Select(w => (string)w.Prop("Name")).OrderBy(n => IsGeneratedName(n)).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                default: return null;
            }
        }

        /// <summary>The jobs a trigger, a door or a container can run.</summary>
        private UI.LogicKind[] JobKinds() => new[]
        {
            new UI.LogicKind("set a yes/no variable", new[] { "variable", "yes/no" }, get => _triggers.SetVariable(get("variable"), get("yes/no") == "yes")),
            new UI.LogicKind("set a number variable", new[] { "variable", "number" }, get => _triggers.SetVariable(get("variable"), int.Parse(get("number")))),
            new UI.LogicKind("start a dialog", new[] { "dialog", "npc" }, get =>
            {
                var npc = Npcs().FirstOrDefault(n => n.Label == get("npc")).Id;
                return _triggers.StartDialog(get("dialog"), npc, npc == null ? " " : null);   // narration: a blank speaker name
            }),
            new UI.LogicKind("give the player an item", new[] { "item", "count" }, get => _triggers.GiveItem(ItemRef(get("item"), true), int.Parse(get("count")))),
            new UI.LogicKind("take them to a zone", new[] { "zone", "waypoint" }, get => _triggers.TravelTo(get("zone"), get("waypoint"))),
            new UI.LogicKind("start a quest", new[] { "quest" }, get => _triggers.StartQuest(get("quest"))),
            new UI.LogicKind("complete a quest (gives its experience)", new[] { "quest" }, get => _triggers.CompleteQuest(get("quest"))),
            new UI.LogicKind("fail a quest", new[] { "quest" }, get => _triggers.FailQuest(get("quest"))),
        };

        private void AddJob(IList jobs, object job)
        {
            if (jobs == null) return;
            ScriptEdit("adding a job", () => jobs.Add(job), () => jobs.Remove(job));
        }

        /// <summary>The choice for a dialog nobody speaks (a scene, a sign).</summary>
        private const string Narration = "nobody (narration)";

        /// <summary>Creatures placed in this area, to talk with (by name and entity id).</summary>
        private List<(string Label, Guid? Id)> Npcs()
            => _scene == null ? new List<(string, Guid?)>()
                : _scene.Entities.Where(IsCreature).Select(e =>
                {
                    var l = (Microsoft.Xna.Framework.Vector3)e.Prop("Location");
                    return ($"{e.Get("E2:N") as string ?? "creature"} (tile {l.X:0}, {l.Y:0})", e.Get("E2:I") as Guid?);
                }).ToList();

        /// <summary>Variables the zone's triggers use, to offer them again.</summary>
        private IEnumerable<string> TriggerVariables()
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            if (_doc == null) return found;
            for (int i = 0; i < _doc.AreaCount; i++)
                foreach (var t in _doc.Area(i).Prop("Triggers").Items().Select(_triggers.View).Where(v => v != null))
                {
                    void Add(object c)
                    {
                        if (c == null) return;
                        if (_conditions.Parts(c) is IList list) foreach (var x in list) Add(x);
                        else if (_game.TypeForTag("CIC").IsInstanceOfType(c) && c.Get("CIC:P") is string p) found.Add(p);
                    }
                    Add(t.Condition);
                    foreach (var j in t.OnEnter.Cast<object>().Concat(t.OnLeave.Cast<object>()))
                        if (_game.TypeForTag("SGPJ").IsInstanceOfType(j))
                            foreach (var p in j.Get("SGPJ:P")?.Get("PC:P").Items() ?? Enumerable.Empty<object>()) found.Add("context." + p.Get("P:N"));
                }
            return found.OrderBy(v => v, StringComparer.OrdinalIgnoreCase);
        }
    }
}
