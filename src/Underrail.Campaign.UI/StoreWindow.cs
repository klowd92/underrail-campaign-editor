using System;
using System.Collections.Generic;
using System.IO;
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
    /// Stores (<see cref="StoreDocument"/>): the campaign's (editable) and the game's (to look at and copy). A store is what a
    /// merchant sells: shipments of items (some arriving only when a condition holds), the currencies it takes, how often it
    /// restocks. An NPC becomes a merchant in the NPC studio (Merchant) and trades through a dialog answer (start trading).
    /// </summary>
    public static class StoreWindow
    {
        private static Window _open;

        /// <param name="saved">Called after each save (to refresh store pickers).</param>
        public static void Show(Window owner, GameRuntime game, string campaignFolder, Action saved, string open = null)
        {
            if (_open != null) { _open.Activate(); return; }
            var campaign = Path.GetFileName(campaignFolder.TrimEnd('\\', '/'));
            Brush R(string key) => (Brush)owner.FindResource(key);
            Style S(string key) => (Style)owner.FindResource(key);
            var items = new Items(game);
            StoreDocument doc = null;
            string name = null;
            bool mine = false, dirty = false;

            // ----- List -----
            var list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            void FillList(string select)
            {
                var own = StoreDocument.CampaignNames(campaignFolder);
                var entries = own.Select(n => "★ " + n).Concat(StoreDocument.Names(game, null).Where(n => !own.Contains(n, StringComparer.OrdinalIgnoreCase))).ToList();
                list.ItemsSource = entries;
                list.SelectedItem = select == null ? null : entries.FirstOrDefault(e => e.TrimStart('★', ' ') == select);
            }
            var newButton = new Button { Content = "New store from this", Padding = new Thickness(10, 3, 10, 3), IsEnabled = false,
                ToolTip = "A new store in your campaign, starting from the selected store's currencies, restock time and what it buys; its own shipments empty" };
            var left = new DockPanel { Margin = new Thickness(10), Width = 260 };
            var listTitle = new TextBlock { Text = "STORES", Style = S("SectionTitle"), Margin = new Thickness(0, 0, 0, 4) };
            var listHint = new TextBlock { Text = "Your campaign's first (★), then the game's.", Foreground = R("Dim"), FontSize = 11, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(listTitle, Dock.Top); DockPanel.SetDock(listHint, Dock.Top); DockPanel.SetDock(newButton, Dock.Bottom);
            newButton.Margin = new Thickness(0, 8, 0, 0);
            left.Children.Add(listTitle); left.Children.Add(listHint); left.Children.Add(newButton); left.Children.Add(list);

            // ----- Editor -----
            var body = new StackPanel { Margin = new Thickness(16, 10, 16, 16) };
            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var status = new TextBlock { Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var save = new Button { Content = "Save", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
            AutomationProperties.SetAutomationId(save, "SaveStore");
            var bottom = new DockPanel { Margin = new Thickness(10, 6, 10, 6) };
            DockPanel.SetDock(save, Dock.Right);
            bottom.Children.Add(save); bottom.Children.Add(status);

            void Changed() { dirty = true; save.IsEnabled = mine; status.Text = "Not saved yet."; }
            TextBlock Dim(string text, double size = 11) => new TextBlock { Text = text, Foreground = R("Dim"), FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            Button Small(string text, string tip, Action act, string of = null)
            {
                var b = new Button { Content = text, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(4, 0, 0, 0), ToolTip = tip, IsEnabled = mine };
                if (of != null) AutomationProperties.SetName(b, $"{text} {of}");
                b.Click += (s, e) => { act(); Changed(); Fill(); };
                return b;
            }
            FrameworkElement Row(string text, params FrameworkElement[] right)
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                foreach (var r in right.Reverse()) { DockPanel.SetDock(r, Dock.Right); row.Children.Add(r); }
                row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                return row;
            }
            ComboBox ItemPicker()
            {
                var box = new ComboBox { IsEditable = true, IsTextSearchEnabled = true, ItemsSource = items.Labels(), ToolTip = "Type to find an item by name" };
                box.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
                VirtualizingPanel.SetIsVirtualizing(box, true);
                return box;
            }

            void Fill()
            {
                body.Children.Clear();
                if (doc == null) { body.Children.Add(Dim("Pick a store on the left.", 13)); return; }
                body.Children.Add(new TextBlock { Text = name, FontSize = 18, FontWeight = FontWeights.SemiBold });
                body.Children.Add(Dim(mine ? $"Your store: {StoreDocument.CampaignFile(campaignFolder, name).Substring(campaignFolder.Length).TrimStart('\\')}"
                    : "A game store: look, or press New store from this to make your own from it."));

                body.Children.Add(new TextBlock { Text = "MONEY AND RESTOCKING", Style = S("SectionTitle"), Margin = new Thickness(0, 14, 0, 6) });
                var restock = new TextBox { Width = 70, Text = doc.RestockMinutes?.ToString() ?? "", IsEnabled = mine };
                AutomationProperties.SetAutomationId(restock, "RestockMinutes");
                restock.LostFocus += (s, e) =>
                {
                    int? v = int.TryParse(restock.Text.Trim(), out var n) && n > 0 ? n : (int?)null;
                    if (v != doc.RestockMinutes) { doc.RestockMinutes = v; Changed(); }
                };
                body.Children.Add(new Border { Style = S("Card"), Child = new StackPanel { Children =
                {
                    Row("Restocks every (game minutes; empty: never)", restock),
                    Dim($"Takes: {string.Join(", ", doc.Currencies.Select(c => items.Find(c)?.Name ?? c))}. Buys {doc.Buys.Count} kinds of items, as the store it was made from."),
                    Dim("A game day is 1440 minutes. The game's stores restock every 90 to 4320 minutes."),
                } } });

                body.Children.Add(new TextBlock { Text = "SHIPMENTS", Style = S("SectionTitle"), Margin = new Thickness(0, 14, 0, 6) });
                body.Children.Add(Dim("What the merchant sells. Each shipment arrives once, when its condition holds (none: from the start); restocking refills what was sold."));
                foreach (var shipment in doc.Shipments)
                {
                    var sh = shipment;
                    var card = new StackPanel();
                    var title = new TextBox { Text = sh.Name, IsEnabled = mine, FontWeight = FontWeights.SemiBold, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
                    title.LostFocus += (s, e) => { if (title.Text.Trim() != sh.Name) { sh.Name = title.Text.Trim(); Changed(); } };
                    card.Children.Add(Row("", title, Small("Remove shipment", "Delete this shipment", () => doc.RemoveShipment(sh), sh.Name)));
                    var cond = sh.Condition == null ? "arrives from the start" : "arrives when " + new DialogLogic(game).Describe(sh.Condition);
                    var replace = new CheckBox { Content = "Replaces what is left of earlier shipments", IsChecked = sh.ReplacesOld, IsEnabled = mine, Margin = new Thickness(0, 2, 0, 2) };
                    replace.Click += (s, e) => { sh.ReplacesOld = replace.IsChecked == true; Changed(); };
                    var variable = new TextBox { Width = 180, Text = "context.", IsEnabled = mine, ToolTip = "A yes/no variable, set by a dialog or a trigger: the shipment arrives once it is yes" };
                    card.Children.Add(Row(cond,
                        sh.Condition == null ? (FrameworkElement)new TextBlock() : Small("Always", "Arrives from the start", () => sh.Condition = null, sh.Name),
                        variable, Small("When yes", "Arrives once this yes/no variable is yes", () =>
                        {
                            var v = variable.Text.Trim();
                            if (v.Length > "context.".Length) sh.Condition = new DialogLogic(game).VariableIs(v, true);
                        }, sh.Name)));
                    card.Children.Add(replace);
                    foreach (var it in sh.Items)
                    {
                        var item = it;
                        var count = new TextBox { Width = 44, Text = item.Stacks.ToString(), IsEnabled = mine };
                        count.LostFocus += (s, e) => { if (int.TryParse(count.Text, out var n) && n >= 1 && n != item.Stacks) { item.Item.SetProp("Stacks", n); Changed(); } };
                        card.Children.Add(Row(item.Name, count, Small("Remove", "Not sold", () => sh.Remove(item), item.Path)));
                    }
                    foreach (var r in sh.Random)
                    {
                        var entry = r;
                        card.Children.Add(Row("random: " + entry.Words, Small("Remove", "Not rolled", () => sh.RemoveRandom(entry), entry.Words)));
                    }
                    if (sh.Items.Count == 0 && sh.Random.Count == 0) card.Children.Add(Dim("no items yet"));
                    if (mine)
                    {
                        var picker = ItemPicker();
                        var howMany = new TextBox { Width = 44, Text = "1" };
                        var add = new Button { Content = "Add", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) };
                        AutomationProperties.SetName(add, "Add to " + sh.Name);
                        AutomationProperties.SetAutomationId(picker, "StoreItem_" + doc.Shipments.FindIndex(x => x.Data == sh.Data));
                        add.Click += (s, e) =>
                        {
                            var info = items.Resolve(picker.Text);
                            if (info == null) { status.Text = "Pick an item from the list (type part of its name)."; return; }
                            sh.Add(info.Path, int.TryParse(howMany.Text, out var n) && n > 0 ? n : 1);
                            Changed(); Fill();
                            status.Text = $"Added {info.Name} to {sh.Name}.";
                        };
                        var addRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                        DockPanel.SetDock(add, Dock.Right); DockPanel.SetDock(howMany, Dock.Right);
                        howMany.Margin = new Thickness(6, 0, 0, 0);
                        addRow.Children.Add(add); addRow.Children.Add(howMany); addRow.Children.Add(picker);
                        card.Children.Add(addRow);
                    }
                    body.Children.Add(new Border { Style = S("Card"), Margin = new Thickness(0, 0, 0, 8), Child = card });
                }
                if (mine)
                {
                    var addShipment = new Button { Content = "Add a shipment", Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left };
                    addShipment.Click += (s, e) => { doc.AddShipment($"Shipment {doc.Shipments.Count + 1}"); Changed(); Fill(); };
                    body.Children.Add(addShipment);
                }
                body.Children.Add(new Border { Style = S("Card"), Margin = new Thickness(0, 12, 0, 0), Child = Dim(
                    "Make a merchant: in the NPC studio pick this store as the NPC's Merchant and save; place the NPC with the map editor; in its dialog, give an answer the action \"start trading\" (e.g. \"Let's trade.\"). The game reads stores when trading starts: restart it after saving.") });
            }

            bool Save()
            {
                if (doc == null || !mine) return true;
                try
                {
                    doc.Save(StoreDocument.CampaignFile(campaignFolder, name));
                    dirty = false; save.IsEnabled = false;
                    status.Text = $"Saved {name}.";
                    saved?.Invoke();
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    status.Text = "Not saved: " + ex.Message;
                    return false;
                }
            }
            bool Leave()
            {
                if (!dirty || !mine) return true;
                var r = MessageBox.Show(_open, $"Save store {name}?", "Unsaved store", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                return r == MessageBoxResult.No || (r == MessageBoxResult.Yes && Save());
            }
            void OpenStore(string entry)
            {
                if (entry == null) return;
                var n = entry.TrimStart('★', ' ');
                mine = entry.StartsWith("★", StringComparison.Ordinal);
                try { doc = StoreDocument.Open(game, StoreDocument.FileOf(game, mine ? campaignFolder : null, n)); name = n; }
                catch (Exception ex) { doc = null; status.Text = $"Can't read {n}: {ex.Message}"; }
                dirty = false; save.IsEnabled = false; newButton.IsEnabled = doc != null;
                Fill();
            }
            bool filling = false;
            list.SelectionChanged += (s, e) =>
            {
                if (filling) return;
                if (!Leave()) { filling = true; FillList(name); filling = false; return; }
                OpenStore(list.SelectedItem as string);
            };
            newButton.Click += (s, e) =>
            {
                if (doc == null || !Leave()) return;
                var suggested = (name.StartsWith(campaign + "_", StringComparison.OrdinalIgnoreCase) ? name : campaign.ToLowerInvariant() + "_" + name) + (mine ? "_copy" : "");
                var newName = Ask(owner, "New store", "Name of the new store (letters, digits, _):", suggested);
                if (string.IsNullOrWhiteSpace(newName)) return;
                if (!CampaignAssets.IsValidId(newName)) { status.Text = "Letters, digits, _ and - only."; return; }
                if (StoreDocument.CampaignNames(campaignFolder).Contains(newName, StringComparer.OrdinalIgnoreCase)) { status.Text = $"There is already a store {newName}."; return; }
                doc = StoreDocument.NewFrom(game, StoreDocument.FileOf(game, mine ? campaignFolder : null, name));
                name = newName; mine = true;
                Save();
                filling = true; FillList(name); filling = false;
                Fill();
                status.Text = $"New store {name}: add items to its shipment, then Save.";
            };
            save.Click += (s, e) => Save();

            var root = new DockPanel();
            var bottomBorder = new Border { Background = R("Surface"), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = bottom };
            var leftBorder = new Border { Background = R("Surface"), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(0, 0, 1, 0), Child = left };
            DockPanel.SetDock(bottomBorder, Dock.Bottom); DockPanel.SetDock(leftBorder, Dock.Left);
            root.Children.Add(bottomBorder); root.Children.Add(leftBorder); root.Children.Add(scroll);
            _open = new Window
            {
                Title = $"Stores — {campaign}", Owner = owner, Width = 1000, Height = 760, MinWidth = 760, MinHeight = 480, Content = root,
                Style = S("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            _open.KeyDown += (s, e) => { if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) Save(); };
            _open.Closing += (s, e) => { if (!Leave()) e.Cancel = true; };
            _open.Closed += (s, e) => _open = null;
            filling = true; FillList(open); filling = false;
            if (open != null) OpenStore(list.SelectedItem as string); else Fill();
            status.Text = $"{StoreDocument.CampaignNames(campaignFolder).Count} stores in {campaign}.";
            _open.Show();
        }

        /// <summary>A small question with one text answer (null: cancelled).</summary>
        public static string Ask(Window owner, string title, string question, string answer)
        {
            var box = new TextBox { Text = answer, Margin = new Thickness(0, 8, 0, 8) };
            var ok = new Button { Content = "OK", IsDefault = true, Padding = new Thickness(16, 3, 16, 3), Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 3, 12, 3) };
            var w = new Window
            {
                Title = title, Owner = _open ?? owner, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                Style = (Style)owner.FindResource("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(16), Children = { new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap }, box,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } } } },
            };
            ok.Click += (s, e) => { w.DialogResult = true; };
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return w.ShowDialog() == true ? box.Text.Trim() : null;
        }
    }
}
