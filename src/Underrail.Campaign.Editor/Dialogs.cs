using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Editor
{
    /// <summary>Pick a zone from the game's and the campaign's zones, filtered as you type.</summary>
    internal static class OpenZoneDialog
    {
        public static ZoneEntry Show(Window owner, List<ZoneEntry> catalog)
        {
            var search = new TextBox { Margin = new Thickness(0, 0, 0, 6) };
            var list = new ListBox { ItemsSource = catalog };
            var ok = new Button { Content = "Open", IsDefault = true, Width = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
            var panel = new DockPanel { Margin = new Thickness(10) };
            DockPanel.SetDock(search, Dock.Top);
            DockPanel.SetDock(ok, Dock.Bottom);
            panel.Children.Add(new TextBlock { Text = "Type to filter by zone name or location (e.g. junkyard, cc10, cave). Campaign zones are listed with their campaign.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            DockPanel.SetDock(panel.Children[0], Dock.Top);
            panel.Children.Add(search);
            panel.Children.Add(ok);
            panel.Children.Add(list);
            var window = new Window
            {
                Title = $"Open zone ({catalog.Count})", Owner = owner, Width = 560, Height = 640, Content = panel,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Style = (Style)owner.FindResource("ChromeWindow"),
            };
            search.TextChanged += (s, e) =>
            {
                var q = search.Text.Trim();
                list.ItemsSource = q.Length == 0 ? catalog : catalog.Where(z => z.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || z.Source.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            };
            search.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Down && list.Items.Count > 0) { list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
                if (e.Key == Key.Up && list.Items.Count > 0) { list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
            };
            list.ItemTemplate = null;
            list.DisplayMemberPath = null;
            list.ItemContainerStyle = null;
            ZoneEntry result = null;
            void Accept() { result = list.SelectedItem as ZoneEntry; if (result != null) window.DialogResult = true; }
            ok.Click += (s, e) => Accept();
            list.MouseDoubleClick += (s, e) => Accept();
            window.Loaded += (s, e) => search.Focus();
            window.ShowDialog();
            return result;
        }
    }

    /// <summary>Name a new zone made from the current one.</summary>
    internal static class NewZoneDialog
    {
        public static (string Name, string DisplayName)? Show(Window owner, string source)
        {
            var name = new TextBox { Text = "my_" + source, Margin = new Thickness(0, 2, 0, 8) };
            var display = new TextBox { Text = "", Margin = new Thickness(0, 2, 0, 8) };
            var ok = new Button { Content = "Save", IsDefault = true, Width = 90, HorizontalAlignment = HorizontalAlignment.Right };
            var panel = new StackPanel { Margin = new Thickness(12) };
            panel.Children.Add(new TextBlock { Text = $"Saves a copy of {source} as a new zone, with new ids for everything in it, and adds its locale definition to the campaign's campaign.world (ambience, music and level copied from {source}).", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            panel.Children.Add(new TextBlock { Text = "Zone name (file name; transitions and the goto command use it)" });
            panel.Children.Add(name);
            panel.Children.Add(new TextBlock { Text = "Display name (shown to the player)" });
            panel.Children.Add(display);
            panel.Children.Add(ok);
            var window = new Window
            {
                Title = "Save as new zone", Owner = owner, Width = 480, SizeToContent = SizeToContent.Height, Content = panel,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Style = (Style)owner.FindResource("ChromeWindow"),
                ResizeMode = ResizeMode.NoResize,
            };
            ok.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(name.Text) || name.Text.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || name.Text.Contains(" "))
                {
                    MessageBox.Show(window, "Use a file name without spaces.", "Zone name");
                    return;
                }
                window.DialogResult = true;
            };
            window.Loaded += (s, e) => { name.Focus(); name.SelectAll(); };
            return window.ShowDialog() == true ? (name.Text.Trim(), string.IsNullOrWhiteSpace(display.Text) ? name.Text.Trim() : display.Text.Trim()) : ((string, string)?)null;
        }
    }
}

namespace Underrail.Campaign.Editor
{
    /// <summary>A blank zone: name, size, floor, and the zone whose lighting, ambience, music and level to copy.</summary>
    internal static class NewBlankZoneDialog
    {
        public static (string Name, string DisplayName, int Width, int Height, Blueprint Floor, string LightingFrom)? Show(Window owner, List<Blueprint> floors, string current)
        {
            var name = new TextBox { Text = "my_zone", Margin = new Thickness(0, 2, 0, 8) };
            var display = new TextBox { Margin = new Thickness(0, 2, 0, 8) };
            var width = new TextBox { Text = "20", Width = 60, Margin = new Thickness(0, 2, 8, 8) };
            var height = new TextBox { Text = "20", Width = 60, Margin = new Thickness(0, 2, 0, 8) };
            var floor = new ComboBox { ItemsSource = floors, Margin = new Thickness(0, 2, 0, 8), IsEditable = false };
            floor.SelectedItem = floors.FirstOrDefault(f => f.Path == @"floor\cavelux") ?? floors.FirstOrDefault();
            var like = new TextBox { Text = current ?? "cc7", Margin = new Thickness(0, 2, 0, 8) };
            var ok = new Button { Content = "Create", IsDefault = true, Width = 90, HorizontalAlignment = HorizontalAlignment.Right };
            var size = new StackPanel { Orientation = Orientation.Horizontal };
            size.Children.Add(width);
            size.Children.Add(new TextBlock { Text = "×", Margin = new Thickness(0, 4, 8, 0) });
            size.Children.Add(height);
            var panel = new StackPanel { Margin = new Thickness(12) };
            void Add(string label, UIElement e) { panel.Children.Add(new TextBlock { Text = label }); panel.Children.Add(e); }
            Add("Zone name (file name; exits and the goto command use it)", name);
            Add("Display name (shown to the player)", display);
            Add("Size in tiles (width × height; the game's zones are 10–60 a side)", size);
            Add("Floor (fills every tile; paint over it later)", floor);
            Add("Copy lighting, ambience, music and level from zone", like);
            panel.Children.Add(ok);
            var window = new Window
            {
                Title = "New zone", Owner = owner, Width = 460, SizeToContent = SizeToContent.Height, Content = panel, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Style = (Style)owner.FindResource("ChromeWindow"),
            };
            ok.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(name.Text) || name.Text.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || name.Text.Contains(" "))
                { MessageBox.Show(window, "Use a file name without spaces.", "Zone name"); return; }
                if (!int.TryParse(width.Text, out int w) || !int.TryParse(height.Text, out int h) || w < 2 || h < 2 || w > 200 || h > 200)
                { MessageBox.Show(window, "Width and height must be 2 to 200.", "Size"); return; }
                window.DialogResult = true;
            };
            window.Loaded += (s, e) => { name.Focus(); name.SelectAll(); };
            if (window.ShowDialog() != true) return null;
            var n = name.Text.Trim();
            return (n, string.IsNullOrWhiteSpace(display.Text) ? n : display.Text.Trim(), int.Parse(width.Text), int.Parse(height.Text), floor.SelectedItem as Blueprint, like.Text.Trim());
        }
    }
}
