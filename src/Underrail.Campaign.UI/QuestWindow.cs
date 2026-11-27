using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.UI
{
    /// <summary>
    /// The campaign's quests (<see cref="CampaignQuests"/>): name, journal heading and text, experience. Dialogs and triggers
    /// start, complete and fail them by name. Opened from the NPC studio, the dialog editor and the map editor.
    /// </summary>
    public static class QuestWindow
    {
        private static Window _open;

        /// <param name="saved">Called after each save (to refresh quest pickers).</param>
        public static void Show(Window owner, string campaignFolder, Action saved)
        {
            if (_open != null) { _open.Activate(); return; }
            List<Quest> quests;
            try { quests = CampaignQuests.Load(campaignFolder); }
            catch (Exception ex)
            {
                MessageBox.Show(owner, $"Could not read {CampaignQuests.FileOf(campaignFolder)}:\n{ex.Message}", "Quests", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var campaign = System.IO.Path.GetFileName(campaignFolder.TrimEnd('\\', '/'));
            bool dirty = false, filling = false;
            Quest current = null;
            Brush R(string key) => (Brush)owner.FindResource(key);

            // ----- List -----
            var list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            void FillList(Quest select)
            {
                filling = true;
                list.ItemsSource = null;
                list.ItemsSource = quests;
                list.SelectedItem = select;
                filling = false;
            }
            var add = new Button { Content = "New quest", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
            var remove = new Button { Content = "Delete", Padding = new Thickness(10, 3, 10, 3) };
            AutomationProperties.SetAutomationId(add, "NewQuest");
            var listButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { add, remove } };
            var left = new DockPanel { Margin = new Thickness(10), Width = 250 };
            var listTitle = new TextBlock { Text = "QUESTS IN " + campaign.ToUpperInvariant(), Style = (Style)owner.FindResource("SectionTitle"), Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(listTitle, Dock.Top);
            DockPanel.SetDock(listButtons, Dock.Bottom);
            left.Children.Add(listTitle);
            left.Children.Add(listButtons);
            left.Children.Add(list);

            // ----- Form -----
            TextBlock Label(string text) => new TextBlock { Text = text, Foreground = R("Dim"), Margin = new Thickness(0, 10, 0, 3) };
            TextBlock Hint(string text) => new TextBlock { Text = text, Foreground = R("Dim"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
            var name = new TextBox();
            var group = new ComboBox { IsEditable = true };
            var journal = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var classic = new TextBox { Width = 80 };
            var oddity = new TextBox { Width = 80 };
            AutomationProperties.SetAutomationId(name, "QuestName");
            AutomationProperties.SetAutomationId(group, "QuestGroup");
            AutomationProperties.SetAutomationId(journal, "QuestJournal");
            AutomationProperties.SetAutomationId(classic, "QuestClassicXp");
            AutomationProperties.SetAutomationId(oddity, "QuestOddityXp");
            var xp = new StackPanel { Orientation = Orientation.Horizontal, Children =
            {
                new TextBlock { Text = "Classic", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }, classic,
                new TextBlock { Text = "Oddity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 6, 0) }, oddity,
            } };
            var form = new StackPanel { Margin = new Thickness(16, 10, 16, 10), Children =
            {
                Label("Name"), name,
                Hint("One word: letters, digits, _. Dialogs and triggers use it to start, complete or fail the quest. Start it with your campaign's name (e.g. " + Safe(campaign) + "_findRing) so it can't clash with a game quest."),
                Label("Journal heading"), group,
                Hint("The journal lists quests under headings; the game's are places (South Gate Station, Core City)."),
                Label("Journal text"), journal,
                Hint("What to do and where, in one or two sentences, as the game writes them: \"Find Marta's ring in the flooded well north of the bar.\""),
                Label("Experience when completed"), xp,
                Hint("Classic: the game gives 50 for small errands, 500–1500 for ordinary quests, 3000–10000 for big ones; the player gets 1% more per Intelligence point above 4. Oddity (the other experience system): 0–1 small, 1–3 ordinary, 5–10 big."),
            } };
            var empty = new TextBlock { Text = "No quest selected. Press New quest.", Foreground = R("Dim"), Margin = new Thickness(16) };
            var how = new Border { Style = (Style)owner.FindResource("Card"), Margin = new Thickness(16, 6, 16, 16), Child = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = R("Dim"), FontSize = 11, Text =
                "How quests work: a dialog action or a trigger job \"start a quest\" puts it in the journal. \"complete a quest\" moves it to completed and gives the experience; \"fail a quest\" moves it to failed. "
                + "Quests have no steps: to track progress, set a variable (context.<name>) next to it and test that in dialogs and triggers. The game loads quests when it starts: restart it after saving." } };
            var right = new StackPanel();
            var scroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            // ----- Bottom bar -----
            var status = new TextBlock { Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var save = new Button { Content = "Save", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetAutomationId(save, "SaveQuests");
            var bottom = new DockPanel { Margin = new Thickness(10, 6, 10, 6) };
            DockPanel.SetDock(save, Dock.Right);
            bottom.Children.Add(save);
            bottom.Children.Add(status);
            var bottomBorder = new Border { Background = R("Surface"), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = bottom };

            void ShowQuest(Quest q)
            {
                current = q;
                right.Children.Clear();
                right.Children.Add(q == null ? (UIElement)empty : form);
                right.Children.Add(how);
                remove.IsEnabled = q != null;
                if (q == null) return;
                filling = true;
                name.Text = q.Name;
                group.ItemsSource = new[] { campaign }.Concat(quests.Select(x => x.Group)).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                group.Text = q.Group;
                journal.Text = q.Journal;
                classic.Text = q.ClassicXp.ToString();
                oddity.Text = q.OddityXp.ToString();
                filling = false;
            }
            void Edited()
            {
                if (filling || current == null) return;
                current.Name = name.Text.Trim();
                current.Group = group.Text.Trim();
                current.Journal = journal.Text.Trim();
                current.ClassicXp = int.TryParse(classic.Text.Trim(), out var c) ? c : current.ClassicXp;
                current.OddityXp = int.TryParse(oddity.Text.Trim(), out var o) ? o : current.OddityXp;
                dirty = true;
                status.Text = CampaignQuests.Problem(current) ?? "Not saved yet.";
            }
            name.TextChanged += (s, e) => { Edited(); if (!filling) list.Items.Refresh(); };
            group.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => Edited()));
            journal.TextChanged += (s, e) => Edited();
            classic.TextChanged += (s, e) => Edited();
            oddity.TextChanged += (s, e) => Edited();
            list.SelectionChanged += (s, e) => { if (!filling) ShowQuest(list.SelectedItem as Quest); };
            add.Click += (s, e) =>
            {
                var n = 1;
                while (quests.Any(x => string.Equals(x.Name, $"{Safe(campaign)}_quest{n}", StringComparison.OrdinalIgnoreCase))) n++;
                var q = new Quest { Name = $"{Safe(campaign)}_quest{n}", Group = quests.LastOrDefault()?.Group ?? campaign, ClassicXp = 500, OddityXp = 1 };
                quests.Add(q);
                dirty = true;
                FillList(q);
                ShowQuest(q);
                name.Focus();
                name.SelectAll();
                status.Text = "Write the journal text, then Save.";
            };
            remove.Click += (s, e) =>
            {
                if (current == null) return;
                if (MessageBox.Show(_open, $"Delete quest {current.Name}? Dialogs and triggers that use it will do nothing.", "Quests", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                quests.Remove(current);
                dirty = true;
                FillList(null);
                ShowQuest(null);
                status.Text = "Deleted (not saved yet).";
            };
            bool Save()
            {
                try
                {
                    CampaignQuests.Save(campaignFolder, quests);
                    dirty = false;
                    status.Text = $"Saved {quests.Count} quest{(quests.Count == 1 ? "" : "s")} to {CampaignQuests.FileOf(campaignFolder)}. Restart the game to load them.";
                    saved?.Invoke();
                    return true;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    status.Text = "Not saved: " + ex.Message;
                    return false;
                }
            }
            save.Click += (s, e) => Save();

            var root = new DockPanel();
            DockPanel.SetDock(bottomBorder, Dock.Bottom);
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(bottomBorder);
            root.Children.Add(new Border { Background = R("Surface"), Child = left, BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(0, 0, 1, 0) }.Also(b => DockPanel.SetDock(b, Dock.Left)));
            root.Children.Add(scroll);
            _open = new Window
            {
                Title = $"Quests — {campaign}", Owner = owner, Width = 900, Height = 640, MinWidth = 700, MinHeight = 450, Content = root,
                Style = (Style)owner.FindResource("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            _open.InputBindings.Add(new KeyBinding(new Command(() => Save()), Key.S, ModifierKeys.Control));
            _open.Closing += (s, e) =>
            {
                if (!dirty) return;
                var r = MessageBox.Show(_open, "Save the quests?", "Unsaved quests", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel || (r == MessageBoxResult.Yes && !Save())) e.Cancel = true;
            };
            _open.Closed += (s, e) => _open = null;
            FillList(quests.FirstOrDefault());
            ShowQuest(quests.FirstOrDefault());
            status.Text = quests.Count == 0 ? "No quests yet." : $"{quests.Count} quest{(quests.Count == 1 ? "" : "s")}.";
            _open.Show();
        }

        /// <summary>A campaign name as the start of a quest name: letters, digits and _ only.</summary>
        private static string Safe(string campaign)
        {
            var s = new string((campaign ?? "").Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            return s.Length == 0 ? "my" : char.ToLowerInvariant(s[0]) + s.Substring(1);
        }

        private static T Also<T>(this T o, Action<T> a) { a(o); return o; }

        private sealed class Command : ICommand
        {
            private readonly Action _run;
            public Command(Action run) => _run = run;
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) => _run();
        }
    }
}
