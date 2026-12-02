using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Underrail.Campaign.Core;
using Texture = Underrail.Campaign.Core.Rendering.Texture;

namespace Underrail.Campaign.UI
{
    /// <summary>
    /// Items (<see cref="ItemDefinition"/>, <see cref="CampaignItems"/>): the campaign's own (editable) and the game's (to look at
    /// and make a new one like). A new item is a copy of another: its kind, animations and sounds stay; its name, description,
    /// icon, numbers, armor, effects and abilities are edited here. On the right, the item roughly as the game's tooltip shows it.
    /// </summary>
    public static class ItemWindow
    {
        private static Window _open;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A row of the item list: icon (made when the row is first shown), name, path.</summary>
        public sealed class Row
        {
            private readonly GameRuntime _game;
            private ImageSource _icon;
            private bool _iconDone;
            internal Row(GameRuntime game, ItemInfo info) { _game = game; Info = info; }
            public ItemInfo Info { get; }
            public string Title => (Info.Campaign != null ? "★ " : "") + Info.Name;
            public string Path => Info.Path;
            public ImageSource Icon
            {
                get
                {
                    if (_iconDone) return _icon;
                    _iconDone = true;
                    try
                    {
                        var file = Items.DefinitionFile(_game, Info.Path);
                        if (file != null) _icon = ToImage(CampaignItems.IconPicture(_game, Items.Campaigns, ItemDefinition.Open(_game, file).Icon));
                    }
                    catch (Exception) { }
                    return _icon;
                }
            }
            /// <summary>What UI Automation reads as the row's name.</summary>
            public override string ToString() => $"{Title}  ({Info.Path})";
        }

        internal static ImageSource ToImage(Texture t)
        {
            if (t == null) return null;
            var bgra = new byte[t.Pixels.Length * 4];
            for (int i = 0; i < t.Pixels.Length; i++)
            {
                uint p = t.Pixels[i];
                bgra[i * 4] = (byte)(p >> 16); bgra[i * 4 + 1] = (byte)(p >> 8); bgra[i * 4 + 2] = (byte)p; bgra[i * 4 + 3] = (byte)(p >> 24);
            }
            var image = BitmapSource.Create(t.Width, t.Height, 96, 96, PixelFormats.Pbgra32, null, bgra, t.Width * 4);
            image.Freeze();
            return image;
        }

