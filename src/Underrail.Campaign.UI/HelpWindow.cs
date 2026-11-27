using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Underrail.Campaign.UI
{
    /// <summary>
    /// A help window of pages, written in a tiny markup: "# heading", "1. step", "- bullet", "> tip", "Key | meaning"
    /// (a shortcut row), anything else a paragraph; **bold** works inside lines.
    /// </summary>
    public static class HelpWindow
    {
        private static Window _open;

        public static void Show(Window owner, string title, IReadOnlyList<(string Icon, string Title, string Text)> pages)
        {
            if (_open != null) { _open.Activate(); return; }
            var nav = new ListBox { Width = 230, BorderThickness = new Thickness(0), Background = (Brush)owner.FindResource("Surface"), Padding = new Thickness(6) };
            var body = new StackPanel { Margin = new Thickness(28, 20, 28, 28), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            foreach (var p in pages)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 6, 4, 6) };
                row.Children.Add(new TextBlock { Text = p.Icon, FontFamily = (FontFamily)owner.FindResource("IconFont"), FontSize = 16, Margin = new Thickness(0, 1, 10, 0), Foreground = (Brush)owner.FindResource("Accent") });
                row.Children.Add(new TextBlock { Text = p.Title });
                nav.Items.Add(row);
            }
            nav.SelectionChanged += (s, e) =>
            {
                if (nav.SelectedIndex < 0) return;
                Render(owner, body, pages[nav.SelectedIndex].Title, pages[nav.SelectedIndex].Text);
                scroll.ScrollToTop();
            };
            var grid = new DockPanel();
            DockPanel.SetDock(nav, Dock.Left);
            grid.Children.Add(nav);
            grid.Children.Add(scroll);
            _open = new Window
            {
                Title = title, Owner = owner, Width = 1040, Height = 760, Content = grid,
                Style = (Style)owner.FindResource("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            _open.Closed += (s, e) => _open = null;
            nav.SelectedIndex = 0;
            _open.Show();
        }

        private static void Render(Window owner, StackPanel body, string title, string text)
        {
            var dim = (Brush)owner.FindResource("Dim");
            var accent = (Brush)owner.FindResource("Accent");
            body.Children.Clear();
            var lines = text.Replace("\r", "").Split('\n');
            body.Children.Add(Heading(owner, title, 24, (Brush)owner.FindResource("Text"), new Thickness(0, 0, 0, 8), title + "\n\n" + PlainText(lines, 0, lines.Length), "Copy page"));
            Grid keys = null;
            int index = -1;
            foreach (var raw in lines)
            {
                index++;
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (!line.Contains(" | ")) keys = null;
                if (line.StartsWith("# "))
                {
                    int end = Array.FindIndex(lines, index + 1, l => l.Trim().StartsWith("# "));
                    body.Children.Add(Heading(owner, line.Substring(2), 16, accent, new Thickness(0, 16, 0, 6), PlainText(lines, index, end < 0 ? lines.Length : end), "Copy"));
                }
                else if (line.StartsWith("> "))
                    body.Children.Add(new Border
                    {
                        Background = (Brush)owner.FindResource("AccentSoft"), BorderBrush = accent, BorderThickness = new Thickness(3, 0, 0, 0),
                        Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 4, 0, 6), Child = Rich(line.Substring(2)),
                    });
                else if (line.StartsWith("- ") || char.IsDigit(line[0]) && line.Length > 2 && line[1] == '.')
                {
                    bool numbered = !line.StartsWith("- ");
                    var row = new DockPanel { Margin = new Thickness(6, 2, 0, 2) };
                    var mark = new TextBlock { Text = numbered ? line.Substring(0, line.IndexOf('.') + 1) : "•", Width = 22, Foreground = accent, FontWeight = FontWeights.SemiBold };
                    DockPanel.SetDock(mark, Dock.Left);
                    row.Children.Add(mark);
                    row.Children.Add(Rich(numbered ? line.Substring(line.IndexOf('.') + 1).Trim() : line.Substring(2)));
                    body.Children.Add(row);
                }
                else if (line.Contains(" | "))
                {
                    if (keys == null)
                    {
                        keys = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                        keys.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
                        keys.ColumnDefinitions.Add(new ColumnDefinition());
                        body.Children.Add(keys);
                    }
                    var parts = line.Split(new[] { " | " }, 2, System.StringSplitOptions.None);
                    keys.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var key = new Border
                    {
                        Background = (Brush)owner.FindResource("Surface2"), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 2, 12, 2), HorizontalAlignment = HorizontalAlignment.Left,
                        Child = new TextBlock { Text = parts[0], FontFamily = new FontFamily("Consolas") },
                    };
                    var meaning = new TextBlock { Text = parts[1], Foreground = dim, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetRow(key, keys.RowDefinitions.Count - 1);
                    Grid.SetRow(meaning, keys.RowDefinitions.Count - 1);
                    Grid.SetColumn(meaning, 1);
                    keys.Children.Add(key);
                    keys.Children.Add(meaning);
                }
                else
                {
                    var p = Rich(line);
                    p.Margin = new Thickness(0, 2, 0, 6);
                    body.Children.Add(p);
                }
            }
        }

        /// <summary>A heading with a button copying <paramref name="copy"/> (its section as plain text, e.g. to paste into an image generator).</summary>
        private static FrameworkElement Heading(Window owner, string text, double size, Brush brush, Thickness margin, string copy, string label)
        {
            var row = new DockPanel { Margin = margin };
            var button = new Button
            {
                FontSize = 11, Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), ToolTip = "Copy this as plain text",
            };
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = "\uE8C8", FontFamily = (FontFamily)owner.FindResource("IconFont"), Margin = new Thickness(0, 1, 6, 0) },
                    new TextBlock { Text = label, FontFamily = new FontFamily("Segoe UI") },
                },
            };
            button.Click += (s, e) =>
            {
                try { Clipboard.SetText(copy); } catch (System.Runtime.InteropServices.ExternalException) { return; }
                ((TextBlock)((StackPanel)button.Content).Children[1]).Text = "Copied";
            };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            row.Children.Add(new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = brush, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            return row;
        }

        /// <summary>Lines of the markup as plain text: headings and bullets kept readable, **bold** markers removed.</summary>
        private static string PlainText(string[] lines, int from, int to)
            => string.Join("\n", lines.Skip(from).Take(to - from).Select(l => l.Trim()).Select(l => l.StartsWith("# ") ? "\n" + l.Substring(2) : l.StartsWith("> ") ? l.Substring(2) : l)
                .Select(l => l.Replace("**", ""))).Trim();

        /// <summary>A wrapping paragraph with **bold** spans.</summary>
        private static TextBlock Rich(string text)
        {
            var block = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
            var parts = text.Split(new[] { "**" }, System.StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
                block.Inlines.Add(i % 2 == 1 ? (Inline)new Bold(new Run(parts[i])) : new Run(parts[i]));
            return block;
        }
    }
}
