using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Underrail.Campaign.Core;
using XPoint = Microsoft.Xna.Framework.Point;

namespace Underrail.Campaign.Editor
{
    /// <summary>
    /// Doors and containers in the inspector: owner (who may use it, who protects it, how they react), lock, contents, sounds
    /// and jobs on opening and closing. Guarded areas: who guards them. Every change can be undone.
    /// </summary>
    public partial class MainWindow
    {
        // ----- Shared -----

        /// <summary>A change of the selected entity's data, with undo (the zone or layer it lives in is marked changed).</summary>
        private void ObjectEdit(string name, Action redo, Action undo)
        {
            var entity = _selected;
            var area = _area;
            redo();
            _undo.Add(name, undo: () => { undo(); _doc.Touch(area, entity); }, redo: () => { redo(); _doc.Touch(area, entity); });
            _doc.Touch(area, entity);
            RefreshSelection();
            Changed();
            Status.Text = $"Done: {name}. Ctrl+Z undoes it.";
        }

        private FrameworkElement Section(string title) => new TextBlock { Text = title, Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 10, 0, 4) };

        private StackPanel Card(Panel parent)
        {
            var inner = new StackPanel();
            parent.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = inner });
            return inner;
        }

        private CheckBox Check(string text, bool value, Action<bool> changed, string tip = null)
        {
            var box = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 2, 0, 2), ToolTip = tip };
            // Checked/Unchecked rather than Click: they also fire for the keyboard and UI Automation (screen readers, tools/uia.ps1).
            box.Checked += (s, e) => changed(true);
            box.Unchecked += (s, e) => changed(false);
            return box;
        }

        /// <summary>A labelled text box applied with Enter or when it loses focus.</summary>
        private FrameworkElement Field(string label, string value, Action<string> apply, double width = 70, string tip = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("Dim") });
            var box = new TextBox { Text = value ?? "", Width = width, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = tip };
            void Apply() { if (box.Text != (value ?? "")) apply(box.Text); }
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Apply(); e.Handled = true; } };
            box.LostFocus += (s, e) => Apply();
            row.Children.Add(box);
            return row;
        }

        private List<string> _factions;
        private bool _factionsLoading;

        /// <summary>Faction ids the game's characters use (read in the background the first time; "player" first).</summary>
        private IList<string> Factions()
        {
            if (_factions != null) return _factions;
            if (!_factionsLoading)
            {
                _factionsLoading = true;
                var game = _game;
                Task.Run(() => new Characters(game).Factions()).ContinueWith(t =>
                {
                    var list = t.IsFaulted ? new List<string>() : t.Result;
                    list.Remove("player");
                    list.Insert(0, "player");
                    _factions = list;
                    if (_selected != null && !_busy) RefreshSelection();
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            return new List<string> { "player" };
        }

        /// <summary>The character ids of the NPCs placed in this area (owners and protectors are named by character id).</summary>
        private IList<string> NpcCharacterIds()
            => _scene == null ? new List<string>() : _scene.Entities.Where(IsCreature)
                .Select(e => e.Prop("Aspects").Items().FirstOrDefault(a => TagOf(a) == "CEA")?.Get("CEA:C")?.Get("SAP:V")?.Get("C1:I") as string)
                .Where(id => !string.IsNullOrEmpty(id)).Distinct().OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>A list of strings (factions, ids) as removable rows.</summary>
        private void StringRows(Panel parent, string label, List<string> list, string what)
        {
            foreach (var value in list.ToList())
            {
                int index = list.IndexOf(value);
                parent.Children.Add(LogicRow($"{label}: {value}", () => ObjectEdit($"removing {what} {value}", () => list.Remove(value), () => list.Insert(Math.Min(index, list.Count), value))));
            }
        }

        /// <summary>Job rows with remove buttons, then a maker to add one (the trigger jobs).</summary>
        private void JobSection(Panel parent, string title, IList jobs, string tip)
        {
            parent.Children.Add(Section(title));
            var card = Card(parent);
            if (tip != null) card.Children.Add(new TextBlock { Text = tip, Foreground = (System.Windows.Media.Brush)FindResource("Dim"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            if (jobs.Count == 0) card.Children.Add(Note("Nothing."));
            foreach (var j in jobs.Cast<object>().ToList())
            {
                int index = jobs.IndexOf(j);
                card.Children.Add(LogicRow(_triggers.Describe(j, EntityName), () => ObjectEdit("removing a job", () => jobs.Remove(j), () => jobs.Insert(Math.Min(index, jobs.Count), j))));
            }
            card.Children.Add(new TextBlock { Text = "Add:", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 8, 0, 4) });
            card.Children.Add(UI.LogicMaker.Build(JobKinds(), job => ObjectEdit("adding a job", () => jobs.Add(job), () => jobs.Remove(job)), LogicChoices, TriggerVariables, t => Status.Text = t));
        }

        // ----- NPCs -----

        /// <summary>An editable list with a Set button (Enter sets too); an empty text sets nothing (null).</summary>
        private FrameworkElement ChoiceField(string label, string value, IList<string> items, Action<string> apply, string tip, string automationId = null)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
            panel.Children.Add(new TextBlock { Text = label, Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 0, 0, 2) });
            var row = new DockPanel();
            var set = new Button { Content = "Set", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(set, Dock.Right);
            var box = new ComboBox { IsEditable = true, IsTextSearchEnabled = true, ItemsSource = items, Text = value ?? "", ToolTip = tip };
            if (automationId != null) System.Windows.Automation.AutomationProperties.SetAutomationId(box, automationId);
            set.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, label + ": Set");
            void Apply()
            {
                var text = box.Text.Trim();
                if (text != (value ?? "")) apply(text.Length == 0 ? null : text);
            }
            set.Click += (s, e) => Apply();
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Apply(); e.Handled = true; } };
            row.Children.Add(set);
            row.Children.Add(box);
            panel.Children.Add(row);
            return panel;
        }

        /// <summary>A placed NPC's dialog and store: change them here without placing it again.</summary>
        private void FillNpc(object entity)
        {
            if (_dialogNames.Count == 0) RefreshDialogNames();
            var characters = new Characters(_game);
            ObjectFields.Children.Add(Section("NPC"));
            var card = Card(ObjectFields);
            var dialog = characters.DialogOfEntity(entity);
            card.Children.Add(ChoiceField("Dialog (when clicked)", dialog, LogicChoices("dialog"), d =>
            {
                if (d != null && !LogicChoices("dialog").Contains(d, StringComparer.OrdinalIgnoreCase)) Status.Text = $"Note: there is no dialog {d} yet (the Dialog editor makes it; the package check reports it).";
                ObjectEdit(d == null ? "removing the dialog" : $"setting the dialog to {d}", () => characters.SetDialog(entity, d), () => characters.SetDialog(entity, dialog));
            }, "A dialog below data\\Dialogs: your campaign's first, then the game's. Empty: the NPC doesn't talk.", "NpcDialog"));
            var store = Merchants.StoreOf(_game, entity);
            var stores = StoreDocument.Names(_game, CampaignFolder);
            card.Children.Add(ChoiceField("Merchant: sells from store", store, stores, st =>
            {
                if (st != null && !stores.Contains(st, StringComparer.OrdinalIgnoreCase)) Status.Text = $"Note: there is no store {st} yet (Stores on the toolbar of the NPC studio makes it).";
                ObjectEdit(st == null ? "removing the store" : $"making it a merchant of {st}", () => Merchants.SetStore(_game, entity, st), () => Merchants.SetStore(_game, entity, store));
            }, "Empty: not a merchant. Trading starts from a dialog answer with the action \"start trading\".", "NpcStore"));
            card.Children.Add(new TextBlock { Text = "A savegame that has been in this zone keeps the NPC as it was then: test with a save that hasn't.", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            FillPatrol(entity);
        }

        /// <summary>The NPC's patrol: waypoints it walks between (drawn on the map when selected), the wait at each.</summary>
        private void FillPatrol(object entity)
        {
            var ai = new NpcBehaviour(_game, entity);
            if (!ai.Exists) return;
            ObjectFields.Children.Add(Section("PATROL"));
            var card = Card(ObjectFields);
            var route = ai.Route;
            void Change(string name, Action change)
            {
                var before = ai.Snapshot();
                object[] after = null;
                ObjectEdit(name, () => { if (after == null) { change(); after = ai.Snapshot(); } else ai.Restore(after); }, () => ai.Restore(before));
            }
            if (route.Count == 0) card.Children.Add(Note("Doesn't patrol. Add two or more waypoints of this zone to walk between, in order."));
            for (int i = 0; i < route.Count; i++)
            {
                int index = i;
                card.Children.Add(LogicRow($"{i + 1}. {(IsGeneratedName(route[i]) ? "an unnamed patrol point" : route[i])}" + (_doc.Waypoints(_area).Any(w => (string)w.Prop("Name") == route[i]) ? "" : " (not in this area!)"),
                    () => Change("removing a patrol waypoint", () => { var r = ai.Route; r.RemoveAt(index); ai.SetPatrol(r.Count < 2 ? new List<string>() : r, ai.WaitSeconds, ai.FaceWaypoint); })));
            }
            if (route.Count == 1) card.Children.Add(new TextBlock { Text = "Add a second waypoint: a patrol walks between two or more.", Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush"), TextWrapping = TextWrapping.Wrap });
            if (route.Count > 0)
            {
                card.Children.Add(Field("Wait at each (s)", ai.WaitSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), text =>
                {
                    if (!double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var wait) || wait < 0) { Status.Text = "Seconds: a number, e.g. 10."; RefreshSelection(); return; }
                    Change("changing the patrol's wait", () => ai.SetPatrol(ai.Route, wait, ai.FaceWaypoint));
                }, tip: "The game's patrols mostly wait 10 seconds"));
                card.Children.Add(Check("Turns to the waypoint's facing while it waits", ai.FaceWaypoint, on => Change("changing the patrol", () => ai.SetPatrol(ai.Route, ai.WaitSeconds, on))));
                card.Children.Add(LogicRow("Stop patrolling", () => Change("removing the patrol", () => ai.SetPatrol(null))));
            }
            if (!ai.CanPatrol)
                card.Children.Add(new TextBlock { Text = $"Its behaviour is {ai.Behaviour}; the game's patrolling NPCs are {string.Join(" or ", NpcBehaviour.PatrollingBehaviours.Take(2))}: it may stand still.", Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            card.Children.Add(new TextBlock { Text = "Add:", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 8, 0, 4) });
            card.Children.Add(UI.LogicMaker.Build(new[] { new UI.LogicKind("a waypoint to walk to", new[] { "patrol point" }, get => get("patrol point")) }, picked =>
            {
                var name = (string)picked;
                if (string.IsNullOrEmpty(name)) return;
                Change($"adding {name} to the patrol", () =>
                {
                    var r = ai.Route;
                    bool fresh = r.Count == 0;
                    r.Add(name);
                    // A new patrol gets the game's usual settings: 10 s at each waypoint, facing its direction.
                    ai.SetPatrol(r, fresh ? 10 : ai.WaitSeconds, fresh || ai.FaceWaypoint);
                });
            }, LogicChoices, null, t => Status.Text = t));
            card.Children.Add(new TextBlock { Text = "Make waypoints with the Waypoint tool; the route shows on the map while the NPC is selected.", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        }

        /// <summary>The selected NPC's patrol on the map: a dashed loop from waypoint to waypoint, numbered, and back to the first.</summary>
        private void DrawPatrol(object entity)
        {
            if (!IsCreature(entity)) return;
            var route = new NpcBehaviour(_game, entity).Route;
            if (route.Count == 0) return;
            var waypoints = _doc.Waypoints(_area).ToList();
            System.Windows.Point Center(Microsoft.Xna.Framework.Vector3 l) { var p = _scene.Project(l.X + 0.5f, l.Y + 0.5f, 0); return new System.Windows.Point(p.X + Core.Rendering.ZoneRenderer.HalfWidth, p.Y); }
            var start = Center((Microsoft.Xna.Framework.Vector3)entity.Prop("Location"));
            var points = new System.Windows.Media.PointCollection { start };
            for (int i = 0; i < route.Count; i++)
            {
                var w = waypoints.FirstOrDefault(x => (string)x.Prop("Name") == route[i]);
                if (w == null) continue;
                var l = (Microsoft.Xna.Framework.Vector3)w.Prop("Location");
                points.Add(Center(l));
                Label($"{i + 1}", l.X, l.Y, -6, -4, System.Windows.Media.Brushes.Cyan, 16, true);
            }
            if (points.Count < 2) return;
            points.Add(points[1]);   // the route repeats: back to the first waypoint
            Overlay.Children.Add(new System.Windows.Shapes.Polyline { Points = points, Stroke = System.Windows.Media.Brushes.Cyan, StrokeThickness = 2.5, StrokeDashArray = new System.Windows.Media.DoubleCollection { 5, 3 }, Opacity = 0.9 });
        }

        // ----- Doors and containers -----

        /// <summary>The inspector's settings for a door or container (nothing for other entities).</summary>
        private void FillObject(object entity)
        {
            ObjectFields.Children.Clear();
            if (IsCreature(entity)) { FillNpc(entity); return; }
            var o = new PlacedObject(_game, entity);
            if (!o.HasSettings)
            {
                if (o.CanMakeUsable && !IsEditorMarker(entity)) FillMakeUsable(o);
                return;
            }
            try
            {
                if (_dialogNames.Count == 0) RefreshDialogNames();
                if (o.IsHatch) FillHatch(entity);
                else if (IsTrapDoor(entity)) FillTrapDoor(entity);
                if (o.UsableObject != null) FillUse(o);
                FillOwner(o);
                FillLock(o);
                if (o.IsContainer) FillContents(o);
                if (o.Usable != null)
                {
                    JobSection(ObjectFields, "WHEN OPENED, DO", o.OnOpen, o.IsDoor ? "Each time someone opens it." : "Each time someone opens it (looks inside).");
                    JobSection(ObjectFields, "WHEN CLOSED, DO", o.OnClose, null);
                    FillSounds(o);
                }
            }
            catch (Exception ex) when (ex is MissingMemberException || ex is InvalidCastException || ex is InvalidOperationException)
            {
                ObjectFields.Children.Add(Note("These settings can't be shown: " + ex.Message));
            }
        }

        private void FillOwner(PlacedObject o)
        {
            ObjectFields.Children.Add(Section("OWNER"));
            var card = Card(ObjectFields);
            var owner = o.Owner;
            card.Children.Add(Check("Owned: using it is theft for anyone else", owner != null, on =>
            {
                if (on)
                {
                    object added = null;
                    int protectionBefore = o.ProtectionMode, protectionAfter = 0;
                    ObjectEdit("making it owned",
                        () => { if (added == null) { added = o.AddOwner(); protectionAfter = o.ProtectionMode; } else { o.PutAspect("PEA", added); if (o.Container != null) o.ProtectionMode = protectionAfter; } },
                        () => { o.RemoveAspect("PEA"); if (o.Container != null) o.ProtectionMode = protectionBefore; });
                }
                else { var removed = o.Owner; ObjectEdit("making it nobody's", () => o.RemoveAspect("PEA"), () => o.PutAspect("PEA", removed)); }
            }, "The game shows owned things with a red cursor. Owners and protectors may use it; when someone else does, the protectors react."));
            if (owner == null) return;

            var nobody = PlacedObject.OwnerLists.All(l => o.OwnerList(l.Key).Count == 0);
            if (nobody) card.Children.Add(new TextBlock { Text = "Add a protector faction below: they are the ones who react.", Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) });
            foreach (var (key, label, _) in PlacedObject.OwnerLists)
                StringRows(card, Singular(label), o.OwnerList(key), Singular(label));

            var modeRow = new DockPanel { Margin = new Thickness(0, 6, 0, 2) };
            modeRow.Children.Add(new TextBlock { Text = "If someone else uses it:", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 0, 0, 2) });
            DockPanel.SetDock(modeRow.Children[0], Dock.Top);
            var mode = new ComboBox { ItemsSource = PlacedObject.HostilityModes, SelectedIndex = o.HostilityMode };
            mode.SelectionChanged += (s, e) =>
            {
                int before = o.HostilityMode, after = mode.SelectedIndex;
                if (after >= 0 && after != before) ObjectEdit("changing who reacts", () => o.HostilityMode = after, () => o.HostilityMode = before);
            };
            modeRow.Children.Add(mode);
            card.Children.Add(modeRow);

            card.Children.Add(new TextBlock { Text = "Add:", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 8, 0, 4) });
            var kinds = PlacedObject.OwnerLists.Select(l => new UI.LogicKind((l.Label.StartsWith("owner") ? "an " : "a ") + Singular(l.Label),
                new[] { l.Factions ? "faction" : "npc id" }, get => (object)(l.Key, get(l.Factions ? "faction" : "npc id")))).ToList();
            card.Children.Add(UI.LogicMaker.Build(kinds, picked =>
            {
                var (key, value) = ((string, string))picked;
                var list = o.OwnerList(key);
                if (string.IsNullOrWhiteSpace(value) || list.Contains(value)) return;
                ObjectEdit($"adding {value}", () => list.Add(value), () => list.Remove(value));
            }, LogicChoices, null, t => Status.Text = t));
        }

        private void FillLock(PlacedObject o)
        {
            ObjectFields.Children.Add(Section("LOCK"));
            var card = Card(ObjectFields);
            var l = o.Lock;
            card.Children.Add(Check("Has a lock", l != null, on =>
            {
                if (on) { object added = null; ObjectEdit("adding a lock", () => { if (added == null) added = o.AddLock(); else o.PutAspect("LEA", added); }, () => o.RemoveAspect("LEA")); }
                else { var removed = o.Lock; ObjectEdit("removing the lock", () => o.RemoveAspect("LEA"), () => o.PutAspect("LEA", removed)); }
            }));
            if (l == null) return;
            void Flag(string text, Func<bool> get, Action<bool> set, string tip = null)
                => card.Children.Add(Check(text, get(), on => { bool before = get(); ObjectEdit($"changing the lock", () => set(on), () => set(before)); }, tip));
            Flag("Locked", () => o.Locked, v => o.Locked = v, "Off: it starts unlocked (the key can still lock it if allowed below).");
            Flag("Electronic (Hacking opens it; else Lockpicking)", () => o.Electronic, v => o.Electronic = v);
            Flag("Can be picked or hacked", () => o.Pickable, v => o.Pickable = v, "Off: only the key (or a script) opens it.");
            card.Children.Add(Field("Skill needed", o.RequiredSkill.ToString(), text =>
            {
                if (!int.TryParse(text.Trim(), out int skill)) { Status.Text = "The skill is a number, e.g. 60."; RefreshSelection(); return; }
                int before = o.RequiredSkill;
                ObjectEdit("changing the skill the lock needs", () => o.RequiredSkill = skill, () => o.RequiredSkill = before);
            }, tip: "The Lockpicking (or Hacking) skill needed: the game's locks use 0 to about 150."));

            var key = o.KeyCode;
            if (key != null)
            {
                var info = ItemCatalog.Find(key);
                card.Children.Add(LogicRow($"Key: {(info != null ? $"{info.Name} ({key})" : key + " (no such item)")}", () => ObjectEdit("removing the key", () => o.KeyCode = null, () => o.KeyCode = key)));
                Flag("The key is used up", () => o.KeyConsumed, v => o.KeyConsumed = v);
                Flag("The key can lock it again", () => o.Relockable, v => o.Relockable = v);
            }
            else
            {
                card.Children.Add(new TextBlock { Text = "Key (any item; give it to the player with a dialog, a trigger or a container):", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) });
                card.Children.Add(UI.LogicMaker.Build(new[] { new UI.LogicKind("opens with the key", new[] { "item" }, get => ItemRef(get("item"), false)) },
                    code => ObjectEdit("setting the key", () => o.KeyCode = (string)code, () => o.KeyCode = null), LogicChoices, null, t => Status.Text = t));
            }
            JobSection(card, "WHEN UNLOCKED, DO", o.OnUnlock, "When the lock is picked, hacked or opened with the key.");
        }

        private void FillContents(PlacedObject o)
        {
            ObjectFields.Children.Add(Section("CONTENTS"));
            var card = Card(ObjectFields);
            var items = o.Contents;
            if (items.Count == 0) card.Children.Add(Note("Empty."));
            foreach (var item in items)
            {
                var before = o.SnapshotContents();
                card.Children.Add(LogicRow(item.ToString(), () =>
                {
                    List<(object, int)> after = null;
                    ObjectEdit($"taking out {item.Name}", () => { if (after == null) { o.RemoveItem(item); after = o.SnapshotContents(); } else o.RestoreContents(after); }, () => o.RestoreContents(before));
                }));
            }
            card.Children.Add(new TextBlock { Text = "Put in:", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 8, 0, 4) });
            card.Children.Add(UI.LogicMaker.Build(new[] { new UI.LogicKind("an item", new[] { "item", "count" }, get => (object)(ItemRef(get("item"), true), int.Parse(get("count")))) }, picked =>
            {
                var (path, count) = ((string, int))picked;
                if (count < 1) { Status.Text = "Not added: the count is 1 or more."; return; }
                var before = o.SnapshotContents();
                List<(object, int)> after = null;
                ObjectEdit("putting in an item", () => { if (after == null) { o.AddItem(path, count); after = o.SnapshotContents(); } else o.RestoreContents(after); }, () => o.RestoreContents(before));
            }, LogicChoices, null, t => Status.Text = t));

            ObjectFields.Children.Add(Section("RANDOM LOOT"));
            card = Card(ObjectFields);
            card.Children.Add(new TextBlock { Text = "The game rolls it the first time the container is opened, so it differs between playthroughs.", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            var loot = o.RandomLoot;
            if (loot == null || loot.Count == 0) card.Children.Add(Note("None."));
            else
                foreach (var entry in loot.Cast<object>().ToList())
                {
                    int index = loot.IndexOf(entry);
                    card.Children.Add(LogicRow(o.Describe(entry), () => ObjectEdit("removing random loot", () => loot.Remove(entry), () => loot.Insert(Math.Min(index, loot.Count), entry))));
                }
            card.Children.Add(new TextBlock { Text = "Add:", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 8, 0, 4) });
            card.Children.Add(UI.LogicMaker.Build(new[]
            {
                new UI.LogicKind("random items of a kind", new[] { "category", "count", "level from", "level to", "chance %" },
                    get => (object)(get("category"), int.Parse(get("count")), int.Parse(get("level from")), int.Parse(get("level to")), int.Parse(get("chance %")))),
            }, picked =>
            {
                var (category, count, from, to, chance) = ((string, int, int, int, int))picked;
                if (!PlacedObject.LootCategories(_game).Contains(category, StringComparer.OrdinalIgnoreCase)) { Status.Text = $"Not added: no item category '{category}' (pick one from the list)."; return; }
                if (count < 1 || from < 1 || to < from || chance < 1 || chance > 100) { Status.Text = "Not added: count 1 or more, levels from 1 with 'to' at least 'from', chance 1 to 100."; return; }
                object entry = null;
                IList list = null;
                ObjectEdit($"adding random {category} loot", () =>
                {
                    if (entry == null) { entry = o.AddRandomLoot(category, from, to, count, chance / 100f); list = o.RandomLoot; }
                    else list.Add(entry);
                }, () => list.Remove(entry));
            }, LogicChoices, null, t => Status.Text = t));
        }

        private void FillSounds(PlacedObject o)
        {
            ObjectFields.Children.Add(Section("SOUNDS"));
            var card = Card(ObjectFields);
            card.Children.Add(Field("When opened", o.OpenSound, text => { var before = o.OpenSound; ObjectEdit("changing the opening sound", () => o.OpenSound = text, () => o.OpenSound = before); },
                200, "A sound of the game, e.g. MetalDoorOpen, DeskDrawerOpen, MetalShelf; empty: none"));
            card.Children.Add(Field("When closed", o.CloseSound, text => { var before = o.CloseSound; ObjectEdit("changing the closing sound", () => o.CloseSound = text, () => o.CloseSound = before); },
                200, "e.g. MetalDoorClose, DeskDrawerClose; empty: none"));
        }

        /// <summary>"protector factions" → "protector faction", "owners (NPC ids)" → "owner (NPC id)".</summary>
        private static string Singular(string label) => label.Replace("factions", "faction").Replace("protectors", "protector").Replace("owners", "owner").Replace("ids)", "id)");

        // ----- Usable objects -----

        /// <summary>Any plain object can become clickable: when used it runs jobs (cc22's "Climb up" crates, a door that is really a
        /// way to another zone, a lever, a terminal).</summary>
        private void FillMakeUsable(PlacedObject o)
        {
            ObjectFields.Children.Add(Section("CLICKABLE"));
            var card = Card(ObjectFields);
            card.Children.Add(new TextBlock { Text = "Make it something the player can click (\"Climb up\" crates, a door to another zone, a lever): when used, it does what you add (take them to a zone, start a dialog, give an item...).", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            var button = new Button { Content = "Make it usable", HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (s, e) => MakeUsable(o);
            card.Children.Add(button);
        }

        /// <summary>Adds the usable aspect, moving the object into the layer as the game keeps its usable things (undo puts both back).</summary>
        private void MakeUsable(PlacedObject o)
        {
            var entity = o.Entity;
            var area = _area;
            bool wasLayer = _doc.IsLayerEntity(area, entity);
            string nameBefore = o.Name;
            object use = null;
            ObjectEdit("making it usable", () =>
            {
                if (!wasLayer && _doc.Layer != null) { _doc.Delete(area, entity); _doc.Restore(area, entity, toLayer: true); }
                if (use == null) { use = o.AddUse(); if (string.IsNullOrEmpty(o.Name)) o.Name = "Use"; }
                else o.PutAspect("UEA", use);
            }, () =>
            {
                o.RemoveAspect("UEA");
                o.Name = nameBefore;
                if (!wasLayer && _doc.Layer != null) { _doc.Delete(area, entity); _doc.Restore(area, entity, toLayer: false); }
            });
            Status.Text = "Usable: name it (the Name field is the text shown on hover), then add what happens when it is used.";
        }

        private void FillUse(PlacedObject o)
        {
            ObjectFields.Children.Add(Section("WHEN USED"));
            var card = Card(ObjectFields);
            card.Children.Add(new TextBlock { Text = "The Name field above is the text shown when the mouse is on it (\"Climb up\").", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
            row.Children.Add(new TextBlock { Text = "Cursor", Width = 120, VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("Dim") });
            var cursor = new ComboBox { ItemsSource = PlacedObject.UseCursors.Select(c => c.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(PlacedObject.UseCursors, c => c.Value == o.Cursor)) };
            cursor.SelectionChanged += (s, e) =>
            {
                int before = o.Cursor, after = PlacedObject.UseCursors[cursor.SelectedIndex].Value;
                if (after != before) ObjectEdit("changing the cursor", () => o.Cursor = after, () => o.Cursor = before);
            };
            row.Children.Add(cursor);
            card.Children.Add(row);
            var sides = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
            sides.Children.Add(new TextBlock { Text = "Used from", Width = 120, VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("Dim") });
            var current = o.Sides;
            foreach (var side in new[] { "North", "East", "South", "West" })
            {
                var box = Check(side, current.Contains(side), on =>
                {
                    var before = o.Sides.ToList();
                    var after = before.Where(x => x != side).Concat(on ? new[] { side } : new string[0]).ToList();
                    if (after.Count == 0) { Status.Text = "At least one side: the player must be able to reach it."; RefreshSelection(); return; }
                    ObjectEdit("changing the sides it is used from", () => o.Sides = after, () => o.Sides = before);
                });
                box.Margin = new Thickness(0, 0, 10, 0);
                sides.Children.Add(box);
            }
            card.Children.Add(sides);
            JobSection(ObjectFields, "WHEN USED, DO", o.OnUse, "Each time the player uses it. To another zone: \"take them to a zone\" (and pick the zone change cursor).");
        }

        // ----- Hatches -----

        private bool IsTrapDoor(object entity) => string.Equals(SpriteAspect(entity)?.Get("SEA:M") as string, @"Doors\MetalTrapDoor", StringComparison.OrdinalIgnoreCase);

        /// <summary>A trap door from the palette: offer to make it a hatch that takes the player somewhere.</summary>
        private void FillTrapDoor(object entity)
        {
            ObjectFields.Children.Add(Section("HATCH"));
            var card = Card(ObjectFields);
            card.Children.Add(new TextBlock { Text = "A trap door in the floor. As a hatch, \"Go Down\" takes the player to a waypoint: in another zone, or in this one (a cellar, a shaft).", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            var button = new Button { Content = "Make it a hatch", HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (s, e) => MakeHatch(entity);
            card.Children.Add(button);
        }

        /// <summary>Replaces a trap door by a hatch on the same tile, as the game's own conversion does (Hatch.Place).</summary>
        private void MakeHatch(object trapDoor)
        {
            var l = Spot(trapDoor);
            int x = (int)Math.Floor(l.X), y = (int)Math.Floor(l.Y);
            bool toLayer = _doc.IsLayerEntity(_area, trapDoor);
            _doc.Delete(_area, trapDoor);
            SceneRemove(trapDoor);
            var hatch = Hatch.Place(_game, _doc, _area, _blueprints, x, y, null, null).Entity;
            SceneAdd(hatch);
            var area = _area;
            _undo.Add("making a hatch",
                undo: () => { _doc.Delete(area, hatch); SceneRemove(hatch); _doc.Restore(area, trapDoor, toLayer); SceneAdd(trapDoor); if (_selected == hatch) _selected = trapDoor; },
                redo: () => { _doc.Delete(area, trapDoor); SceneRemove(trapDoor); _doc.Restore(area, hatch, true); SceneAdd(hatch); if (_selected == trapDoor) _selected = hatch; });
            Select(hatch);
            Changed();
            Status.Text = "A hatch: now pick where it leads (zone, waypoint) in the inspector.";
        }

        /// <summary>A hatch's destination: a zone (empty: this one) and a waypoint there; open or closed.</summary>
        private void FillHatch(object entity)
        {
            var h = new Hatch(_game, entity);
            ObjectFields.Children.Add(Section("HATCH: GO DOWN TO"));
            var card = Card(ObjectFields);
            var zones = new List<string> { "" }.Concat(_catalog.Select(z => z.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)).ToList();
            var zone = h.Zone;
            card.Children.Add(ChoiceField("Zone (empty: a waypoint of this zone)", zone, zones, z =>
                ObjectEdit($"leading the hatch to {z ?? "this zone"}", () => h.Zone = z, () => h.Zone = zone), "The zone it leads to: yours and the game's. Empty: this zone.", "HatchZone"));
            var target = string.IsNullOrEmpty(zone) || string.Equals(zone, _doc.Name, StringComparison.OrdinalIgnoreCase)
                ? _doc.Waypoints(_area).Select(w => (string)w.Prop("Name")).Where(n => !IsGeneratedName(n)).ToList()
                : (_catalog.FirstOrDefault(z => string.Equals(z.Name, zone, StringComparison.OrdinalIgnoreCase)) is ZoneEntry entry ? SafeWaypoints(entry) : new List<string>());
            var waypoint = h.Waypoint;
            card.Children.Add(ChoiceField("Waypoint where the player arrives", waypoint, target, w =>
                ObjectEdit($"setting the hatch's waypoint to {w}", () => h.Waypoint = w, () => h.Waypoint = waypoint), "A waypoint there (a ladder's foot, a cellar)", "HatchWaypoint"));
            card.Children.Add(Check("Open (else the player opens it first)", h.Open, on => ObjectEdit(on ? "opening the hatch" : "closing the hatch", () => h.Open = on, () => h.Open = !on)));
            if (string.IsNullOrEmpty(h.Waypoint))
                card.Children.Add(new TextBlock { Text = "Pick the waypoint: without it the hatch goes nowhere.", Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush"), TextWrapping = TextWrapping.Wrap });
        }

        private List<string> SafeWaypoints(ZoneEntry entry)
        {
            try { return ZoneDocument.WaypointNames(_game, entry).Where(n => !IsGeneratedName(n)).ToList(); }
            catch (Exception) { return new List<string>(); }
        }

        /// <summary>The kind label for a door or container: DOOR · OWNED · LOCKED.</summary>
        private string ObjectKind(object entity)
        {
            var o = new PlacedObject(_game, entity);
            if (!o.HasSettings) return null;
            try
            {
                return (o.IsHatch ? "HATCH" : o.IsDoor ? "DOOR" : o.IsContainer ? "CONTAINER" : "USABLE OBJECT") + (o.Owner != null ? " · OWNED" : "") + (o.Lock != null && o.Locked ? " · LOCKED" : "");
            }
            catch (MissingMemberException) { return null; }
        }

        // ----- Guarded areas -----

        private void FillGuard(object trigger)
        {
            GuardFields.Children.Clear();
            var g = _triggers.Guarded(trigger);
            if (g == null) return;
            var card = Card(GuardFields);
            if (g.Guards.Count == 0) card.Children.Add(new TextBlock { Text = "No guards yet: add the factions who watch over it.", Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush"), TextWrapping = TextWrapping.Wrap });
            StringRows(card, "guard faction", g.Guards, "guard faction");
            StringRows(card, "intruders (faction)", g.Targets, "intruder faction");
            card.Children.Add(Check("Every time (else only the first time)", g.Repeat, on => ObjectEdit("changing a guarded area", () => g.Repeat = on, () => g.Repeat = !on)));
            card.Children.Add(Field("Guards within", g.Range == 0 ? "" : g.Range.ToString(), text =>
            {
                int range = 0;
                if (text.Trim().Length > 0 && !int.TryParse(text.Trim(), out range)) { Status.Text = "A number of tiles, or empty for any distance."; RefreshSelection(); return; }
                int before = g.Range;
                ObjectEdit("changing a guarded area", () => g.Range = range, () => g.Range = before);
            }, tip: "Tiles; empty: every guard who can see the intruder"));
            card.Children.Add(new TextBlock { Text = "Add:", Foreground = (System.Windows.Media.Brush)FindResource("Dim"), Margin = new Thickness(0, 8, 0, 4) });
            card.Children.Add(UI.LogicMaker.Build(new[]
            {
                new UI.LogicKind("a guard faction", new[] { "faction" }, get => (object)(true, get("faction"))),
                new UI.LogicKind("an intruder faction (player: the player)", new[] { "faction" }, get => (object)(false, get("faction"))),
            }, picked =>
            {
                var (guard, value) = ((bool, string))picked;
                var list = guard ? g.Guards : g.Targets;
                if (string.IsNullOrWhiteSpace(value) || list.Contains(value)) return;
                ObjectEdit($"adding {value}", () => list.Add(value), () => list.Remove(value));
            }, LogicChoices, null, t => Status.Text = t));
        }

        /// <summary>Replaces the selected (empty) script trigger by a guarded area of the same name and rectangle.</summary>
        private void OnMakeGuarded(object sender, RoutedEventArgs e)
        {
            var script = _script;
            if (script == null) return;
            if (script.Condition != null || script.OnEnter.Count > 0 || script.OnLeave.Count > 0)
            {
                Status.Text = "Only a trigger without requirements or jobs can become a guarded area: remove them first, or draw a new one.";
                return;
            }
            var old = script.Trigger;
            var area = _area;
            var triggers = (IList)area.Prop("Triggers");
            int index = triggers.IndexOf(old);
            var p = (XPoint)old.Prop("Location");
            var s = old.Prop("Size");
            _doc.DeleteTrigger(area, old);
            var guarded = _triggers.AddGuardedArea(area, (string)old.Prop("Name"), p, s.Get<int>("W"), s.Get<int>("H"), null, index).Trigger;
            _doc.TouchZone();
            _undo.Add("making a guarded area",
                undo: () => { _doc.DeleteTrigger(area, guarded); _doc.RestoreTrigger(area, old); if (_selected == guarded) _selected = old; },
                redo: () => { _doc.DeleteTrigger(area, old); _doc.RestoreTrigger(area, guarded); if (_selected == old) _selected = guarded; });
            RefreshMarkers();
            Select(guarded);
            Changed();
            Status.Text = "A guarded area: now add the factions who guard it (below). The player is the intruder.";
        }
    }
}