        /// <param name="saved">Called after each save or delete (to refresh item pickers).</param>
        public static void Show(Window owner, GameRuntime game, string campaignFolder, Action saved, string open = null)
        {
            if (_open != null) { _open.Activate(); return; }
            campaignFolder = System.IO.Path.GetFullPath(campaignFolder).TrimEnd('\\');
            var campaign = CampaignItems.Campaign(campaignFolder);
            if (!Items.Campaigns.Contains(campaignFolder, StringComparer.OrdinalIgnoreCase))
                Items.UseCampaigns(game, new[] { campaignFolder }.Concat(Items.Campaigns));
            Brush R(string key) => (Brush)owner.FindResource(key);
            Style S(string key) => (Style)owner.FindResource(key);
            var catalog = new Items(game);
            ItemDefinition item = null;
            ItemInfo info = null;
            string id = null;               // the campaign item's id, null for a game item
            bool dirty = false, showAll = false;

            // ----- List -----
            var filter = new TextBox { Margin = new Thickness(0, 0, 0, 6), ToolTip = "Type part of a name, code or path" };
            AutomationProperties.SetAutomationId(filter, "ItemFilter");
            var mineOnly = new CheckBox { Content = "Only my campaign's items", Margin = new Thickness(0, 0, 0, 6), Foreground = R("Dim") };
            AutomationProperties.SetAutomationId(mineOnly, "MineOnly");
            var list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(list, "ItemList");
            VirtualizingPanel.SetIsVirtualizing(list, true);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            {
                var template = new DataTemplate(typeof(Row));
                var dock = new FrameworkElementFactory(typeof(DockPanel));
                dock.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 2));
                var img = new FrameworkElementFactory(typeof(Image));
                img.SetValue(FrameworkElement.WidthProperty, 30.0);
                img.SetValue(FrameworkElement.HeightProperty, 30.0);
                img.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
                img.SetValue(DockPanel.DockProperty, Dock.Left);
                img.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.NearestNeighbor);
                img.SetBinding(Image.SourceProperty, new Binding("Icon") { IsAsync = false });
                var texts = new FrameworkElementFactory(typeof(StackPanel));
                texts.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                var title = new FrameworkElementFactory(typeof(TextBlock));
                title.SetBinding(TextBlock.TextProperty, new Binding("Title"));
                title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                var path = new FrameworkElementFactory(typeof(TextBlock));
                path.SetBinding(TextBlock.TextProperty, new Binding("Path"));
                path.SetValue(TextBlock.ForegroundProperty, R("Dim"));
                path.SetValue(TextBlock.FontSizeProperty, 10.5);
                path.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                texts.AppendChild(title); texts.AppendChild(path);
                dock.AppendChild(img); dock.AppendChild(texts);
                template.VisualTree = dock;
                list.ItemTemplate = template;
            }
            List<Row> rows = new List<Row>();
            void FillList(string selectPath)
            {
                var f = filter.Text.Trim();
                rows = catalog.All().Where(i => mineOnly.IsChecked != true || i.Campaign != null)
                    .Where(i => f.Length == 0 || i.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0
                    || i.Code.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || i.Path.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(i => new Row(game, i)).ToList();
                list.ItemsSource = rows;
                list.SelectedItem = selectPath == null ? null : rows.FirstOrDefault(r => string.Equals(r.Path, selectPath, StringComparison.OrdinalIgnoreCase));
            }
            var newButton = new Button { Content = "New item like this", Padding = new Thickness(10, 3, 10, 3), IsEnabled = false, Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "A new item in your campaign: a copy of the selected one (its kind, look in hand, sounds and effects), to rename and change" };
            AutomationProperties.SetAutomationId(newButton, "NewItem");
            var left = new DockPanel { Margin = new Thickness(10), Width = 290 };
            var listTitle = new TextBlock { Text = "ITEMS", Style = S("SectionTitle"), Margin = new Thickness(0, 0, 0, 4) };
            var listHint = new TextBlock { Text = "Your campaign's first (★), then the game's.", Foreground = R("Dim"), FontSize = 11, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var c in new FrameworkElement[] { listTitle, listHint, filter, mineOnly }) DockPanel.SetDock(c, Dock.Top);
            DockPanel.SetDock(newButton, Dock.Bottom);
            foreach (var c in new FrameworkElement[] { listTitle, listHint, filter, mineOnly, newButton, list }) left.Children.Add(c);

            // ----- Editor and preview -----
            var body = new StackPanel { Margin = new Thickness(18, 12, 18, 18) };
            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var preview = new StackPanel { Margin = new Thickness(14) };
            var previewPanel = new Border
            {
                Width = 320, Background = R("Surface"), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(1, 0, 0, 0),
                Child = new ScrollViewer { Content = preview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            };
            var status = new TextBlock { Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            AutomationProperties.SetAutomationId(status, "ItemStatus");
            var save = new Button { Content = "Save", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
            var delete = new Button { Content = "Delete", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false,
                ToolTip = "Delete this item and its icon from the campaign" };
            AutomationProperties.SetAutomationId(save, "SaveItem");
            AutomationProperties.SetAutomationId(delete, "DeleteItem");
            var bottom = new DockPanel { Margin = new Thickness(10, 6, 10, 6) };
            DockPanel.SetDock(save, Dock.Right); DockPanel.SetDock(delete, Dock.Right);
            bottom.Children.Add(save); bottom.Children.Add(delete); bottom.Children.Add(status);

            bool mine() => id != null;
            var pending = new List<Func<bool>>();   // the shown fields' write-backs, run before saving
            void Status(string text, bool notice = false)
            {
                status.Text = text;
                status.Foreground = notice ? R("WarningBrush") : R("Dim");
                status.FontWeight = notice ? FontWeights.SemiBold : FontWeights.Normal;
            }
            void Changed() { dirty = true; save.IsEnabled = mine(); Status("Not saved yet: Save (Ctrl+S) keeps the changes.", true); RefreshPreview(); }
            TextBlock Dim(string text, double size = 11) => new TextBlock { Text = text, Foreground = R("Dim"), FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            TextBlock Section(string text) => new TextBlock { Text = text, Style = S("SectionTitle"), Margin = new Thickness(0, 16, 0, 6) };
            FrameworkElement Row(string text, string tip, params FrameworkElement[] right)
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1), ToolTip = tip };
                foreach (var r in right.Reverse()) { DockPanel.SetDock(r, Dock.Right); row.Children.Add(r); }
                row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                return row;
            }
            // Label and input pairs, two to a row: shorter forms, labels next to their boxes.
            FrameworkElement Pairs(params (string Label, string Tip, FrameworkElement Input)[] cells)
            {
                var grid = new Grid();
                foreach (var w in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(28), new GridLength(1, GridUnitType.Star), GridLength.Auto })
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
                for (int i = 0; i < cells.Length; i++)
                {
                    if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    int row = i / 2, col = (i % 2) * 3;
                    var label = new TextBlock { Text = cells[i].Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                        ToolTip = cells[i].Tip, Margin = new Thickness(0, 2, 8, 2) };
                    Grid.SetRow(label, row); Grid.SetColumn(label, col);
                    var input = cells[i].Input;
                    input.Margin = new Thickness(0, 2, 0, 2);
                    input.HorizontalAlignment = HorizontalAlignment.Left;
                    if (cells[i].Tip != null && input.ToolTip == null) input.ToolTip = cells[i].Tip;
                    Grid.SetRow(input, row); Grid.SetColumn(input, col + 1);
                    grid.Children.Add(label); grid.Children.Add(input);
                }
                return grid;
            }
            /// A text field that writes back when it loses focus or on Save; a wrong value is put back and explained.
            TextBox Field(string automationId, string value, Func<string, string> apply, double width = 80)
            {
                var box = new TextBox { Width = width, Text = value, IsEnabled = mine() };
                AutomationProperties.SetAutomationId(box, automationId);
                bool Commit()
                {
                    if (box.Text == value) return true;
                    string problem;
                    try { problem = apply(box.Text.Trim()); }
                    catch (Exception ex) when (ex is ArgumentException || ex is FormatException || ex is OverflowException || ex is InvalidOperationException) { problem = ex.Message; }
                    if (problem != null) { Status(problem, true); box.Text = value; return false; }
                    value = box.Text; Changed();
                    return true;
                }
                box.LostFocus += (s, e) => Commit();
                box.KeyDown += (s, e) => { if (e.Key == Key.Enter && !box.AcceptsReturn) Commit(); };
                pending.Add(Commit);
                return box;
            }
            ComboBox Choice(string automationId, IEnumerable<string> options, string selected, Action<string> apply, double width = 140)
            {
                var box = new ComboBox { Width = width, ItemsSource = options.ToList(), SelectedItem = selected, IsEnabled = mine() };
                AutomationProperties.SetAutomationId(box, automationId);
                box.SelectionChanged += (s, e) =>
                {
                    if (!(box.SelectedItem is string v) || v == selected) return;
                    try { apply(v); selected = v; Changed(); }
                    catch (ArgumentException ex) { Status(ex.Message, true); }
                };
                return box;
            }
            string Num(string text, double min, double max, Action<double> set)
            {
                if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, Inv, out var v)) return $"'{text}' is not a number.";
                if (v < min || v > max) return $"{v.ToString(Inv)} is outside {min.ToString(Inv)} to {max.ToString(Inv)}.";
                set(v); return null;
            }
            string Whole(string text, int min, int max, Action<int> set)
            {
                if (!int.TryParse(text, NumberStyles.Integer, Inv, out var v)) return $"'{text}' is not a whole number.";
                if (v < min || v > max) return $"{v} is outside {min} to {max}.";
                set(v); return null;
            }
            string D(double v) => v.ToString("0.###", Inv);
            string Pc(double v) => (v * 100).ToString("0.#", Inv);
            ImageSource IconImage() => ToImage(CampaignItems.IconPicture(game, Items.Campaigns, item.Icon));
            Image BigIcon(double size)
            {
                var image = new Image { Width = size, Height = size, Source = IconImage(), Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                return image;
            }

            // The item roughly as the game's tooltip lists it.
            void RefreshPreview()
            {
                preview.Children.Clear();
                preview.Children.Add(new TextBlock { Text = "AS THE GAME SHOWS IT", Style = S("SectionTitle"), Margin = new Thickness(0, 0, 0, 8) });
                if (item == null) { preview.Children.Add(Dim("The selected item's tooltip, roughly as the game draws it.")); return; }
                var card = new StackPanel();
                card.Children.Add(new Border { Background = R("Bg"), CornerRadius = new CornerRadius(3), Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 8), Child = BigIcon(66) });
                foreach (var (style, text) in ItemWords.Tooltip(item))
                {
                    var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
                    switch (style)
                    {
                        case "title": t.FontSize = 15; t.FontWeight = FontWeights.SemiBold; t.Foreground = Brushes.White; break;
                        case "note": t.Foreground = R("Dim"); t.Margin = new Thickness(0, 0, 0, 6); break;
                        case "good": t.Foreground = new SolidColorBrush(Color.FromRgb(110, 200, 110)); break;
                        case "bad": t.Foreground = new SolidColorBrush(Color.FromRgb(235, 120, 100)); break;
                        case "equip": t.Foreground = new SolidColorBrush(Color.FromRgb(150, 210, 150)); break;
                        case "ability": t.Foreground = new SolidColorBrush(Color.FromRgb(235, 195, 95)); break;
                        case "description": t.Foreground = R("Dim"); t.FontStyle = FontStyles.Italic; t.Margin = new Thickness(0, 8, 0, 8); break;
                        case "weight": t.Foreground = Brushes.BurlyWood; break;
                        case "value": t.Foreground = Brushes.Gold; break;
                    }
                    card.Children.Add(t);
                }
                preview.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(16, 18, 22)), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4), Padding = new Thickness(12), Child = card });
                preview.Children.Add(Dim("Roughly: the game draws it with its own fonts, and adds what depends on the player (skill needed, ammo loaded)."));
            }

            void Fill()
            {
                body.Children.Clear();
                pending.Clear();
                RefreshPreview();
                if (item == null) { body.Children.Add(Dim("Pick an item on the left. To make a new one, pick the game item it should be like (a bat: the Steel Crowbar; a flamer: a machine gun; goggles: the Nightvision Goggles), then New item like this.", 13)); return; }

                // Header: icon, name, what it is; the path and code in the tooltip.
                var head = new DockPanel();
                var iconBorder = new Border { Background = R("Surface"), CornerRadius = new CornerRadius(4), Padding = new Thickness(4), Margin = new Thickness(0, 0, 12, 0), Child = BigIcon(58) };
                DockPanel.SetDock(iconBorder, Dock.Left);
                head.Children.Add(iconBorder);
                head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
                {
                    new TextBlock { Text = item.Name, FontSize = 18, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = (mine() ? "Your item · " : "A game item (look, or press New item like this) · ") + ItemWords.Kind(item), Foreground = R("Dim"), TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = info.Path, Foreground = R("Dim"), FontSize = 10.5,
                        ToolTip = $"File: data\\Rules\\Items\\{info.Path}.item\nCode: {item.Code} (what \"has item\" and \"take item\" match)" },
                } });
                body.Children.Add(head);

                body.Children.Add(Section("NAME AND LOOK"));
                var name = Field("ItemName", item.Name, v => { if (v.Length == 0) return "An item needs a name."; item.Name = v; return null; }, 320);
                var description = new TextBox { Text = item.Description ?? "", IsEnabled = mine(), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 76, VerticalContentAlignment = VerticalAlignment.Top,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 6) };
                AutomationProperties.SetAutomationId(description, "ItemDescription");
                bool CommitDescription() { if (description.Text != (item.Description ?? "")) { item.Description = description.Text; Changed(); } return true; }
                description.LostFocus += (s, e) => CommitDescription();
                pending.Add(CommitDescription);
                var pickIcon = new Button { Content = "Icon from a picture…", Padding = new Thickness(8, 1, 8, 1), IsEnabled = mine(),
                    ToolTip = "A PNG: fitted into 33×33 (the game's icon size); draw it about 32×32 with a transparent background" };
                AutomationProperties.SetAutomationId(pickIcon, "ItemIcon");
                pickIcon.Click += (s, e) =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
                    if (dialog.ShowDialog(_open) != true) return;
                    try { item.Icon = CampaignItems.SaveIcon(campaignFolder, id, dialog.FileName); Changed(); Fill(); Status("Icon made; Save to keep it with the item.", true); }
                    catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException) { Status("No icon: " + ex.Message, true); }
                };
                body.Children.Add(new Border { Style = S("Card"), Child = new StackPanel { Children =
                {
                    Row("Name", null, name),
                    new TextBlock { Text = "Description", Margin = new Thickness(0, 6, 0, 0) }, description,
                    Row("Icon", $"{item.Icon}: data\\icons\\<sheet>.xnb, picture <number>, or one of the game's named icons", pickIcon),
                } } });

                body.Children.Add(Section("NUMBERS"));
                body.Children.Add(new Border { Style = S("Card"), Child = Pairs(
                    ("Level", "The game derives the weapon skill a weapon asks for from it", Field("ItemLevel", item.Level.ToString(Inv), v => Whole(v, 0, 100, n => item.Level = n))),
                    ("Value", "Before the merchant's markup", Field("ItemValue", item.Value.HasValue ? D(item.Value.Value) : "", v => v.Length == 0 ? null : Num(v, 0, 1e7, n => item.Value = n))),
                    ("Weight", "As the inventory adds it up (a pistol 1–2, a sledgehammer 30)", Field("ItemWeight", D(item.Weight), v => Num(v, 0, 1000, n => item.Weight = n))),
                    ("Stack size", "1: doesn't stack", Field("ItemStack", item.StackSize.ToString(Inv), v => Whole(v, 1, 100000, n => item.StackSize = n)))) });

                if (item.IsWeapon)
                {
                    var melee = ItemWords.IsMelee(item);
                    body.Children.Add(Section("WEAPON"));
                    var weapon = new StackPanel();
                    weapon.Children.Add(Dim($"{ItemWords.WeaponKind(item)}: copied from the item it is like (characters wield it the same way)."));
                    var cells = new List<(string, string, FrameworkElement)>
                    {
                        ("Action points", null, Field("ItemAP", item.ActionPoints.ToString(Inv), v => Whole(v, 1, 100, n => item.ActionPoints = n))),
                        ("Strength needed", null, Field("ItemStrength", item.Strength.ToString(Inv), v => Whole(v, 0, 30, n => item.Strength = n))),
                        ("Critical chance %", null, Field("ItemCrit", Pc(item.CritChance), v => Num(v, 0, 100, n => item.CritChance = n / 100))),
                        ("Critical damage %", "The game's weapons: 50 to 150", Field("ItemCritDamage", Pc(item.CritDamage), v => Num(v, 0, 1000, n => item.CritDamage = n / 100))),
                        ("Precision %", null, Field("ItemPrecision", Pc(item.Precision), v => Num(v, -100, 100, n => item.Precision = n / 100))),
                        ("Impact speed", null, Choice("ItemImpact", ItemDefinition.ImpactSpeeds(game), item.ImpactSpeed, v => item.ImpactSpeed = v, 110)),
                    };
                    if (!melee || showAll)
                        cells.AddRange(new (string, string, FrameworkElement)[]
                        {
                            ("Range (tiles)", "0 for melee", Field("ItemRange", D(item.Range), v => Num(v, 0, 100, n => item.Range = n))),
                            ("Optimal range", null, Field("ItemOptimalRange", D(item.OptimalRange), v => Num(v, 0, 100, n => item.OptimalRange = n))),
                            ("Extra burst shots", null, Field("ItemBurst", item.BurstShots.ToString(Inv), v => Whole(v, 0, 100, n => item.BurstShots = n))),
                            ("Burst precision %", null, Field("ItemBurstPrecision", Pc(item.BurstPrecision), v => Num(v, -100, 100, n => item.BurstPrecision = n / 100))),
                            ("Magazine", null, Field("ItemMagazine", item.Magazine.ToString(Inv), v => Whole(v, 0, 1000, n => item.Magazine = n))),
                            ("Energy per shot", "For energy weapons (cells)", Field("ItemEnergy", D(item.EnergyPerShot), v => Num(v, 0, 10000, n => item.EnergyPerShot = n))),
                            ("Spread angle", "The cone pellets or bursts spread over, in degrees (shotguns 45–60); empty: none",
                                Field("ItemSpread", item.SpreadAngle?.ToString(Inv) ?? "", v => v.Length == 0 ? Set(() => item.SpreadAngle = null) : Whole(v, 1, 180, n => item.SpreadAngle = n))),
                        });
                    weapon.Children.Add(Pairs(cells.ToArray()));
                    if (!melee || showAll)
                    {
                        var attacks = new[] { "(none)" }.Concat(ItemDefinition.WeaponAttacks(game).Select(ItemWords.Attack)).ToList();
                        weapon.Children.Add(Row("Fires", "The weapon's special firing behaviour, from the game's table (shotguns' pellets, machine guns' bursts, the incendiary traps' blob...)",
                            Choice("ItemAttack", attacks, ItemWords.Attack(item.SpecialAttack), v => item.SpecialAttack = ItemWords.AttackOfChoice(v), 320)));
                    }
                    if (melee)
                    {
                        var all = new CheckBox { Content = "Show the ranged numbers too (range, bursts, magazine, firing)", IsChecked = showAll, Margin = new Thickness(0, 6, 0, 0), Foreground = R("Dim") };
                        AutomationProperties.SetAutomationId(all, "ShowAllNumbers");
                        all.Checked += (s, e) => { showAll = true; Fill(); };
                        all.Unchecked += (s, e) => { showAll = false; Fill(); };
                        weapon.Children.Add(all);
                    }
                    body.Children.Add(new Border { Style = S("Card"), Child = weapon });

                    body.Children.Add(Section("DAMAGE"));
                    var damage = new StackPanel();
                    var ranges = item.Damage;
                    foreach (var (d, k) in ranges.Select((d, k) => (d, k)))
                    {
                        var min = Field($"DamageMin{k}", d.Min.ToString(Inv), v => Whole(v, 0, 10000, n => { d.Min = n; item.Damage = ranges; }), 60);
                        var max = Field($"DamageMax{k}", d.Max.ToString(Inv), v => Whole(v, 0, 10000, n => { d.Max = n; item.Damage = ranges; }), 60);
                        var type = Choice($"DamageType{k}", ItemDefinition.DamageTypes(game), d.Type, v => { d.Type = v; item.Damage = ranges; }, 110);
                        var remove = new Button { Content = "Remove", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = mine() && ranges.Count > 1 };
                        remove.Click += (s, e) => { ranges.Remove(d); item.Damage = ranges; Changed(); Fill(); };
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
                        line.Children.Add(new TextBlock { Text = k == 0 ? "Damage" : "and", Width = 70, VerticalAlignment = VerticalAlignment.Center });
                        foreach (var c in new FrameworkElement[] { min, new TextBlock { Text = " – ", VerticalAlignment = VerticalAlignment.Center }, max, new TextBlock { Width = 10 }, type, remove }) line.Children.Add(c);
                        damage.Children.Add(line);
                    }
                    if (mine())
                    {
                        var add = new Button { Content = "Add a damage type", Padding = new Thickness(8, 1, 8, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                        add.Click += (s, e) => { ranges.Add(new ItemDamage { Min = 1, Max = 5, Type = "Heat" }); item.Damage = ranges; Changed(); Fill(); };
                        damage.Children.Add(add);
                    }
                    body.Children.Add(new Border { Style = S("Card"), Child = damage });

                    body.Children.Add(Section("ON HIT"));
                    var onHit = new StackPanel();
                    var effects = item.OnHit;
                    var known = ItemCatalog.HitEffects(game);
                    if (effects.Count == 0) onHit.Children.Add(Dim("No on-hit effects."));
                    foreach (var (h, k) in effects.Select((h, k) => (h, k)))
                    {
                        var chance = Field($"HitChance{k}", Pc(h.Chance), v => Num(v, 0, 100, n => { h.Chance = n / 100; item.OnHit = effects; }), 60);
                        var power = Field($"HitPower{k}", h.Power.ToString(Inv), v => Whole(v, 0, 100, n => { h.Power = n; item.OnHit = effects; }), 40);
                        var remove = new Button { Content = "Remove", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = mine() };
                        remove.Click += (s, e) => { effects.Remove(h); item.OnHit = effects; Changed(); Fill(); };
                        var tip = known.TryGetValue(h.Name, out var on) ? "On the game's " + string.Join(", ", on.Take(4)) : null;
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1), ToolTip = tip };
                        foreach (var c in new FrameworkElement[] { new TextBlock { Text = h.Name, Width = 170, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = "chance % ", Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center }, chance,
                            new TextBlock { Text = "   power ", Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center }, power, remove }) line.Children.Add(c);
                        onHit.Children.Add(line);
                    }
                    if (mine())
                    {
                        var pick = new ComboBox { Width = 220, IsEditable = true, ItemsSource = known.Keys.ToList(), ToolTip = "The on-hit effects the game's weapons use" };
                        AutomationProperties.SetAutomationId(pick, "HitEffect");
                        var add = new Button { Content = "Add", Padding = new Thickness(12, 1, 12, 1), Margin = new Thickness(6, 0, 0, 0) };
                        add.Click += (s, e) =>
                        {
                            var n = known.Keys.FirstOrDefault(x => string.Equals(x, pick.Text.Trim(), StringComparison.OrdinalIgnoreCase));
                            if (n == null) { Status("Pick an effect from the list.", true); return; }
                            effects.Add(new ItemHitEffect { Name = n, Chance = 0.1 }); item.OnHit = effects; Changed(); Fill();
                        };
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                        line.Children.Add(pick); line.Children.Add(add);
                        onHit.Children.Add(line);
                    }
                    body.Children.Add(new Border { Style = S("Card"), Child = onHit });
                }

                if (item.IsArmor)
                {
                    body.Children.Add(Section("ARMOR"));
                    var armor = new StackPanel();
                    armor.Children.Add(Pairs(
                        ("Armor penalty %", "Lowers dodge, evasion, stealth and movement for those without the strength", Field("ArmorPenalty", Pc(item.ArmorPenalty), v => Num(v, 0, 100, n => item.ArmorPenalty = n / 100))),
                        ("Strength needed", null, Field("ArmorStrength", item.ArmorStrength.ToString(Inv), v => Whole(v, 0, 30, n => item.ArmorStrength = n)))));
                    var resist = item.Resistances;
                    armor.Children.Add(new TextBlock { Text = "Resistances", Margin = new Thickness(0, 8, 0, 2) });
                    if (resist.Count == 0) armor.Children.Add(Dim("None."));
                    foreach (var (r, k) in resist.Select((r, k) => (r, k)))
                    {
                        var type = Choice($"ResistType{k}", ItemDefinition.DamageTypes(game), r.Type, v =>
                        {
                            var old = r.Type; r.Type = v;
                            try { item.Resistances = resist; } catch (ArgumentException) { r.Type = old; throw; }
                        }, 110);
                        var threshold = Field($"ResistThreshold{k}", r.Threshold.ToString(Inv), v => Whole(v, 0, 1000, n => { r.Threshold = n; item.Resistances = resist; }), 50);
                        var percent = Field($"ResistPercent{k}", Pc(r.Percent), v => Num(v, 0, 100, n => { r.Percent = n / 100; item.Resistances = resist; }), 50);
                        var remove = new Button { Content = "Remove", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = mine() };
                        remove.Click += (s, e) => { resist.Remove(r); item.Resistances = resist; Changed(); Fill(); };
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1),
                            ToolTip = "The threshold is taken off each hit, then the percent of the rest" };
                        foreach (var c in new FrameworkElement[] { type, new TextBlock { Text = "  threshold ", Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center }, threshold,
                            new TextBlock { Text = "  % ", Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center }, percent, remove }) line.Children.Add(c);
                        armor.Children.Add(line);
                    }
                    if (mine())
                    {
                        var add = new Button { Content = "Add a resistance", Padding = new Thickness(8, 1, 8, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                        add.Click += (s, e) =>
                        {
                            var free = ItemDefinition.DamageTypes(game).FirstOrDefault(t => !resist.Any(r => r.Type == t));
                            if (free == null) return;
                            resist.Add(new ItemResistance { Type = free, Threshold = 0, Percent = 0.1 }); item.Resistances = resist; Changed(); Fill();
                        };
                        armor.Children.Add(add);
                    }
                    body.Children.Add(new Border { Style = S("Card"), Child = armor });
                }

                if (item.IsEquippable)
                {
                    body.Children.Add(Section("WHEN EQUIPPED"));
                    var effectsPanel = new StackPanel();
                    var list = item.Effects;
                    if (list.Count == 0) effectsPanel.Children.Add(Dim("No effects."));
                    var logic = new DialogLogic(game);
                    foreach (var (fx, k) in list.Select((fx, k) => (fx, k)))
                    {
                        var card = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
                        var remove = new Button { Content = "Remove", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = mine() };
                        AutomationProperties.SetName(remove, $"Remove effect {k}");
                        remove.Click += (s, e) => { item.RemoveEffect(fx.Effect); Changed(); Fill(); };
                        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                        title.Inlines.Add(new System.Windows.Documents.Run(fx.Words) { Foreground = new SolidColorBrush(Color.FromRgb(150, 210, 150)) });
                        title.Inlines.Add(new System.Windows.Documents.Run("   " + ItemWords.EffectTitle(fx.Kind.Tag)) { Foreground = R("Dim"), FontSize = 11 });
                        var head2 = new DockPanel();
                        DockPanel.SetDock(remove, Dock.Right);
                        head2.Children.Add(remove); head2.Children.Add(title);
                        card.Children.Add(head2);
                        var cells = new List<(string, string, FrameworkElement)>();
                        foreach (var p in fx.Kind.Parameters.Where(p => p.Editable))
                        {
                            var param = p;
                            var t = Nullable.GetUnderlyingType(p.Type) ?? p.Type;
                            bool skill = p.Name.IndexOf("skill", StringComparison.OrdinalIgnoreCase) >= 0 || p.Key.EndsWith(":SN");
                            bool attribute = p.Name.IndexOf("baseAbility", StringComparison.OrdinalIgnoreCase) >= 0 || p.Key.EndsWith(":BAN");
                            FrameworkElement input;
                            if (t.IsEnum || t == typeof(bool) || skill || attribute)
                            {
                                var options = t.IsEnum ? Enum.GetNames(t) : t == typeof(bool) ? new[] { "True", "False" } : skill ? logic.Skills : logic.Attributes;
                                input = Choice($"Effect{k}_{p.Name}", options, fx.Values[p.Name], v => { StaticEffects.Set(fx.Kind, fx.Effect, param.Name, v); _open.Dispatcher.BeginInvoke(new Action(Fill)); }, 150);
                            }
                            else
                                input = Field($"Effect{k}_{p.Name}", fx.Values[p.Name], v =>
                                {
                                    StaticEffects.Set(fx.Kind, fx.Effect, param.Name, v);
                                    _open.Dispatcher.BeginInvoke(new Action(Fill));   // the effect's words change with its numbers
                                    return null;
                                }, 80);
                            cells.Add((ItemWords.Parameter(p), p.Key, input));
                        }
                        if (cells.Count > 0) card.Children.Add(Pairs(cells.ToArray()));
                        effectsPanel.Children.Add(card);
                    }
                    if (mine())
                    {
                        var kinds = StaticEffects.Kinds(game).Values.Where(k => k.Uses > 0)
                            .OrderBy(k => ItemWords.EffectTitle(k.Tag) == k.Tag ? 1 : 0).ThenBy(k => ItemWords.EffectTitle(k.Tag)).ToList();
                        var pick = new ComboBox { Width = 440, ItemsSource = kinds.Select(ItemWords.EffectChoice).ToList(), IsEditable = true,
                            ToolTip = "Kinds of effect the game's items use, with one of their tooltip lines; set the numbers after adding" };
                        AutomationProperties.SetAutomationId(pick, "EffectKind");
                        var add = new Button { Content = "Add effect", Padding = new Thickness(12, 1, 12, 1), Margin = new Thickness(6, 0, 0, 0) };
                        add.Click += (s, e) =>
                        {
                            try { item.AddEffect(StaticEffects.Make(game, ItemWords.TagOfChoice(pick.Text), null)); Changed(); Fill(); Status("Effect added: set its numbers, then Save.", true); }
                            catch (ArgumentException ex) { Status(ex.Message, true); }
                        };
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                        line.Children.Add(pick); line.Children.Add(add);
                        effectsPanel.Children.Add(line);
                        effectsPanel.Children.Add(Dim("A new effect starts as a copy of one the game's items have; its words update as you change its numbers. Skill and attribute names are the game's (Guns, Perception...)."));
                    }
                    body.Children.Add(new Border { Style = S("Card"), Child = effectsPanel });

                    body.Children.Add(Section("ABILITIES"));
                    var abilities = new StackPanel();
                    var knownAbilities = ItemAbilities.All(game);
                    var granted = item.Abilities;
                    if (granted.Count == 0) abilities.Children.Add(Dim("No abilities."));
                    foreach (var a in granted)
                    {
                        var abilityName = a;
                        var remove = new Button { Content = "Remove", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = mine() };
                        AutomationProperties.SetName(remove, "Remove ability " + abilityName);
                        remove.Click += (s, e) => { item.RemoveAbility(abilityName); Changed(); Fill(); };
                        var known = knownAbilities.TryGetValue(abilityName, out var ab);
                        abilities.Children.Add(Row(known ? ab.ToString() + (ab.GrantedBy.Count == 0 ? "  (no game item grants it: try it in the game)" : "") : abilityName + " (unknown to the game)", null, remove));
                    }
                    if (mine())
                    {
                        var names = knownAbilities.Values.OrderBy(x => x.GrantedBy.Count == 0).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Name).ToList();
                        var pick = new ComboBox { Width = 300, IsEditable = true, ItemsSource = names, ToolTip = "Special attacks and uses: those the game's items grant first, then creatures' (try those in the game)" };
                        AutomationProperties.SetAutomationId(pick, "AbilityName");
                        var add = new Button { Content = "Add ability", Padding = new Thickness(12, 1, 12, 1), Margin = new Thickness(6, 0, 0, 0) };
                        add.Click += (s, e) =>
                        {
                            try { item.AddAbility(pick.Text.Trim()); Changed(); Fill(); }
                            catch (ArgumentException ex) { Status(ex.Message, true); }
                        };
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                        line.Children.Add(pick); line.Children.Add(add);
                        abilities.Children.Add(line);
                        abilities.Children.Add(Dim("What the player can use while it is equipped: a weapon's special attacks (Chainsaw, cleave), a device's use. Creatures' abilities (the robots' Flamethrower) may not work for the player: try them in the game."));
                    }
                    body.Children.Add(new Border { Style = S("Card"), Child = abilities });
                }

                // ----- Using it -----
                body.Children.Add(Section("WHEN USED"));
                var usePanel = new StackPanel();
                var use = item.Use;
                void Apply(ItemUse u) { item.Use = u; Changed(); }
                if (use == null)
                {
                    usePanel.Children.Add(Dim(item.Capabilities.Count > 0 ? $"Its own uses: {string.Join(", ", item.Capabilities)} (the game's; a use you give it replaces them)." : "It has no use."));
                    if (mine())
                    {
                        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                        foreach (var (label, kind) in new[] { ("Make it run game jobs", (string)null), ("Give it a buff", CampaignScripts.Buff), ("Make it a vehicle key", CampaignScripts.Mount) })
                        {
                            var b = new Button { Content = label, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 8, 0) };
                            AutomationProperties.SetAutomationId(b, kind == null ? "AddJobsUse" : kind == CampaignScripts.Buff ? "AddBuffUse" : "AddMountUse");
                            b.Click += (s, e) =>
                            {
                                if (kind == null) { Apply(new ItemUse { Title = "Using", Milliseconds = 1000 }); Fill(); return; }
                                var code = id.Replace("-", "_");
                                var u = new ItemUse { Title = kind == CampaignScripts.Buff ? "Using" : "Riding", Script = kind, Milliseconds = 1000,
                                    ActionPoints = kind == CampaignScripts.Buff ? 10 : 0, Consumed = kind == CampaignScripts.Buff };
                                u.Parameters[CampaignScripts.Code] = code;
                                u.Parameters[CampaignScripts.Name] = item.Name;
                                u.Parameters[CampaignScripts.Icon] = item.Icon ?? "";
                                u.Parameters[CampaignScripts.Description] = "";
                                if (kind == CampaignScripts.Buff) { u.Parameters[CampaignScripts.Minutes] = 10; u.Parameters[CampaignScripts.Toggle] = false; }
                                else { u.Parameters[CampaignScripts.Look] = ""; u.Parameters[CampaignScripts.Fuel] = ""; u.Parameters[CampaignScripts.MinutesPerFuel] = 0; }
                                Apply(u); Fill();
                            };
                            line.Children.Add(b);
                        }
                        usePanel.Children.Add(line);
                    }
                }
                else
                {
                    usePanel.Children.Add(Pairs(
                        ("Shown as", "The action's name while using it (\"Untwining\")", Field("UseTitle", use.Title ?? "", v => { use.Title = v; Apply(use); return null; }, 160)),
                        ("Action points", null, Field("UseAP", use.ActionPoints.ToString(Inv), v => Whole(v, 0, 100, n => { use.ActionPoints = n; Apply(use); }))),
                        ("Seconds", "How long using it takes", Field("UseSeconds", (use.Milliseconds / 1000.0).ToString("0.#", Inv), v => Num(v, 0, 600, n => { use.Milliseconds = (int)Math.Round(n * 1000); Apply(use); }))),
                        ("Used up", "The item is gone after using it", Choice("UseConsumed", new[] { "No", "Yes" }, use.Consumed ? "Yes" : "No", v => { use.Consumed = v == "Yes"; Apply(use); }, 80))));
                    usePanel.Children.Add(Row("Description", null, Field("UseDescription", use.Description ?? "", v => { use.Description = v; Apply(use); return null; }, 420)));
                    if (use.Script == CampaignScripts.Buff || use.Script == CampaignScripts.Mount)
                    {
                        bool mount = use.Script == CampaignScripts.Mount;
                        string P(string key) => use.Parameters.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, Inv) : "";
                        usePanel.Children.Add(new TextBlock { Text = mount ? "Mounts a vehicle (the campaign plugin): a new look, a riding buff, fuel; using it again gets off" : "Gives a buff (the campaign plugin)",
                            Foreground = R("Dim"), Margin = new Thickness(0, 8, 0, 2) });
                        var cells = new List<(string, string, FrameworkElement)>
                        {
                            ("Buff name", "Shown on the status bar", Field("UseBuffName", P(CampaignScripts.Name), v => { if (v.Length == 0) return "A name, please."; use.Parameters[CampaignScripts.Name] = v; Apply(use); return null; }, 160)),
                            ("Code", "Using another item with the same code replaces (or, for vehicles, ends) it", Field("UseCode", P(CampaignScripts.Code), v =>
                                { if (!CampaignAssets.IsValidId(v)) return "Letters, digits, _ and - only."; use.Parameters[CampaignScripts.Code] = v; Apply(use); return null; }, 120)),
                        };
                        if (!mount)
                        {
                            cells.Add(("Minutes", "0: until it's used again or removed", Field("UseMinutes", P(CampaignScripts.Minutes), v => Whole(v, 0, 100000, n => { use.Parameters[CampaignScripts.Minutes] = n; Apply(use); }))));
                            cells.Add(("Using it again", null, Choice("UseToggle", new[] { "renews it", "switches it off" }, (use.Parameters.TryGetValue(CampaignScripts.Toggle, out var t) && t is bool tb && tb) ? "switches it off" : "renews it",
                                v => { use.Parameters[CampaignScripts.Toggle] = v == "switches it off"; Apply(use); }, 140)));
                        }
                        else
                        {
                            var bodies = new[] { "(keep the rider's look)" }.Concat(new Characters(game).Models()).ToList();
                            cells.Add(("Look while riding", "A body of the game's (the jet ski rider: v_xpbl_aegispatroller_ags; the Dreadnought: power_suit)",
                                Choice("UseLook", bodies, P(CampaignScripts.Look).Length == 0 ? bodies[0] : P(CampaignScripts.Look), v => { use.Parameters[CampaignScripts.Look] = v == bodies[0] ? "" : v; Apply(use); }, 220)));
                            cells.Add(("Fuel (item)", "An item's name, path or code; empty: no fuel", Field("UseFuel", P(CampaignScripts.Fuel), v =>
                            {
                                if (v.Length == 0) { use.Parameters[CampaignScripts.Fuel] = ""; Apply(use); return null; }
                                var fuel = catalog.Resolve(v) ?? catalog.All().FirstOrDefault(i => string.Equals(i.Name, v, StringComparison.OrdinalIgnoreCase));
                                if (fuel == null) return $"No item '{v}'.";
                                use.Parameters[CampaignScripts.Fuel] = fuel.Code; Apply(use); return null;
                            }, 160)));
                            cells.Add(("Minutes per fuel", "How long one fuel item lasts", Field("UseFuelMinutes", P(CampaignScripts.MinutesPerFuel), v => Whole(v, 0, 100000, n => { use.Parameters[CampaignScripts.MinutesPerFuel] = n; Apply(use); }))));
                        }
                        usePanel.Children.Add(Pairs(cells.ToArray()));
                        // Its effects: the buff's (or while riding).
                        var effectList = use.Parameters.Where(kv => kv.Key.StartsWith(CampaignScripts.EffectPrefix, StringComparison.Ordinal) && kv.Value != null)
                            .OrderBy(kv => int.TryParse(kv.Key.Substring(CampaignScripts.EffectPrefix.Length), out var n) ? n : 0).Select(kv => kv.Value).ToList();
                        void SetEffects(List<object> fx)
                        {
                            foreach (var k in use.Parameters.Keys.Where(k => k.StartsWith(CampaignScripts.EffectPrefix, StringComparison.Ordinal)).ToList()) use.Parameters.Remove(k);
                            for (int i = 0; i < fx.Count; i++) use.Parameters[CampaignScripts.EffectPrefix + i] = fx[i];
                            Apply(use);
                        }
                        usePanel.Children.Add(new TextBlock { Text = mount ? "While riding" : "Effects", Margin = new Thickness(0, 8, 0, 2) });
                        if (effectList.Count == 0) usePanel.Children.Add(Dim("None."));
                        foreach (var (fx, k) in effectList.Select((fx, k) => (fx, k)))
                        {
                            var described = StaticEffects.Describe(game, fx);
                            var remove = new Button { Content = "Remove", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = mine() };
                            AutomationProperties.SetName(remove, $"Remove use effect {k}");
                            remove.Click += (s, e) => { var copy = effectList.ToList(); copy.RemoveAt(k); SetEffects(copy); Fill(); };
                            var cellsFx = new List<(string, string, FrameworkElement)>();
                            foreach (var p in described.Kind.Parameters.Where(p => p.Editable))
                            {
                                var param = p;
                                var tt = Nullable.GetUnderlyingType(p.Type) ?? p.Type;
                                bool skill = p.Name.IndexOf("skill", StringComparison.OrdinalIgnoreCase) >= 0 || p.Key.EndsWith(":SN");
                                bool attribute = p.Name.IndexOf("baseAbility", StringComparison.OrdinalIgnoreCase) >= 0 || p.Key.EndsWith(":BAN");
                                var logic = new DialogLogic(game);
                                FrameworkElement input = tt.IsEnum || tt == typeof(bool) || skill || attribute
                                    ? (FrameworkElement)Choice($"UseEffect{k}_{p.Name}", tt.IsEnum ? Enum.GetNames(tt) : tt == typeof(bool) ? new[] { "True", "False" } : skill ? logic.Skills : logic.Attributes,
                                        described.Values[p.Name], v => { StaticEffects.Set(described.Kind, fx, param.Name, v); SetEffects(effectList); _open.Dispatcher.BeginInvoke(new Action(Fill)); }, 150)
                                    : Field($"UseEffect{k}_{p.Name}", described.Values[p.Name], v => { StaticEffects.Set(described.Kind, fx, param.Name, v); SetEffects(effectList); _open.Dispatcher.BeginInvoke(new Action(Fill)); return null; }, 80);
                                cellsFx.Add((ItemWords.Parameter(p), p.Key, input));
                            }
                            var head3 = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                            DockPanel.SetDock(remove, Dock.Right);
                            head3.Children.Add(remove);
                            head3.Children.Add(new TextBlock { Text = described.Words, Foreground = new SolidColorBrush(Color.FromRgb(150, 210, 150)), VerticalAlignment = VerticalAlignment.Center });
                            usePanel.Children.Add(head3);
                            if (cellsFx.Count > 0) usePanel.Children.Add(Pairs(cellsFx.ToArray()));
                        }
                        if (mine())
                        {
                            var kinds = StaticEffects.Kinds(game).Values.Where(k => k.Uses > 0).OrderBy(k => ItemWords.EffectTitle(k.Tag) == k.Tag ? 1 : 0).ThenBy(k => ItemWords.EffectTitle(k.Tag)).ToList();
                            var pick = new ComboBox { Width = 440, ItemsSource = kinds.Select(ItemWords.EffectChoice).ToList(), IsEditable = true };
                            AutomationProperties.SetAutomationId(pick, "UseEffectKind");
                            var add = new Button { Content = "Add effect", Padding = new Thickness(12, 1, 12, 1), Margin = new Thickness(6, 0, 0, 0) };
                            add.Click += (s, e) =>
                            {
                                try { var copy = effectList.ToList(); copy.Add(StaticEffects.Make(game, ItemWords.TagOfChoice(pick.Text), null)); SetEffects(copy); Fill(); }
                                catch (ArgumentException ex) { Status(ex.Message, true); }
                            };
                            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                            line.Children.Add(pick); line.Children.Add(add);
                            usePanel.Children.Add(line);
                        }
                    }
                    else if (use.Script != null)
                        usePanel.Children.Add(Dim($"Runs the game's script {use.Script}" + (use.Parameters.Count > 0 ? " (" + string.Join(", ", use.Parameters.Select(p => $"{p.Key} {p.Value}")) + ")" : "")));
                    else
                    {
                        // The game's jobs, run in order.
                        var logic = new TriggerLogic(game);
                        usePanel.Children.Add(new TextBlock { Text = "Runs, in order", Margin = new Thickness(0, 8, 0, 2) });
                        if (use.Jobs.Count == 0) usePanel.Children.Add(Dim("Nothing yet: add a job below."));
                        foreach (var (job, k) in use.Jobs.Select((j, k) => (j, k)).ToList())
                        {
                            var remove = new Button { Content = "Remove", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = mine() };
                            AutomationProperties.SetName(remove, $"Remove job {k}");
                            remove.Click += (s, e) => { use.Jobs.RemoveAt(k); Apply(use); Fill(); };
                            usePanel.Children.Add(Row($"{k + 1}. {logic.Describe(job)}", null, remove));
                        }
                        if (mine())
                        {
                            var kinds = new[] { "Set a variable to yes", "Set a variable to a number", "Give an item", "Travel to a zone", "Start a quest", "Complete a quest", "Fail a quest", "Start a dialog", "Heal" };
                            var kindBox = new ComboBox { Width = 190, ItemsSource = kinds, SelectedIndex = 0 };
                            var first = new TextBox { Width = 200 };
                            var second = new TextBox { Width = 90 };
                            AutomationProperties.SetAutomationId(kindBox, "JobKind");
                            AutomationProperties.SetAutomationId(first, "JobFirst");
                            AutomationProperties.SetAutomationId(second, "JobSecond");
                            void Hints()
                            {
                                var k = kindBox.SelectedIndex;
                                first.ToolTip = k <= 1 ? "The variable (context.my_var)" : k == 2 ? "The item: its name, path or code" : k == 3 ? "The zone (ctool zones lists them)" : k == 7 ? "The dialog (its path under Dialogs)" : k == 8 ? "Health to restore" : "The quest's name";
                                second.ToolTip = k == 1 ? "The number" : k == 2 ? "How many" : k == 3 ? "The waypoint (Start)" : "(not used)";
                                second.IsEnabled = k == 1 || k == 2 || k == 3;
                            }
                            kindBox.SelectionChanged += (s, e) => Hints();
                            Hints();
                            var add = new Button { Content = "Add job", Padding = new Thickness(12, 1, 12, 1), Margin = new Thickness(6, 0, 0, 0) };
                            AutomationProperties.SetAutomationId(add, "AddJob");
                            add.Click += (s, e) =>
                            {
                                var a = first.Text.Trim(); var b = second.Text.Trim();
                                if (a.Length == 0) { Status("Fill in the first box (its tooltip says what goes there).", true); return; }
                                string Var(string v) => v.StartsWith("context.", StringComparison.Ordinal) ? v : "context." + v;
                                object job;
                                switch (kindBox.SelectedIndex)
                                {
                                    case 0: job = logic.SetVariable(Var(a), true); break;
                                    case 1:
                                        if (!int.TryParse(b, out var number)) { Status("A whole number in the second box.", true); return; }
                                        job = logic.SetVariable(Var(a), number); break;
                                    case 2:
                                        var given = catalog.Resolve(a) ?? catalog.All().FirstOrDefault(i => string.Equals(i.Name, a, StringComparison.OrdinalIgnoreCase));
                                        if (given == null) { Status($"No item '{a}'.", true); return; }
                                        job = logic.GiveItem(given.Path, int.TryParse(b, out var count) && count > 0 ? count : 1); break;
                                    case 3: job = logic.TravelTo(a, b.Length > 0 ? b : "Start"); break;
                                    case 4: job = logic.StartQuest(a); break;
                                    case 5: job = logic.CompleteQuest(a); break;
                                    case 6: job = logic.FailQuest(a); break;
                                    case 7: job = logic.StartDialog(a, null, item.Name); break;
                                    default:
                                        if (!int.TryParse(a, out var health) || health <= 0) { Status("Health to restore: a whole number above 0.", true); return; }
                                        job = logic.Heal(health); break;
                                }
                                use.Jobs.Add(job); Apply(use); Fill();
                            };
                            var addLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                            foreach (var c in new FrameworkElement[] { kindBox, new TextBlock { Width = 6 }, first, new TextBlock { Width = 6 }, second, add }) addLine.Children.Add(c);
                            usePanel.Children.Add(addLine);
                            usePanel.Children.Add(Dim("Hover the boxes for what goes in them. Quests are the campaign's (Quests window) or the game's; zones and dialogs by name."));
                        }
                    }
                    if (mine())
                    {
                        var remove = new Button { Content = "Remove the use", Padding = new Thickness(8, 1, 8, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
                        remove.Click += (s, e) => { Apply(null); Fill(); };
                        usePanel.Children.Add(remove);
                    }
                    usePanel.Children.Add(Dim("Buffs and vehicles need the campaign plugin in the game (players install it with the campaign)."));
                }
                body.Children.Add(new Border { Style = S("Card"), Child = usePanel });

                body.Children.Add(new Border { Style = S("Card"), Margin = new Thickness(0, 16, 0, 0), Child = Dim(
                    "Use it: sell it in a store, put it in an NPC's gear or a container, or give it from a dialog or trigger; it is in every item list as ★. The game reads items when they are first used: restart it after saving.") });
            }
            string Set(Action act) { act(); return null; }

            bool Save()
            {
                if (item == null || !mine()) return true;
                if (!pending.ToList().All(commit => commit())) return false;
                try
                {
                    CampaignItems.Save(game, campaignFolder, id, item);
                    dirty = false; save.IsEnabled = false;
                    Status($"Saved {item.Name}.");
                    saved?.Invoke();
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    Status("Not saved: " + ex.Message, true);
                    return false;
                }
            }
            bool Leave()
            {
                if (!dirty || !mine()) return true;
                var r = MessageBox.Show(_open, $"Save item {item.Name}?", "Unsaved item", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.No)
                {
                    // Forget the edits: the registered copy is the saved one.
                    if (File.Exists(CampaignItems.File(campaignFolder, id))) Items.UseCampaigns(game, Items.Campaigns);
                    dirty = false;
                    return true;
                }
                return r == MessageBoxResult.Yes && Save();
            }
            void OpenItem(ItemInfo i)
            {
                info = i; item = null; id = null;
                if (i != null)
                {
                    try
                    {
                        item = ItemDefinition.Open(game, Items.DefinitionFile(game, i.Path));
                        if (i.Campaign != null && string.Equals(i.Campaign, campaignFolder, StringComparison.OrdinalIgnoreCase)) id = System.IO.Path.GetFileName(i.Path);
                    }
                    catch (Exception ex) { Status($"Can't read {i.Path}: {ex.Message}", true); }
                }
                dirty = false; save.IsEnabled = false; delete.IsEnabled = mine(); newButton.IsEnabled = item != null;
                scroll.ScrollToTop();
                Fill();
            }
            bool filling = false;
            list.SelectionChanged += (s, e) =>
            {
                if (filling) return;
                if (!Leave()) { filling = true; FillList(info?.Path); filling = false; return; }
                OpenItem((list.SelectedItem as Row)?.Info);
            };
            filter.TextChanged += (s, e) => { filling = true; FillList(info?.Path); filling = false; };
            mineOnly.Checked += (s, e) => { filling = true; FillList(info?.Path); filling = false; };
            mineOnly.Unchecked += (s, e) => { filling = true; FillList(info?.Path); filling = false; };
            newButton.Click += (s, e) =>
            {
                if (item == null || !Leave()) return;
                var suggested = new string(item.Name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
                var newId = StoreWindow.Ask(owner, "New item", $"An id for the new item like {item.Name} (letters, digits, _ and -; its file and code):", suggested.Length > 0 ? suggested + "_2" : "item");
                if (string.IsNullOrWhiteSpace(newId)) return;
                if (!CampaignAssets.IsValidId(newId)) { Status("Letters, digits, _ and - only.", true); return; }
                if (CampaignItems.Ids(campaignFolder).Contains(newId, StringComparer.OrdinalIgnoreCase)) { Status($"There is already an item {newId}.", true); return; }
                try
                {
                    var made = CampaignItems.Make(game, campaignFolder, newId, info.Path, item.Name + " (new)");
                    CampaignItems.Save(game, campaignFolder, newId, made);
                }
                catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException) { Status("Not made: " + ex.Message, true); return; }
                saved?.Invoke();
                filter.Text = "";
                var path = CampaignItems.LibraryPath(campaign, newId);
                filling = true; FillList(path); filling = false;
                OpenItem(catalog.Find(path));
                Status($"New item {newId}: rename it, give it an icon and numbers, then Save.", true);
            };
            delete.Click += (s, e) =>
            {
                if (!mine()) return;
                if (MessageBox.Show(_open, $"Delete {item.Name} ({info.Path}) and its icon? Stores, NPCs and containers that hold it will show a blank item.", "Delete item",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                CampaignItems.Delete(game, campaignFolder, id);
                dirty = false;
                saved?.Invoke();
                filling = true; FillList(null); filling = false;
                OpenItem(null);
                Status("Deleted.");
            };
            save.Click += (s, e) => Save();

            var root = new DockPanel();
            var bottomBorder = new Border { Background = R("Surface"), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = bottom };
            var leftBorder = new Border { Background = R("Surface"), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(0, 0, 1, 0), Child = left };
            DockPanel.SetDock(bottomBorder, Dock.Bottom); DockPanel.SetDock(leftBorder, Dock.Left); DockPanel.SetDock(previewPanel, Dock.Right);
            root.Children.Add(bottomBorder); root.Children.Add(leftBorder); root.Children.Add(previewPanel); root.Children.Add(scroll);
            _open = new Window
            {
                Title = $"Items — {campaign}", Owner = owner, Width = 1300, Height = 860, MinWidth = 1000, MinHeight = 520, Content = root,
                Style = S("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            _open.KeyDown += (s, e) => { if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) Save(); };
            _open.Closing += (s, e) => { if (!Leave()) e.Cancel = true; };
            _open.Closed += (s, e) => _open = null;
            filling = true; FillList(open); filling = false;
            if (open != null) OpenItem(catalog.Find(open)); else Fill();
            Status($"{CampaignItems.Ids(campaignFolder).Count} items in {campaign}.");
            _open.Show();
        }
    }
}
