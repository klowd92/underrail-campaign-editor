using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.UI
{
    /// <summary>
    /// Package a campaign for players (<see cref="CampaignPackage"/>): check it, then write one zip with the campaign, the plugin
    /// and INSTALL.txt. The same as <c>ctool pack</c>.
    /// </summary>
    public static class PackageWindow
    {
        private static Window _open;

        public static void Show(Window owner, GameRuntime game, string campaignFolder)
        {
            if (_open != null) { _open.Activate(); return; }
            campaignFolder = Path.GetFullPath(campaignFolder).TrimEnd('\\');
            var name = Path.GetFileName(campaignFolder);
            Brush R(string key) => (Brush)owner.FindResource(key);
            Style S(string key) => (Style)owner.FindResource(key);
            var plugin = Path.Combine(game.GameDirectory, @"BepInEx\plugins\UnderrailCampaign\Underrail.Campaign.Plugin.dll");

            var body = new StackPanel { Margin = new Thickness(16) };
            body.Children.Add(new TextBlock { Text = $"Package {name} for players", FontSize = 18, FontWeight = FontWeights.SemiBold });
            body.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = R("Dim"), Margin = new Thickness(0, 4, 0, 10), Text =
                "One zip: the campaign, the campaign loader (the plugin, the same for every campaign), BepInEx and Install.cmd. Players need only their own game: they unzip, double-click Install.cmd (it finds the game and sets up BepInEx) and start the game with \"Launch UnderRail (with campaigns)\"." });

            // Campaigns this one is built on.
            var others = Directory.GetDirectories(Path.GetDirectoryName(campaignFolder))
                .Where(d => !string.Equals(d.TrimEnd('\\'), campaignFolder, StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(d, "data"))).ToList();
            var requires = new List<CheckBox>();
            body.Children.Add(new TextBlock { Text = "BUILT ON", Style = S("SectionTitle"), Margin = new Thickness(0, 4, 0, 4) });
            var requiresPanel = new StackPanel();
            if (others.Count == 0) requiresPanel.Children.Add(new TextBlock { Text = "No other campaigns installed.", Foreground = R("Dim") });
            foreach (var o in others)
            {
                var box = new CheckBox { Content = Path.GetFileName(o), Tag = o, Margin = new Thickness(0, 2, 0, 2),
                    ToolTip = "Tick if this campaign uses its zones, locales, quests, dialogs or stores: players must install it too (INSTALL.txt says so)" };
                requires.Add(box);
                requiresPanel.Children.Add(box);
            }
            body.Children.Add(new Border { Style = S("Card"), Child = requiresPanel });

            var issuesPanel = new StackPanel();
            body.Children.Add(new TextBlock { Text = "CHECK", Style = S("SectionTitle"), Margin = new Thickness(0, 12, 0, 4) });
            body.Children.Add(new Border { Style = S("Card"), Child = issuesPanel });
            issuesPanel.Children.Add(new TextBlock { Text = "Press Check (Package checks first, too).", Foreground = R("Dim") });

            var anyway = new CheckBox { Content = "Package even with errors", Margin = new Thickness(0, 10, 0, 0),
                ToolTip = "Errors are things that won't work for players; package anyway only to share work in progress" };
            body.Children.Add(anyway);

            var status = new TextBlock { Foreground = R("Dim"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var check = new Button { Content = "Check", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
            var pack = new Button { Content = "Package…", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetAutomationId(check, "CheckPackage");
            AutomationProperties.SetAutomationId(pack, "WritePackage");
            var bottom = new DockPanel { Margin = new Thickness(10, 6, 10, 6) };
            DockPanel.SetDock(pack, Dock.Right); DockPanel.SetDock(check, Dock.Right);
            bottom.Children.Add(pack); bottom.Children.Add(check); bottom.Children.Add(status);

            CampaignPackage Package() => new CampaignPackage(game, campaignFolder, requires.Where(r => r.IsChecked == true).Select(r => (string)r.Tag));

            async Task<List<PackageIssue>> RunCheck()
            {
                check.IsEnabled = pack.IsEnabled = false;
                status.Text = "Checking every file, zone and dialog…";
                issuesPanel.Children.Clear();
                var package = Package();
                List<PackageIssue> issues;
                try { issues = await Task.Run(() => package.Check()); }
                finally { check.IsEnabled = pack.IsEnabled = true; }
                foreach (var i in issues.OrderBy(i => i.Severity))
                {
                    var (glyph, brush) = i.Severity == Severity.Error ? ("", R("DangerBrush")) : i.Severity == Severity.Warning ? ("", R("WarningBrush")) : ("", R("Dim"));
                    var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    var icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)owner.FindResource("IconFont"), Foreground = brush, Margin = new Thickness(0, 2, 8, 0) };
                    DockPanel.SetDock(icon, Dock.Left);
                    row.Children.Add(icon);
                    row.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = (i.File != null ? i.File + ": " : "") + i.Message });
                    issuesPanel.Children.Add(row);
                }
                int errors = issues.Count(i => i.Severity == Severity.Error), warnings = issues.Count(i => i.Severity == Severity.Warning);
                if (issues.Count == 0) issuesPanel.Children.Add(new TextBlock { Text = "Nothing to report.", Foreground = R("Dim") });
                status.Text = errors == 0 ? $"Ready to package ({warnings} warning{(warnings == 1 ? "" : "s")})." : $"{errors} error{(errors == 1 ? "" : "s")}: fix them first (or package anyway).";
                return issues;
            }

            check.Click += async (s, e) => await RunCheck();
            pack.Click += async (s, e) =>
            {
                var issues = await RunCheck();
                if (issues.Any(i => i.Severity == Severity.Error) && anyway.IsChecked != true) return;
                if (!File.Exists(plugin)) { status.Text = $"The plugin isn't installed ({plugin}): run the installer first."; return; }
                if (BepInExBundle.Find() == null) { status.Text = "The bundled BepInEx is missing next to the tools: run the installer again."; return; }
                var dialog = new Microsoft.Win32.SaveFileDialog { FileName = name + ".zip", Filter = "Zip (*.zip)|*.zip", Title = "Package " + name,
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
                if (dialog.ShowDialog(_open) != true) return;
                try
                {
                    var package = Package();
                    await Task.Run(() => package.Write(dialog.FileName, plugin));
                    status.Text = $"Packaged {dialog.FileName} ({new FileInfo(dialog.FileName).Length / 1024} KB). Players unzip it and double-click Install.cmd (INSTALL.txt explains).";
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    status.Text = "Not packaged: " + ex.Message;
                }
            };

            var root = new DockPanel();
            var bottomBorder = new Border { Background = R("Surface"), BorderBrush = R("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = bottom };
            DockPanel.SetDock(bottomBorder, Dock.Bottom);
            root.Children.Add(bottomBorder);
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            _open = new Window
            {
                Title = $"Package — {name}", Owner = owner, Width = 760, Height = 640, MinWidth = 560, MinHeight = 400, Content = root,
                Style = S("ChromeWindow"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            _open.Closed += (s, e) => _open = null;
            _open.Show();
        }
    }
}
