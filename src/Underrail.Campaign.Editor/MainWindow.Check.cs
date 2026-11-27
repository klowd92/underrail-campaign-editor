using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using XPoint = Microsoft.Xna.Framework.Point;

namespace Underrail.Campaign.Editor
{
    /// <summary>The zone check: the Problems tab, its markers on the map, and when the check runs.</summary>
    public partial class MainWindow
    {
        private List<Problem> _problems = new List<Problem>();
        private DispatcherTimer _checkTimer;
        private int _checkRun;

        private sealed class ProblemItem
        {
            public Problem Problem { get; set; }
            public string Glyph { get; set; }
            public Brush Brush { get; set; }
            public string Message { get; set; }
            public string Where { get; set; }
        }

        private void OnCheck(object sender, RoutedEventArgs e) => _ = CheckAsync(show: true);

        /// <summary>Checks again shortly after the last edit (the check reads the whole zone, so not on every brush stroke).</summary>
        private void CheckSoon()
        {
            if (_doc == null) return;
            if (_checkTimer == null)
            {
                _checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                _checkTimer.Tick += (s, e) => { _checkTimer.Stop(); _ = CheckAsync(show: false); };
            }
            _checkTimer.Stop();
            _checkTimer.Start();
        }

        /// <summary>
        /// Runs the check. The other zones it needs (exit destinations, the campaign's zones) are read on a worker thread and
        /// kept; the check itself reads the open zone, so it runs here, between edits.
        /// </summary>
        private async Task<List<Problem>> CheckAsync(bool show)
        {
            if (_doc == null || _game == null) return _problems;
            var doc = _doc;
            int run = ++_checkRun;
            var destinations = ZoneCheck.Destinations(doc);
            var catalog = _catalog;
            if (show) { LeftTabs.SelectedItem = ProblemsTab; ProblemsSummary.Text = "Checking…"; }
            await Task.Run(() => ZoneCheck.Prefetch(_game, destinations, catalog));
            if (run != _checkRun || doc != _doc) return _problems; // a newer check or another zone
            if (_busy || _painting || _dragging) { CheckSoon(); return _problems; }
            try
            {
                _problems = ZoneCheck.Run(_game, doc, _catalog, CampaignFolder, _pendingLocale != null ? doc.Name : null);
                // Things walls hide in the game's view, in the area on screen (drawn as the game draws it).
                if (_scene != null && _scene.Zone == doc.Zone) _problems.AddRange(ZoneCheck.HiddenBehindWalls(_game, _scene, _areaIndex));
            }
            catch (Exception ex)
            {
                _problems = new List<Problem>();
                ProblemsSummary.Text = "The check failed: " + ex.Message;
                return _problems;
            }
            ShowProblems();
            if (show) LeftTabs.SelectedItem = ProblemsTab;
            return _problems;
        }

        private void ShowProblems()
        {
            int errors = _problems.Count(p => p.Severity == Severity.Error), warnings = _problems.Count - errors;
            ProblemsSummary.Text = _doc == null ? "Open a zone to check it."
                : _problems.Count == 0 ? $"No problems found in {_doc.Name}."
                : $"{_doc.Name}: {Count(errors, "error")}{(errors > 0 && warnings > 0 ? ", " : "")}{Count(warnings, "warning")}.";
            ProblemCountBadge.Visibility = _problems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ProblemCount.Text = _problems.Count.ToString();
            ProblemCountBadge.Background = (Brush)FindResource(errors > 0 ? "DangerBrush" : "WarningBrush");
            ProblemList.SelectionChanged -= OnProblemSelected;
            ProblemList.ItemsSource = _problems.Select(p => new ProblemItem
            {
                Problem = p,
                Glyph = p.Severity == Severity.Error ? "" : "",
                Brush = (Brush)FindResource(p.Severity == Severity.Error ? "DangerBrush" : "WarningBrush"),
                Message = p.Message,
                Where = WhereIs(p),
            }).ToList();
            ProblemList.SelectionChanged += OnProblemSelected;
            RedrawOverlay();
        }

