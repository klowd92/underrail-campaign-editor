using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Npcs
{
    /// <summary>
    /// The dialog editor: a dialog as a tree (the start, NPC lines, player answers; links back to earlier steps shown as such),
    /// each step's text, the requirements for it to be offered and the actions it runs (<see cref="DialogDocument"/>,
    /// <see cref="DialogLogic"/>). Saves into the campaign's data\Dialogs, which the plugin loads in place of the game's.
    /// </summary>
    public partial class DialogWindow : Window
    {
        private readonly GameRuntime _game;
        private readonly string _campaignFolder, _npcId;
        private List<string> _gameDialogs, _campaignDialogs;
        private DialogDocument _doc;
        private string _name;            // path below data\Dialogs
        private bool _fromGame, _dirty, _filling;
        private DialogNode _node, _parent;

        /// <summary>Raised after a save with the dialog's name (the NPC studio offers it in the Talk field).</summary>
        public event Action<string> Saved;

        public DialogWindow(GameRuntime game, string campaignFolder, string npcId, string open)
        {
            InitializeComponent();
            _game = game;
            _campaignFolder = campaignFolder;
            _npcId = string.IsNullOrWhiteSpace(npcId) ? "npc" : npcId;
            _gameDialogs = Names(Path.Combine(game.DataDirectory, "Dialogs"));
            RefreshList();
            BuildMakers();
            PreviewKeyDown += OnKey;
            Closing += (s, e) => { if (!ConfirmDiscard()) e.Cancel = true; };
            UpdateButtons();
            if (!string.IsNullOrWhiteSpace(open)) Open(open.Trim());
        }

        private string CampaignDialogs => Path.Combine(_campaignFolder, "data", "Dialogs");

        private static List<string> Names(string root)
            => Directory.Exists(root) ? Directory.GetFiles(root, "*.udlg", SearchOption.AllDirectories)
                .Select(f => Path.ChangeExtension(f.Substring(root.Length).TrimStart('\\'), null)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

        // ================= Dialog list, open, new, save =================

        private void RefreshList()
        {
            _campaignDialogs = Names(CampaignDialogs);
            OnDialogSearch(null, null);
        }

        private void OnDialogSearch(object sender, TextChangedEventArgs e)
        {
            var q = DialogSearch.Text.Trim();
            bool Match(string n) => q.Length == 0 || n.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
            DialogList.ItemsSource = _campaignDialogs.Where(Match).Select(n => "★ " + n)
                .Concat(_gameDialogs.Where(n => Match(n) && !_campaignDialogs.Contains(n, StringComparer.OrdinalIgnoreCase))).ToList();
        }

        private void OnDialogSelected(object sender, SelectionChangedEventArgs e) => OpenSelected();

        private void OpenSelected()
        {
            if (DialogList.SelectedItem is string item && (item.StartsWith("★ ") ? item.Substring(2) : item) is string name && name != _name) Open(name);
        }

        private void Open(string name)
        {
            if (!ConfirmDiscard()) return;
            var mine = Path.Combine(CampaignDialogs, name + ".udlg");
            var game = Path.Combine(_game.DataDirectory, "Dialogs", name + ".udlg");
            var file = File.Exists(mine) ? mine : File.Exists(game) ? game : null;
            if (file == null) { SetStatus($"There is no dialog {name} yet: New makes it."); return; }
            try
            {
                _doc = DialogDocument.Open(_game, file);
                _name = name;
                _fromGame = file == game;
                _dirty = false;
                BuildTree(null);
                SetStatus(_fromGame ? $"{name} is the game's dialog: saving puts your version into the campaign, which then replaces the game's." : $"Opened {name}.");
            }
            catch (Exception ex) { SetStatus($"Could not open {name}: {ex.Message}"); }
        }

        private void OnNew(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            var campaign = Path.GetFileName(_campaignFolder.TrimEnd('\\'));
            var name = Prompt.Show(this, "New dialog", "Its name: a path below data\\Dialogs. NPCs name their dialog by it.", $@"{campaign}\{_npcId}");
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim().Trim('\\');
            if (File.Exists(Path.Combine(CampaignDialogs, name + ".udlg")) && MessageBox.Show(this, $"{name} exists. Replace it?", "New dialog", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            _doc = DialogDocument.New(_game, name, _npcId, "Hello.");
            _name = name;
            _fromGame = false;
            _dirty = true;
            BuildTree(_doc.Start.Next.First());
            SetStatus("A new dialog with one NPC line. Write it, add the player's answers (Player says) and the NPC's replies (NPC says), then Save.");
        }

        private void OnSave(object sender, RoutedEventArgs e) => Save(_name);

        private void OnSaveAs(object sender, RoutedEventArgs e)
        {
            if (_doc == null) return;
            var name = Prompt.Show(this, "Save as", "The new name (a path below data\\Dialogs):", _name);
            if (string.IsNullOrWhiteSpace(name)) return;
            Save(name.Trim().Trim('\\'));
        }

        private bool Save(string name)
        {
            if (_doc == null) return false;
            if (_fromGame && name == _name && MessageBox.Show(this,
                    $"Save your version of the game's dialog {name} into the campaign?\n\nWith the campaign loaded, the game then uses yours instead of its own (the game's file is not changed).",
                    "Save", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return false;
            try
            {
                _doc.Rename(name);
                _doc.Save(Path.Combine(CampaignDialogs, name + ".udlg"));
                _name = name;
                _fromGame = false;
                _dirty = false;
                RefreshList();
                UpdateTitle();
                SetStatus($"Saved {name} into the campaign (data\\Dialogs\\{name}.udlg).");
                Saved?.Invoke(name);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.ToString(), "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private bool ConfirmDiscard()
        {
            if (_doc == null || !_dirty) return true;
            var r = MessageBox.Show(this, $"Save {_name}?", "Unsaved dialog", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return r == MessageBoxResult.No || (r == MessageBoxResult.Yes && Save(_name));
        }

        private void Changed()
        {
            _dirty = true;
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            Title = _doc == null ? "Dialog editor — Underrail NPC Studio" : $"{_name}{(_dirty ? "  •  unsaved" : "")} — Dialog editor";
            DialogTitle.Text = _doc == null ? "No dialog open" : _name;
            DialogInfo.Text = _doc == null ? "" : $"{_doc.Nodes().Count - 1} steps" + (_fromGame ? " · the game's dialog (Save puts your version into the campaign)" : " · in your campaign") +
                ". The start says the first NPC line whose condition holds; an NPC line's answers are offered when their conditions hold.";
            UpdateButtons();
        }

        private void SetStatus(string text) => Status.Text = text;

        // ================= Tree =================

        private sealed class TreeTag
        {
            public DialogNode Node, Parent;
            public bool Link;   // a link back to a step shown elsewhere in the tree
        }

        private void BuildTree(DialogNode select)
        {
            Tree.Items.Clear();
            if (_doc == null) { UpdateTitle(); return; }
            var shown = new HashSet<object>();
            TreeViewItem selected = null;
            TreeViewItem Make(DialogNode node, DialogNode parent)
            {
                bool link = !shown.Add(node.Element);
                var item = new TreeViewItem { Header = Header(node, link), Tag = new TreeTag { Node = node, Parent = parent, Link = link }, IsExpanded = true };
                System.Windows.Automation.AutomationProperties.SetName(item, (link ? "back to: " : "") + node.Title);   // screen readers, UI tests
                if (select != null && node.Element == select.Element && !link && selected == null) selected = item;
                if (!link)
                {
                    foreach (var a in node.Answers) item.Items.Add(Make(a, node));
                    foreach (var n in node.Next) item.Items.Add(Make(n, node));
                }
                return item;
            }
            Tree.Items.Add(Make(_doc.Start, null));
            UpdateTitle();
            if (selected != null) { selected.IsSelected = true; selected.BringIntoView(); }
            else Fill(null, null);
        }

        private FrameworkElement Header(DialogNode node, bool link)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var (glyph, brush) = node.Kind == DialogNodeKind.Start ? ("", "Accent") : node.Kind == DialogNodeKind.Npc ? ("", "WaypointBrush") : ("", "ExitBrush");
            panel.Children.Add(new TextBlock { Text = link ? "" : glyph, FontFamily = (FontFamily)FindResource("IconFont"), Foreground = (Brush)FindResource(link ? "Dim" : brush), Margin = new Thickness(0, 2, 8, 0) });
            var lines = new StackPanel();
            var text = new TextBlock { MaxWidth = 700, TextTrimming = TextTrimming.CharacterEllipsis };
            if (link) text.Inlines.Add(new System.Windows.Documents.Run("back to: ") { Foreground = (Brush)FindResource("Dim") });
            text.Inlines.Add(new System.Windows.Documents.Run(Short(node.Title, 110)) { Foreground = link ? (Brush)FindResource("Dim") : (Brush)FindResource("Text") });
            lines.Children.Add(text);
            // Requirements and actions on a second, smaller line.
            var logic = new TextBlock { MaxWidth = 700, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
            if (!link && node.Condition != null)
                logic.Inlines.Add(new System.Windows.Documents.Run("when " + _doc.Logic.Describe(node.Condition) + "   ") { Foreground = (Brush)FindResource("TriggerBrush") });
            if (!link && node.Actions != null && node.Actions.Count > 0)
                logic.Inlines.Add(new System.Windows.Documents.Run("then " + string.Join("; ", node.Actions.Cast<object>().Select(_doc.Logic.Describe))) { Foreground = (Brush)FindResource("Accent") });
            if (logic.Inlines.Count > 0) lines.Children.Add(logic);
            panel.Children.Add(lines);
            return panel;
        }

        private static string Short(string s, int n) => s == null ? "" : (s = s.Replace("\n", " ").Replace("\r", "")).Length > n ? s.Substring(0, n) + "…" : s;

        private void OnTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            var tag = (Tree.SelectedItem as TreeViewItem)?.Tag as TreeTag;
            Fill(tag?.Node, tag?.Parent);
        }

        // ================= The selected step =================

        private void Fill(DialogNode node, DialogNode parent)
        {
            _node = node; _parent = parent;
            StepPanel.Visibility = node == null ? Visibility.Collapsed : Visibility.Visible;
            UpdateButtons();
            if (node == null) return;
            _filling = true;
            var kind = node.Kind;
            KindText.Text = kind == DialogNodeKind.Start ? "START" : kind == DialogNodeKind.Npc ? (node.Text.Length == 0 ? "NPC · MENU" : "NPC SAYS") : "PLAYER SAYS";
            KindBadge.Background = (Brush)FindResource(kind == DialogNodeKind.Start ? "Accent" : kind == DialogNodeKind.Npc ? "WaypointBrush" : "ExitBrush");
            KindExplain.Text = kind == DialogNodeKind.Start ? "Where talking begins: the first NPC line below whose condition holds is said (put the most specific first: \"first meeting\" before \"again\")."
                : kind == DialogNodeKind.Npc ? "What the NPC says. Below it: the player's answers, or the NPC lines that follow (the first whose condition holds). Nothing below ends the dialog."
                : "A choice for the player, offered when its condition holds. Below it: what the NPC says next. Nothing below ends the dialog.";
            TextBox.Visibility = TextHint.Visibility = kind == DialogNodeKind.Start ? Visibility.Collapsed : Visibility.Visible;
            TextBox.Text = node.Text ?? "";
            ShowLogic();
            var below = node.Answers.Concat(node.Next).ToList();
            LeadsText.Text = below.Count == 0 ? "Nothing: the dialog ends here." : string.Join("\n", below.Select(n => (n.Kind == DialogNodeKind.Answer ? "player: " : "NPC: ") + Short(n.Title, 70)));
            LinkBox.ItemsSource = _doc.Nodes().Where(n => n.Kind != DialogNodeKind.Start && n.Element != node.Element
                    && (n.Kind == DialogNodeKind.Npc || kind == DialogNodeKind.Npc))
                .Select(n => new LinkItem { Node = n }).ToList();
            _filling = false;
        }

        private sealed class LinkItem
        {
            public DialogNode Node;
            public override string ToString() => (Node.Kind == DialogNodeKind.Answer ? "player: " : "NPC: ") + Short(Node.Title, 80);
        }

        private void ShowLogic()
        {
            var logic = _doc.Logic;
            var c = _node.Condition;
            var parts = c == null ? new List<object>() : logic.Parts(c)?.Cast<object>().ToList() ?? new List<object> { c };
            ConditionList.ItemsSource = parts.Count == 0 ? new[] { (FrameworkElement)new TextBlock { Text = "Always.", Foreground = (Brush)FindResource("Dim") } }
                : parts.Select(p => Row(logic.Describe(p), () => RemoveCondition(p))).ToList();
            AnyOfBox.Visibility = parts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            AnyOfBox.IsChecked = c != null && logic.Parts(c) != null && !logic.IsAll(c);
            var actions = _node.Actions?.Cast<object>().ToList() ?? new List<object>();
            ActionList.ItemsSource = actions.Count == 0 ? new[] { (FrameworkElement)new TextBlock { Text = "Nothing.", Foreground = (Brush)FindResource("Dim") } }
                : actions.Select(a => Row(logic.Describe(a), () => { _node.Actions.Remove(a); StepChanged(); })).ToList();
            ActionMaker.IsEnabled = _node.Kind != DialogNodeKind.Start;
        }

        private FrameworkElement Row(string text, Action remove)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var x = new Button { Content = "", FontFamily = (FontFamily)FindResource("IconFont"), Padding = new Thickness(6, 2, 6, 2), ToolTip = "Remove" };
            x.Click += (s, e) => remove();
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
            row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        private void RemoveCondition(object part)
        {
            var c = _node.Condition;
            var parts = _doc.Logic.Parts(c);
            if (parts == null || c == part) _node.Condition = null;
            else
            {
                parts.Remove(part);
                if (parts.Count == 1) _node.Condition = parts[0];
                else if (parts.Count == 0) _node.Condition = null;
            }
            StepChanged();
        }

        private void AddCondition(object condition)
        {
            var c = _node.Condition;
            if (c == null) _node.Condition = condition;
            else if (_doc.Logic.Parts(c) is System.Collections.IList parts) parts.Add(condition);
            else _node.Condition = _doc.Logic.Combine(true, new[] { c, condition });
            StepChanged();
        }

        private void OnAnyOf(object sender, RoutedEventArgs e)
        {
            var parts = _doc.Logic.Parts(_node.Condition);
            if (parts == null) return;
            _node.Condition = _doc.Logic.Combine(AnyOfBox.IsChecked != true, parts.Cast<object>().ToList());
            StepChanged();
        }

        private void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_filling || _node == null || _node.Kind == DialogNodeKind.Start) return;
            _node.Text = TextBox.Text;
            if (Tree.SelectedItem is TreeViewItem item) item.Header = Header(_node, false);
            Changed();
        }

        /// <summary>After a change of logic or links: redraw the tree, keep the step selected.</summary>
        private void StepChanged()
        {
            Changed();
            BuildTree(_node);
        }

        // ================= Condition and action makers =================

        private void BuildMakers()
        {
            var logic = new DialogLogic(_game);
            var items = new Items(_game);
            string Item(string text, bool path) => (items.Resolve(text) is ItemInfo i ? (path ? i.Path : i.Code) : null) ?? throw new ArgumentException($"no item '{text}' (pick one from the list)");
            IList<string> Choices(string f) => f == "skill" ? logic.Skills : f == "attribute" ? logic.Attributes : f == "gender" ? logic.Genders
                : f == "quest" ? CampaignQuests.Names(_game, _campaignFolder) : f == "item" ? items.Labels()
                : f == "zone" ? ZoneDocument.Catalog(_game, Directory.Exists(_campaignFolder) ? new[] { _campaignFolder } : new string[0]).Select(z => z.Name).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList() : null;
            IEnumerable<string> Variables() => _doc == null ? new string[0] : logic.Variables(_doc);
            ConditionMaker.Children.Add(UI.LogicMaker.Build(new[]
            {
                new UI.LogicKind("a yes/no variable is…", new[] { "variable", "yes/no" }, get => logic.VariableIs(get("variable"), get("yes/no") == "yes")),
                new UI.LogicKind("a number variable compares…", new[] { "variable", "comparison", "number" }, get => logic.NumberIs(get("variable"), get("comparison"), int.Parse(get("number")))),
                new UI.LogicKind("the player's skill is at least…", new[] { "skill", "number" }, get => logic.SkillAtLeast(get("skill"), int.Parse(get("number")))),
                new UI.LogicKind("the player's attribute is at least…", new[] { "attribute", "number" }, get => logic.AttributeAtLeast(get("attribute"), int.Parse(get("number")))),
                new UI.LogicKind("the player has an item", new[] { "item", "count" }, get => logic.HasItem(Item(get("item"), false), int.Parse(get("count")))),
                new UI.LogicKind("the player's gender is…", new[] { "gender" }, get => logic.PlayerGender(get("gender"))),
            }, c => { if (_node != null) AddCondition(c); }, Choices, Variables, SetStatus));
            ActionMaker.Children.Add(UI.LogicMaker.Build(new[]
            {
                new UI.LogicKind("set a yes/no variable", new[] { "variable", "yes/no" }, get => logic.SetVariable(get("variable"), get("yes/no") == "yes")),
                new UI.LogicKind("set a number variable", new[] { "variable", "number" }, get => logic.SetNumber(get("variable"), int.Parse(get("number")))),
                new UI.LogicKind("add to a number variable", new[] { "variable", "number" }, get => logic.AddToNumber(get("variable"), int.Parse(get("number")))),
                new UI.LogicKind("start a quest", new[] { "quest" }, get => logic.StartQuest(get("quest"))),
                new UI.LogicKind("complete a quest (gives its experience)", new[] { "quest" }, get => logic.CompleteQuest(get("quest"))),
                new UI.LogicKind("fail a quest", new[] { "quest" }, get => logic.FailQuest(get("quest"))),
                new UI.LogicKind("take an item from the player", new[] { "item", "count" }, get => logic.TakeItem(Item(get("item"), false), int.Parse(get("count")))),
                new UI.LogicKind("give the player an item", new[] { "item", "count" }, get => logic.GiveItem(Item(get("item"), true), int.Parse(get("count")))),
                new UI.LogicKind("start trading (the NPC must be a merchant)", new string[0], get => logic.StartTrading()),
                new UI.LogicKind("take the player to a zone", new[] { "zone", "waypoint" }, get => logic.TravelTo(get("zone"), get("waypoint"))),
                new UI.LogicKind("give the player experience (classic only)", new[] { "number" }, get => logic.GiveExperience(int.Parse(get("number")))),
            }, a => { if (_node != null) { _node.Actions.Add(a); StepChanged(); } }, Choices, Variables, SetStatus));
        }

        // ================= Step buttons =================

        private void UpdateButtons()
        {
            SaveButton.IsEnabled = SaveAsButton.IsEnabled = _doc != null;
            AddReplyButton.IsEnabled = _node != null;
            AddAnswerButton.IsEnabled = _node?.Kind == DialogNodeKind.Npc;
            UpButton.IsEnabled = DownButton.IsEnabled = UnlinkButton.IsEnabled = _node != null && _parent != null;
            DeleteButton.IsEnabled = _node != null && _node.Kind != DialogNodeKind.Start;
        }

        private void OnAddReply(object sender, RoutedEventArgs e)
        {
            if (_node == null) return;
            var line = _doc.NewNpcLine("");
            _doc.Link(_node, line);
            Changed();
            BuildTree(line);
            TextBox.Focus();
        }

        private void OnAddAnswer(object sender, RoutedEventArgs e)
        {
            if (_node?.Kind != DialogNodeKind.Npc) return;
            var answer = _doc.NewAnswer("");
            _doc.Link(_node, answer);
            Changed();
            BuildTree(answer);
            TextBox.Focus();
        }

        private void OnUp(object sender, RoutedEventArgs e) { if (_parent != null) { _doc.Move(_parent, _node, -1); StepChanged(); } }
        private void OnDown(object sender, RoutedEventArgs e) { if (_parent != null) { _doc.Move(_parent, _node, 1); StepChanged(); } }

        private void OnUnlink(object sender, RoutedEventArgs e)
        {
            if (_parent == null) return;
            _doc.Unlink(_parent, _node);
            Changed();
            BuildTree(_parent);
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_node == null || _node.Kind == DialogNodeKind.Start) return;
            var parent = _parent;
            _doc.Remove(_node);
            Changed();
            BuildTree(parent);
            SetStatus("Deleted the step (from every place it was linked).");
        }

        private void OnLink(object sender, RoutedEventArgs e)
        {
            if (_node == null || !(LinkBox.SelectedItem is LinkItem target)) return;
            try
            {
                _doc.Link(_node, target.Node);
                StepChanged();
            }
            catch (InvalidOperationException ex) { SetStatus("Not linked: " + ex.Message); }
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.Key == Key.S) { Save(_name); e.Handled = true; }
            else if (e.Key == Key.F1) { OnHelp(null, null); e.Handled = true; }
            else if (ctrl && e.Key == Key.N) { OnAddReply(null, null); e.Handled = true; }
            else if (ctrl && e.Key == Key.A && !(Keyboard.FocusedElement is TextBox)) { OnAddAnswer(null, null); e.Handled = true; }
            else if (e.Key == Key.Delete && !(Keyboard.FocusedElement is TextBox) && !(Keyboard.FocusedElement is ComboBox)) { OnDelete(null, null); e.Handled = true; }
        }

        private void OnHelp(object sender, RoutedEventArgs e) => UI.HelpWindow.Show(this, "Help — Dialog editor", DialogHelp.Pages);

        private void OnQuests(object sender, RoutedEventArgs e) => UI.QuestWindow.Show(this, _campaignFolder, null);
    }

    /// <summary>A small question with one text answer.</summary>
    internal static class Prompt
    {
        public static string Show(Window owner, string title, string question, string answer)
        {
            var box = new TextBox { Text = answer ?? "", Margin = new Thickness(0, 8, 0, 12), MinWidth = 380 };
            var ok = new Button { Content = "OK", IsDefault = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(16, 4, 16, 4) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
            var window = new Window
            {
                Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                Style = (Style)owner.FindResource("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(16), Children = { new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 }, box, buttons } },
            };
            ok.Click += (s, e) => window.DialogResult = true;
            window.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return window.ShowDialog() == true ? box.Text : null;
        }
    }
}