        /// <summary>After a save: says in the status bar what the check found, and shows the list if something is broken.</summary>
        private async Task ReportAfterSaveAsync()
        {
            var saved = Status.Text;
            var problems = await CheckAsync(show: false);
            int errors = problems.Count(p => p.Severity == Severity.Error), warnings = problems.Count - errors;
            if (problems.Count == 0 || Status.Text != saved) return;
            Status.Text = $"{saved}  —  the check found {Count(errors, "error")}{(errors > 0 && warnings > 0 ? " and " : "")}{Count(warnings, "warning")} (Problems tab).";
            if (errors > 0) LeftTabs.SelectedItem = ProblemsTab;
        }

        private static string Count(int n, string what) => n == 0 ? "" : $"{n} {what}{(n == 1 ? "" : "s")}";

        private string WhereIs(Problem p)
        {
            var parts = new List<string>();
            if (p.Area >= 0 && _doc.AreaCount > 1) parts.Add($"area {_doc.Area(p.Area).Get("E2:N")}");
            var tile = TileOf(p);
            if (tile != null) parts.Add($"tile {tile.Value.X},{tile.Value.Y}");
            return parts.Count == 0 ? (p.Area < 0 ? "the whole zone" : "") : string.Join("  ·  ", parts);
        }

        /// <summary>Where a problem is on the map: its tile, else its subject's place.</summary>
        private (int X, int Y)? TileOf(Problem p)
        {
            if (p.Tile != null) return p.Tile;
            if (p.Subject == null) return null;
            if (IsTrigger(p.Subject)) { var l = (XPoint)p.Subject.Prop("Location"); return (l.X, l.Y); }
            var v = (Vector3)p.Subject.Prop("Location");
            return ((int)Math.Floor(v.X), (int)Math.Floor(v.Y));
        }

        /// <summary>Goes to the problem: its area, its subject selected, the view centred on it.</summary>
        private async void OnProblemSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!(ProblemList.SelectedItem is ProblemItem item) || _doc == null || _busy) return;
            var p = item.Problem;
            if (p.Area >= 0 && p.Area != _areaIndex)
            {
                AreaBox.SelectionChanged -= OnAreaChanged;
                AreaBox.SelectedIndex = p.Area;
                AreaBox.SelectionChanged += OnAreaChanged;
                await ShowAreaAsync(p.Area);
            }
            if (p.Subject != null && (IsTrigger(p.Subject) || IsWaypoint(p.Subject) || _scene.Entities.Contains(p.Subject)))
                Select(p.Subject);
            var tile = TileOf(p);
            if (tile != null) CenterOn(tile.Value.X + 0.5f, tile.Value.Y + 0.5f);
        }

        private void CenterOn(float x, float y)
        {
            if (_scene == null) return;
            var at = _scene.Project(x, y, 0);
            MapScroll.ScrollToHorizontalOffset((at.X + ZoneRenderer.HalfWidth) * _zoom - MapScroll.ViewportWidth / 2);
            MapScroll.ScrollToVerticalOffset(at.Y * _zoom - MapScroll.ViewportHeight / 2);
        }

        /// <summary>Marks the tiles of this area's problems on the map (drawn by <see cref="RedrawOverlay"/>).</summary>
        private void DrawProblems()
        {
            foreach (var p in _problems.Where(p => p.Area == _areaIndex))
            {
                var tile = TileOf(p);
                if (tile == null) continue;
                var color = p.Severity == Severity.Error ? Color.FromRgb(0xF8, 0x71, 0x71) : Color.FromRgb(0xFB, 0x92, 0x3C);
                Overlay.Children.Add(new Polygon
                {
                    Points = Footprint(tile.Value.X - 0.1f, tile.Value.Y - 0.1f, 1.2f, 1.2f),
                    Stroke = new SolidColorBrush(color), StrokeThickness = 3, StrokeDashArray = new DoubleCollection { 2, 1.5 },
                });
                Label("!", tile.Value.X + 0.5f, tile.Value.Y + 0.5f, -5, -14, new SolidColorBrush(color), 20, true);
            }
        }
    }
}
