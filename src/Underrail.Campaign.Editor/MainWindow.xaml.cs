using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;
using Canvas = System.Windows.Controls.Canvas;
using RenderOptions = Underrail.Campaign.Core.Rendering.RenderOptions;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using XPoint = Microsoft.Xna.Framework.Point;
using XRectangle = Microsoft.Xna.Framework.Rectangle;

namespace Underrail.Campaign.Editor
{
    public partial class MainWindow : Window
    {
        private static readonly string SettingsFile = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnderrailCampaignEditor", "campaign.txt");

        private GameRuntime _game;
        private ZoneRenderer _renderer;
        private Blueprints _blueprints;
        private List<Blueprint> _palette = new List<Blueprint>();
        private List<ZoneEntry> _catalog = new List<ZoneEntry>();
        private readonly Dictionary<Type, string> _tags = new Dictionary<Type, string>();
        private readonly UndoStack _undo = new UndoStack();

        private ZoneDocument _doc;
        private Scene _scene;
        private int _areaIndex;
        private object _area;
        private WriteableBitmap _bitmap;
        private object _selected;
        private bool _busy;
        /// <summary>A new zone's locale definition, written on its first save: (display name, zone to copy ambience/music/level from).</summary>
        private (string DisplayName, string LikeZone)? _pendingLocale;

        private (int X, int Y)? _lastTile;
        private (int X, int Y)? _dragStart;
        private bool _painting, _dragging;
        private Point? _panStart;
        private Point _panOffset;
        private Polygon _hover, _rubberBand;
        private double _zoom = 0.5;
        private const double MinZoom = 0.1, MaxZoom = 3;
        private List<PaletteItem> _paletteItems = new List<PaletteItem>();
        private List<ZoneItem> _zoneItems = new List<ZoneItem>();

        public MainWindow()
        {
            InitializeComponent();
            Loaded += async (s, e) => await StartAsync();
            PreviewKeyDown += OnKey;
            Closing += OnClosing;
            Activated += OnActivated;
            // Runs after the button's own Click handler (the event bubbles up from it).
            Toolbar.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(OnToolbarClick));
        }

        /// <summary>
        /// A toolbar button (Undo, Save, Check...) ends the tool in use: the map goes back to Select, so Erase or Paint don't stay
        /// on after an undo. Zoom and the see-through view keep the tool (zooming in, or opening walls, to paint or erase
        /// precisely is part of using it); the tools and view options are toggles, not buttons.
        /// </summary>
        private void OnToolbarClick(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is Button button) || button == ZoomInButton || button == ZoomOutButton || button == ZoomFitButton
                || button == WallViewButton || button == ShowButton) return;
            BackToSelect();
        }

        private void BackToSelect()
        {
            if (SelectTool.IsChecked == true) return;
            if (PlaceTool.IsChecked == true) PutDownPalette(); // also switches to Select
            else SelectTool.IsChecked = true;
        }

        // ================= Startup =================

        private async Task StartAsync()
        {
            SetBusy(true, "Loading the game…");
            try
            {
                await Task.Run(() =>
                {
                    _game = GameRuntime.Load(GameRuntime.LocateGame());
                    _renderer = new ZoneRenderer(_game, new SpriteLibrary(_game));
                    _blueprints = new Blueprints(_game);
                    _ = _blueprints.All;
                });
                CampaignBox.Text = DefaultCampaign();
                RefreshCatalog();
                WaypointDirection.ItemsSource = new Zones(_game).Directions;
                OnToolChanged(null, null);
                EmptyText.Text = "Make a new zone, or open one of the game's or your campaign's zones (Zones tab, double-click). New here? The tutorial walks you through building a small map.";
                SetBusy(false, $"Game loaded from {_game.GameDirectory}: {_palette.Count} palette items, {_catalog.Count} zones.");
                // UnderrailCampaignEditor.exe <zone> [--tile x,y]: open that zone, and select what is on that tile as a click
                // there would (for scripted checks of the inspector through UI Automation: tools/uia.ps1).
                var args = Environment.GetCommandLineArgs().Skip(1).ToList();
                var zone = args.Select(n => _catalog.FirstOrDefault(z => string.Equals(z.Name, n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(z => z != null);
                if (zone != null) await OpenAsync(zone);
                int at = args.IndexOf("--tile");
                if (zone != null && _scene != null && at >= 0 && at + 1 < args.Count && args[at + 1].Split(',') is string[] xy && xy.Length == 2
                    && int.TryParse(xy[0], out int tx) && int.TryParse(xy[1], out int ty))
                {
                    var here = Entities.At(_scene.Entities, tx, ty).ToList();
                    Select(here.FirstOrDefault(IsCreature) ?? here.LastOrDefault(e => !(bool)e.Prop("IsFloor")) ?? here.LastOrDefault());
                    ShowTile((tx, ty));
                }
            }
            catch (Exception ex)
            {
                SetBusy(false, "Could not load the game: " + ex.Message);
                MessageBox.Show(this, ex.ToString(), "Could not load the game", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string CampaignFolder => CampaignBox.Text.Trim();

        /// <summary>The last campaign used, else the first campaign installed in the game folder, else a new MyCampaign.</summary>
        private string DefaultCampaign()
        {
            var saved = File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile).Trim() : null;
            if (!string.IsNullOrEmpty(saved) && Directory.Exists(saved))
                return saved;
            var root = System.IO.Path.Combine(_game.GameDirectory, "Campaigns");
            var existing = Directory.Exists(root) ? Directory.GetDirectories(root).OrderBy(d => d).FirstOrDefault() : null;
            return existing ?? System.IO.Path.Combine(root, "MyCampaign");
        }

        /// <summary>
        /// The palette: the campaign's own items first (made in the asset studio), then the game's; and the campaign's sprites
        /// and pictures laid over the game's for drawing, as the plugin does in the game.
        /// </summary>
        private void RefreshPalette()
        {
            var campaign = Directory.Exists(CampaignFolder) ? new[] { CampaignFolder } : new string[0];
            _renderer.Sprites.SetCampaigns(campaign);
            _campaignArt = CampaignArtStamp();
            var picked = (PaletteList.SelectedItem as PaletteItem)?.Blueprint;
            var own = campaign.SelectMany(c => _blueprints.Campaign(c)).ToList();
            _palette = own.Concat(_blueprints.All.Where(b => b.Template != null)).ToList();
            _paletteItems = _palette.Select(b => new PaletteItem(b, Thumbnail)).ToList();
            var category = PaletteCategories.SelectedItem as string;
            var categories = new[] { "all" }.Concat(_paletteItems.Where(p => p.Blueprint.Source != "game").Select(p => p.Category).Distinct())
                .Concat(_paletteItems.Where(p => p.Blueprint.Source == "game").Select(p => p.Category).Distinct().OrderBy(c => c)).Distinct().ToList();
            PaletteCategories.SelectionChanged -= OnPaletteSearch;
            PaletteCategories.ItemsSource = categories;
            PaletteCategories.SelectedItem = categories.Contains(category) ? category : "all";
            PaletteCategories.SelectionChanged += OnPaletteSearch;
            OnPaletteSearch(null, null);
            if (picked != null)
            {
                PaletteList.SelectionChanged -= OnPaletteSelected;
                PaletteList.SelectedItem = (PaletteList.ItemsSource as IEnumerable<PaletteItem>)?.FirstOrDefault(p => p.Blueprint.Path == picked.Path && p.Blueprint.Source == picked.Source);
                PaletteList.SelectionChanged += OnPaletteSelected;
            }
        }

        private DateTime _campaignArt;
        private string _campaignArtFolder;

        /// <summary>When the campaign's art last changed (the asset studio writes there): the newest file time, and the file count.</summary>
        private DateTime CampaignArtStamp()
        {
            var folders = new[] { @"data\Meta\Playfield\Blueprints", @"data\Meta\Materialization", @"data\Locale" }
                .Select(f => System.IO.Path.Combine(CampaignFolder, f)).Where(Directory.Exists).ToList();
            var files = folders.SelectMany(f => new DirectoryInfo(f).GetFiles("*", SearchOption.AllDirectories)).ToList();
            return files.Count == 0 ? DateTime.MinValue : files.Max(f => f.LastWriteTimeUtc).AddTicks(files.Count);
        }

        /// <summary>Back from the asset studio: if the campaign's art changed, the palette and the map follow.</summary>
        private async void OnActivated(object sender, EventArgs e)
        {
            if (_game == null || _busy || string.IsNullOrWhiteSpace(CampaignFolder)) return;
            DateTime stamp;
            try { stamp = CampaignArtStamp(); }
            catch (IOException) { return; }
            if (stamp == _campaignArt) return;
            RefreshPalette();
            if (_doc != null) await ShowAreaAsync(_areaIndex);
            Status.Text = "The campaign's palette items changed: palette and map updated.";
        }

        private void RefreshCatalog()
        {
            _catalog = ZoneDocument.Catalog(_game, Directory.Exists(CampaignFolder) ? new[] { CampaignFolder } : new string[0]);
            Items.UseCampaigns(_game, Directory.Exists(CampaignFolder) ? new[] { CampaignFolder } : new string[0]);
            ExitZone.ItemsSource = _catalog.Select(z => z.Name).ToList();
            _zoneItems = _catalog.Select(z => new ZoneItem(z)).ToList();
            OnZoneSearch(null, null);
            StatusCampaign.Text = "Campaign: " + System.IO.Path.GetFileName(CampaignFolder.TrimEnd('\\'));
            if (_campaignArtFolder != CampaignFolder)
            {
                _campaignArtFolder = CampaignFolder;
                RefreshPalette();
            }
            CheckSoon();
        }

        // ---- Zones tab ----

        private void OnZoneSearch(object sender, TextChangedEventArgs e)
        {
            var q = ZoneSearch.Text.Trim();
            var list = q.Length == 0 ? _zoneItems : _zoneItems.Where(z => Contains(z.Name, q) || Contains(z.DisplayName, q) || Contains(z.Source, q)).ToList();
            ZoneList.ItemsSource = list;
            ZoneCount.Text = $"{list.Count} zones — double-click one to open it. Campaign zones are tagged with the campaign's name.";
        }

        private async void OnZoneListOpen(object sender, MouseButtonEventArgs e) => await OpenSelectedZone();

        private async void OnZoneListKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; await OpenSelectedZone(); }
        }

        private async Task OpenSelectedZone()
        {
            if (!(ZoneList.SelectedItem is ZoneItem item) || _busy || !ConfirmDiscard()) return;
            await OpenAsync(item.Entry);
        }

        private void OnShowZones(object sender, RoutedEventArgs e)
        {
            LeftTabs.SelectedIndex = 1;
            ZoneSearch.Focus();
        }

        private void OnHelp(object sender, RoutedEventArgs e) => HelpWindow.Show(this);

        private void OnPackage(object sender, RoutedEventArgs e)
        {
            if (_game == null) return;
            if (string.IsNullOrWhiteSpace(CampaignFolder) || !Directory.Exists(CampaignFolder)) { Status.Text = "Choose a campaign folder first (Campaign box)."; return; }
            if (_doc != null && (_doc.ZoneDirty || _doc.LayerDirty)) Status.Text = "The open zone has unsaved changes: the package holds the saved files.";
            UI.PackageWindow.Show(this, _game, CampaignFolder);
        }

        private void OnItems(object sender, RoutedEventArgs e)
        {
            if (_game == null) return;
            if (string.IsNullOrWhiteSpace(CampaignFolder) || !Directory.Exists(CampaignFolder)) { Status.Text = "Choose a campaign folder first (Campaign box)."; return; }
            UI.ItemWindow.Show(this, _game, CampaignFolder, () => _itemCatalog = null);
        }

        private void OnQuests(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(CampaignFolder)) { Status.Text = "Choose a campaign folder first (Campaign box)."; return; }
            UI.QuestWindow.Show(this, CampaignFolder, CheckSoon);
        }

        /// <summary>Waypoints the original editor named with a Guid (patrol points); not worth a label.</summary>
        private static bool IsGeneratedName(string name) => Guid.TryParse(name, out _);

        private void SetBusy(bool busy, string status = null)
        {
            _busy = busy;
            NewButton.IsEnabled = OpenButton.IsEnabled = !busy;
            SaveButton.IsEnabled = SaveAsButton.IsEnabled = CheckButton.IsEnabled = !busy && _doc != null;
            Cursor = busy ? Cursors.Wait : null;
            if (status != null) Status.Text = status;
            UpdateUndoButtons();
        }

        private void UpdateUndoButtons()
        {
            UndoButton.IsEnabled = !_busy && _undo.CanUndo;
            RedoButton.IsEnabled = !_busy && _undo.CanRedo;
            UndoButton.ToolTip = _undo.CanUndo ? $"Undo {_undo.UndoName} (Ctrl+Z)" : "Ctrl+Z";
            RedoButton.ToolTip = _undo.CanRedo ? $"Redo {_undo.RedoName} (Ctrl+Y)" : "Ctrl+Y";
        }

        // ================= Opening, new zones, saving =================

        private async void OnOpenZone(object sender, RoutedEventArgs e)
        {
            if (_busy || _game == null || !ConfirmDiscard()) return;
            RefreshCatalog();
            var entry = OpenZoneDialog.Show(this, _catalog);
            if (entry != null)
                await OpenAsync(entry);
        }

        private async Task OpenAsync(ZoneEntry entry)
        {
            SetBusy(true, $"Opening {entry.Name}…");
            try
            {
                var doc = await Task.Run(() => ZoneDocument.Open(_game, entry));
                _pendingLocale = null;
                await ShowDocumentAsync(doc);
            }
            catch (Exception ex)
            {
                SetBusy(false, $"Could not open {entry.Name}: {ex.Message}");
            }
        }

        private async Task ShowDocumentAsync(ZoneDocument doc)
        {
            _doc = doc;
            _undo.Clear();
            AreaBox.SelectionChanged -= OnAreaChanged;
            AreaBox.ItemsSource = Enumerable.Range(0, _doc.AreaCount).Select(i => $"{i}: {_doc.Area(i).Get("E2:N")}").ToList();
            AreaBox.SelectedIndex = 0;
            AreaBox.SelectionChanged += OnAreaChanged;
            _problems = new List<Problem>();
            ShowProblems();
            ProblemsSummary.Text = "Checking…";
            await ShowAreaAsync(0);
            _ = CheckAsync(show: false);
        }

        private async void OnNewZone(object sender, RoutedEventArgs e)
        {
            if (_busy || _game == null || !ConfirmDiscard()) return;
            var floors = _palette.Where(b => b.Template == "TrT").ToList();
            var answer = NewBlankZoneDialog.Show(this, floors, _doc?.Name);
            if (answer == null) return;
            var a = answer.Value;
            SetBusy(true, $"Creating {a.Name}…");
            try
            {
                var lightingZone = string.IsNullOrWhiteSpace(a.LightingFrom) ? "cc7" : a.LightingFrom;
                var doc = await Task.Run(() =>
                {
                    var entry = _catalog.FirstOrDefault(z => string.Equals(z.Name, lightingZone, StringComparison.OrdinalIgnoreCase));
                    var lighting = entry == null ? null : Zones.Area(new Zones(_game).ReadZone(entry.ZonePath));
                    return ZoneDocument.New(_game, a.Name, a.Width, a.Height, _blueprints, a.Floor, lighting);
                });
                _pendingLocale = (a.DisplayName, lightingZone);
                await ShowDocumentAsync(doc);
                Status.Text = $"New zone {a.Name}: {a.Width}×{a.Height} tiles of {a.Floor?.Path ?? "nothing"}, a waypoint Start in the middle. Save to write it and its locale definition.";
            }
            catch (Exception ex)
            {
                SetBusy(false, "Could not create the zone: " + ex.Message);
                MessageBox.Show(this, ex.ToString(), "New zone", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task ShowAreaAsync(int index)
        {
            SetBusy(true, $"Rendering {_doc.Name}…");
            _areaIndex = index;
            _area = _doc.Area(index);
            _focus = null; _cut = new HashSet<object>(); _lastClick = null;
            var options = new RenderOptions { EditorOnlySprites = EditorOnlyBox.IsChecked == true, LayerEntities = LayerBox.IsChecked == true, Overlays = false };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _scene = await Task.Run(() =>
            {
                var scene = _renderer.BuildScene(_doc.Zone, _doc.Layer, index, options);
                scene.Opacity = ViewOpacity;   // the view filters (walls see-through, kinds hidden); the cut-away starts closed
                scene.Draw(scene.Canvas.Bounds);
                return scene;
            });
            _bitmap = new WriteableBitmap(_scene.Canvas.Width, _scene.Canvas.Height, 96, 96, PixelFormats.Pbgra32, null);
            CopyToBitmap(_scene.Canvas.Bounds);
            MapImage.Source = _bitmap;
            Overlay.Width = InputLayer.Width = _scene.Canvas.Width;
            Overlay.Height = InputLayer.Height = _scene.Canvas.Height;
            EmptyState.Visibility = Visibility.Collapsed;
            Select(null);
            RefreshMarkers();
            SetBusy(false, $"{_doc.Name}{(_doc.Entry.DisplayName != null ? $" ({_doc.Entry.DisplayName})" : "")} from {_doc.Entry.Source}: area {index}, {_scene.TilesWide}×{_scene.TilesHigh} tiles, {_scene.SpriteCount} sprites" +
                $"{(_scene.MissingModels > 0 ? $", {_scene.MissingModels} missing models" : "")} — {watch.ElapsedMilliseconds} ms");
        }

        private void OnSave(object sender, RoutedEventArgs e) => Save();

        private bool Save()
        {
            if (_doc == null || _busy) return false;
            if (string.IsNullOrWhiteSpace(CampaignFolder)) { Status.Text = "Choose a campaign folder first."; return false; }
            try
            {
                _doc.Save(CampaignFolder);
                if (_pendingLocale != null)
                {
                    var world = new World(_game);
                    world.SaveCampaignLocale(CampaignFolder, world.NewLocaleLike(_doc.Name, _pendingLocale.Value.DisplayName, _pendingLocale.Value.LikeZone));
                    _doc.Entry.DisplayName = _pendingLocale.Value.DisplayName;
                    _pendingLocale = null;
                }
                RefreshCatalog();
                UpdateTitle();
                Status.Text = $"Saved {_doc.Name} to {_doc.Entry.ZonePath}";
                _ = ReportAfterSaveAsync();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.ToString(), "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private async void OnSaveAsNew(object sender, RoutedEventArgs e)
        {
            if (_doc == null || _busy) return;
            if (string.IsNullOrWhiteSpace(CampaignFolder)) { Status.Text = "Choose a campaign folder first."; return; }
            var source = _doc.Name;
            var answer = NewZoneDialog.Show(this, source);
            if (answer == null) return;
            try
            {
                SetBusy(true, $"Saving {answer.Value.Name}…");
                var likeZone = _pendingLocale?.LikeZone ?? source;
                await Task.Run(() =>
                {
                    _doc.SaveAsNew(CampaignFolder, answer.Value.Name);
                    var world = new World(_game);
                    world.SaveCampaignLocale(CampaignFolder, world.NewLocaleLike(answer.Value.Name, answer.Value.DisplayName, likeZone));
                });
                _pendingLocale = null;
                _doc.Entry.DisplayName = answer.Value.DisplayName;
                RefreshCatalog();
                _undo.Clear();
                await ShowAreaAsync(_areaIndex);
                Status.Text = $"Saved new zone {_doc.Name} with new ids, and its locale definition in {World.CampaignWorldPath(CampaignFolder)}.";
                _ = ReportAfterSaveAsync();
            }
            catch (Exception ex)
            {
                SetBusy(false, "Save failed: " + ex.Message);
                MessageBox.Show(this, ex.ToString(), "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool ConfirmDiscard()
        {
            if (_doc == null || !_doc.Dirty) return true;
            var r = MessageBox.Show(this, $"Save changes to {_doc.Name}?", "Unsaved changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return r == MessageBoxResult.No || (r == MessageBoxResult.Yes && Save());
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (!ConfirmDiscard()) e.Cancel = true;
        }

        private void OnCampaignChanged(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile));
                File.WriteAllText(SettingsFile, CampaignFolder);
                if (_game != null) RefreshCatalog();
            }
            catch (IOException) { }
        }

        private void OnBrowseCampaign(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Campaign folder (holds a data folder; the plugin loads <game>\\Campaigns\\<name>)", SelectedPath = CampaignFolder })
            {
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    CampaignBox.Text = dialog.SelectedPath;
                    OnCampaignChanged(null, null);
                }
            }
        }

        private void UpdateTitle() => Title = _doc == null ? "Underrail Campaign Editor"
            : $"{_doc.Name}{(_doc.Entry.DisplayName != null && _doc.Entry.DisplayName != _doc.Name ? $" ({_doc.Entry.DisplayName})" : "")}{(_doc.Dirty ? "  •  unsaved" : "")}  —  Underrail Campaign Editor";

        // ================= View =================

        private async void OnAreaChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_doc != null && AreaBox.SelectedIndex >= 0 && !_busy) await ShowAreaAsync(AreaBox.SelectedIndex);
        }

        private async void OnRebuild(object sender, RoutedEventArgs e)
        {
            if (_doc != null && !_busy) await ShowAreaAsync(_areaIndex);
        }

        private void OnOverlaysChanged(object sender, RoutedEventArgs e) => RedrawOverlay();

        private void OnToolChanged(object sender, RoutedEventArgs e)
        {
            if (ToolHint == null) return;
            (string icon, string title, string text) hint =
                SelectTool.IsChecked == true ? ("\uE7C9", "Select", "Click anything on the map to inspect it (NPCs: click their tile), drag to move it. Alt+click picks an exit, trigger or waypoint; Alt+click again cycles through overlapping ones. Right-drag pans, the wheel zooms.")
                : PlaceTool.IsChecked == true ? ("\uE771", "Paint", PaletteList.SelectedItem is PaletteItem p ? $"Painting with {p.Title}. Click or drag on the map. Floors replace the floor under them; walls join up. Right-click the palette item or press Esc to put it down."
                    : "Pick something in the Palette tab (floors, walls, objects, NPCs...), then click or drag on the map.")
                : EraseTool.IsChecked == true ? ("\uE75C", "Erase", "Click or drag over things to remove them: the topmost thing under the cursor goes first. Ctrl+Z brings it back.")
                : ExitTool.IsChecked == true ? ("\uE72A", "Exit", "Drag a rectangle of tiles on the map. Then, in the inspector on the right, pick the zone it leads to and the waypoint the player arrives at, and press Apply.")
                : TriggerTool.IsChecked == true ? ("\uE945", "Trigger", "Drag a rectangle of tiles where something should happen. Then, in the inspector: only if (requirements), and what it does when the player enters or leaves: set variables, start a dialog with an NPC, start or finish a quest.")
                : ("\uE707", "Waypoint", "Click a tile to drop a named spot, then name it in the inspector. Exits from other zones arrive at waypoints by name; a waypoint never triggers anything itself.");
            HintIcon.Text = hint.icon;
            HintTitle.Text = hint.title;
            ToolHint.Text = hint.text;
            // Fully visible when the tool changes, then fades so it doesn't hide the map.
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0.65, new Duration(TimeSpan.FromSeconds(1.5))) { BeginTime = TimeSpan.FromSeconds(8) };
            HintBar.BeginAnimation(OpacityProperty, fade);
        }

        private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomAround(_zoom * 1.25, null);
        private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomAround(_zoom / 1.25, null);

        private void OnZoomFit(object sender, RoutedEventArgs e)
        {
            if (_scene == null) return;
            ZoomAround(Math.Min(MapScroll.ViewportWidth / _scene.Canvas.Width, MapScroll.ViewportHeight / _scene.Canvas.Height), null);
        }

        /// <summary>Mouse wheel zooms around the cursor; Shift+wheel scrolls sideways.</summary>
        private void OnMapWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                MapScroll.ScrollToHorizontalOffset(MapScroll.HorizontalOffset - e.Delta);
            else
                ZoomAround(_zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), e);
            e.Handled = true;
        }

        /// <summary>Sets the zoom, keeping the map point under the cursor (or the view's center) where it is.</summary>
        private void ZoomAround(double zoom, MouseEventArgs e)
        {
            zoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom));
            var inView = e != null ? e.GetPosition(MapScroll) : new Point(MapScroll.ViewportWidth / 2, MapScroll.ViewportHeight / 2);
            double old = _zoom;
            var onMap = new Point((MapScroll.HorizontalOffset + inView.X) / old, (MapScroll.VerticalOffset + inView.Y) / old);
            _zoom = zoom;
            MapScale.ScaleX = MapScale.ScaleY = zoom;
            ZoomText.Text = $"{zoom * 100:0}%";
            MapScroll.UpdateLayout();
            MapScroll.ScrollToHorizontalOffset(onMap.X * zoom - inView.X);
            MapScroll.ScrollToVerticalOffset(onMap.Y * zoom - inView.Y);
        }

        private void CopyToBitmap(XRectangle region)
        {
            region = XRectangle.Intersect(region, _scene.Canvas.Bounds);
            if (region.Width <= 0 || region.Height <= 0) return;
            var c = _scene.Canvas;
            var buffer = new uint[region.Width * region.Height];
            for (int y = 0; y < region.Height; y++)
                Array.Copy(c.Pixels, (region.Y + y) * c.Width + region.X, buffer, y * region.Width, region.Width);
            _bitmap.WritePixels(new Int32Rect(region.X, region.Y, region.Width, region.Height), buffer, region.Width * 4, 0);
        }

        // ================= Overlay =================

        private PointCollection Footprint(float x, float y, float w, float h)
        {
            Point P(float tx, float ty) { var p = _scene.Project(tx, ty, 0); return new Point(p.X + ZoneRenderer.HalfWidth, p.Y); }
            return new PointCollection { P(x, y), P(x + w, y), P(x + w, y + h), P(x, y + h) };
        }

        private void Label(string text, float x, float y, float dx, float dy, Brush brush, double size, bool bold = false)
        {
            var label = new TextBlock { Text = text, Foreground = brush, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal };
            var at = _scene.Project(x, y, 0);
            Canvas.SetLeft(label, at.X + ZoneRenderer.HalfWidth + dx);
            Canvas.SetTop(label, at.Y + dy);
            Overlay.Children.Add(label);
        }

        private void RedrawOverlay()
        {
            Overlay.Children.Clear();
            if (_scene == null) return;
            if (OverlaysBox.IsChecked == true)
            {
                foreach (var t in _area.Prop("Triggers").Items())
                {
                    var p = (XPoint)t.Prop("Location");
                    var s = t.Prop("Size");
                    bool exit = _doc.IsExit(t);
                    var color = exit ? Color.FromRgb(0x40, 0xE0, 0x40) : Color.FromRgb(0xE0, 0xC0, 0x30);
                    Overlay.Children.Add(new Polygon
                    {
                        Points = Footprint(p.X, p.Y, s.Get<int>("W"), s.Get<int>("H")),
                        Stroke = new SolidColorBrush(color), StrokeThickness = 2,
                        Fill = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)),
                    });
                    if (exit)
                    {
                        var (zone, waypoint) = _doc.ExitDestination(t);
                        Label(string.IsNullOrEmpty(zone) ? "→ (no destination)" : $"→ {zone} / {waypoint}", p.X, p.Y, 0, -24,
                            string.IsNullOrEmpty(zone) ? Brushes.OrangeRed : Brushes.LightGreen, 18, true);
                    }
                    else
                        Label($"{ShortName((string)t.Prop("Name"))} · {(_triggers.IsScriptTrigger(t) ? "runs jobs" : TriggerKind(t))}", p.X, p.Y, 0, -22, Brushes.Khaki, 15, true);
                }
                foreach (var wp in _doc.Waypoints(_area))
                {
                    var l = (Vector3)wp.Prop("Location");
                    Overlay.Children.Add(new Polygon { Points = Footprint(l.X + 0.3f, l.Y + 0.3f, 0.4f, 0.4f), Fill = new SolidColorBrush(Color.FromArgb(0xC0, 0x30, 0x70, 0xF0)) });
                    var name = (string)wp.Prop("Name");
                    if (!IsGeneratedName(name)) Label(name, l.X, l.Y, 12, 14, Brushes.LightSkyBlue, 14);
                }
            }
            // Creatures: their names; a red marker for those whose model couldn't be drawn.
            foreach (var c in _scene.Entities.Where(IsCreature))
            {
                var l = (Vector3)c.Prop("Location");
                bool drawn = _scene.PiecesOf(c).Count > 0;
                if (!drawn)
                    Overlay.Children.Add(new Polygon { Points = Footprint(l.X + 0.15f, l.Y + 0.15f, 0.7f, 0.7f), Fill = new SolidColorBrush(Color.FromArgb(0xB0, 0xD0, 0x30, 0x30)), Stroke = Brushes.White, StrokeThickness = 1 });
                if (OverlaysBox.IsChecked == true || !drawn)
                    Label(c.Get("E2:N") as string ?? "creature", l.X, l.Y, -30, drawn ? -110 : -18, Brushes.White, 14, true);
            }
            DrawProblems();
            DrawSelection();
            _hover = new Polygon { Stroke = Brushes.White, StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
            Overlay.Children.Add(_hover);
            _rubberBand = new Polygon { Stroke = Brushes.LightGreen, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 2 }, Visibility = Visibility.Collapsed };
            Overlay.Children.Add(_rubberBand);
        }

        private void DrawSelection()
        {
            if (_selected == null) return;
            if (IsTrigger(_selected))
            {
                var p = (XPoint)_selected.Prop("Location");
                var s = _selected.Prop("Size");
                Overlay.Children.Add(new Polygon { Points = Footprint(p.X, p.Y, s.Get<int>("W"), s.Get<int>("H")), Stroke = Brushes.Cyan, StrokeThickness = 3 });
            }
            else if (IsWaypoint(_selected))
            {
                var l = (Vector3)_selected.Prop("Location");
                Overlay.Children.Add(new Polygon { Points = Footprint(l.X, l.Y, 1, 1), Stroke = Brushes.Cyan, StrokeThickness = 3 });
            }
            else
            {
                var l = (Vector3)_selected.Prop("Location");
                var s = (Vector3)_selected.Prop("Size");
                Overlay.Children.Add(new Polygon { Points = Footprint(l.X, l.Y, Math.Max(1, s.X), Math.Max(1, s.Y)), Stroke = Brushes.Cyan, StrokeThickness = 2 });
                DrawPatrol(_selected);
                var b = _scene.BoundsOf(_selected);
                if (!b.IsEmpty)
                {
                    var r = new Rectangle { Width = b.Width, Height = b.Height, Stroke = Brushes.Cyan, StrokeDashArray = new DoubleCollection { 4, 3 }, StrokeThickness = 1.5 };
                    Canvas.SetLeft(r, b.X); Canvas.SetTop(r, b.Y);
                    Overlay.Children.Add(r);
                }
            }
        }

        // ================= Mouse =================

        private (int X, int Y) TileAt(MouseEventArgs e, out Point p)
        {
            p = e.GetPosition(MapImage);
            return _scene.TileAt(p.X, p.Y);
        }

        private void OnMapMouseMove(object sender, MouseEventArgs e)
        {
            if (_scene == null || _busy) return;
            if (_panStart != null)
            {
                var now = e.GetPosition(MapScroll);
                MapScroll.ScrollToHorizontalOffset(_panOffset.X - (now.X - _panStart.Value.X));
                MapScroll.ScrollToVerticalOffset(_panOffset.Y - (now.Y - _panStart.Value.Y));
                return;
            }
            var tile = TileAt(e, out _);
            if (_hover != null)
            {
                var area = PlaceTool.IsChecked == true ? (PaletteList.SelectedItem as PaletteItem)?.Blueprint.Area : null;
                _hover.Points = area == null ? Footprint(tile.X, tile.Y, 1, 1) : Footprint(tile.X, tile.Y, area.GetLength(0), area.GetLength(1));
                _hover.Visibility = InArea(tile) ? Visibility.Visible : Visibility.Collapsed;
            }
            StatusTile.Text = InArea(tile) ? $"tile {tile.X}, {tile.Y}" : "outside the area";
            if (_lastTile == tile) return;
            _lastTile = tile;
            MoveViewFocus(InArea(tile) ? tile : ((int, int)?)null);
            if (e.LeftButton != MouseButtonState.Pressed) return;
            if (_dragStart != null && (ExitTool.IsChecked == true || TriggerTool.IsChecked == true))
            {
                var (x, y, w, h) = Rect(_dragStart.Value, tile);
                _rubberBand.Points = Footprint(x, y, w, h);
                _rubberBand.Visibility = Visibility.Visible;
            }
            else if (_dragging && _selected != null && InArea(tile))
            {
                if (IsWaypoint(_selected))
                    SetWaypoint(_selected, (string)_selected.Prop("Name"), new Vector3(tile.X, tile.Y, ((Vector3)_selected.Prop("Location")).Z), _selected.Prop("Direction").ToString());
                else if (!IsTrigger(_selected))
                    MoveEntity(_selected, new Vector3(tile.X, tile.Y, ((Vector3)_selected.Prop("Location")).Z));
                _dragMoved = true;
            }
            else if (_painting && PlaceTool.IsChecked == true)
                PlaceAt(tile, dragging: true);
            else if (_painting && EraseTool.IsChecked == true)
                EraseAt(e);
        }

        private void OnMapLeftDown(object sender, MouseButtonEventArgs e)
        {
            if (_scene == null || _busy) return;
            InputLayer.CaptureMouse();
            var tile = TileAt(e, out var p);
            _lastTile = tile;
            if (PlaceTool.IsChecked == true)
            {
                _painting = true;
                _undo.Begin("painting");
                PlaceAt(tile);
            }
            else if (EraseTool.IsChecked == true)
            {
                _painting = true;
                _undo.Begin("erasing");
                EraseAt(e);
            }
            else if (ExitTool.IsChecked == true || TriggerTool.IsChecked == true)
            {
                _dragStart = tile;
                _rubberBand.Points = Footprint(tile.X, tile.Y, 1, 1);
                _rubberBand.Visibility = Visibility.Visible;
            }
            else if (WaypointTool.IsChecked == true)
            {
                if (InArea(tile)) AddWaypointAt(tile);
            }
            else
            {
                var hit = (Keyboard.Modifiers & ModifierKeys.Alt) != 0 ? PickMarker(tile) : PickThrough(p);
                Select(hit);
                _dragging = hit != null && !IsTrigger(hit) && (IsWaypoint(hit) || !(bool)hit.Prop("IsFloor"));
                if (_dragging) _undo.Begin("moving");
                ShowTile(tile);
            }
        }

        private void OnMapLeftUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragStart != null && _scene != null)
            {
                var end = TileAt(e, out _);
                var (x, y, w, h) = Rect(_dragStart.Value, end);
                _dragStart = null;
                _rubberBand.Visibility = Visibility.Collapsed;
                if (TriggerTool.IsChecked == true) AddScriptTrigger(x, y, w, h);
                else AddExit(x, y, w, h);
            }
            if (_painting || _dragging) _undo.End();
            _painting = _dragging = false;
            EndPick();
            InputLayer.ReleaseMouseCapture();
            UpdateUndoButtons();
        }

        private (int X, int Y, int W, int H) Rect((int X, int Y) a, (int X, int Y) b)
        {
            int x0 = Math.Max(0, Math.Min(a.X, b.X)), y0 = Math.Max(0, Math.Min(a.Y, b.Y));
            int x1 = Math.Min(_scene.TilesWide - 1, Math.Max(a.X, b.X)), y1 = Math.Min(_scene.TilesHigh - 1, Math.Max(a.Y, b.Y));
            return (x0, y0, Math.Max(1, x1 - x0 + 1), Math.Max(1, y1 - y0 + 1));
        }

        private void OnMapLeave(object sender, MouseEventArgs e)
        {
            if (_hover != null) _hover.Visibility = Visibility.Collapsed;
        }

        private void OnPanStart(object sender, MouseButtonEventArgs e)
        {
            _panStart = e.GetPosition(MapScroll);
            _panOffset = new Point(MapScroll.HorizontalOffset, MapScroll.VerticalOffset);
            InputLayer.CaptureMouse();
        }

        private void OnPanEnd(object sender, MouseButtonEventArgs e)
        {
            _panStart = null;
            InputLayer.ReleaseMouseCapture();
        }

        private bool InArea((int X, int Y) t) => _scene != null && t.X >= 0 && t.Y >= 0 && t.X < _scene.TilesWide && t.Y < _scene.TilesHigh;

        /// <summary>A creature on the tile under the point, else the topmost visible sprite, preferring anything over floors.</summary>
        private object PickAt(Point p)
        {
            var tile = _scene.TileAt(p.X, p.Y);
            return Entities.At(_scene.Entities, tile.X, tile.Y).FirstOrDefault(x => IsCreature(x) && ViewOpacity(x, SceneKind.Creature) >= 0.5f)
                ?? _scene.HitTest((int)p.X, (int)p.Y, x => !(bool)x.Prop("IsFloor")) ?? _scene.HitTest((int)p.X, (int)p.Y);
        }

        /// <summary>The waypoints on a tile and the exits and triggers covering it.</summary>
        private List<object> MarkersAt((int X, int Y) tile)
            => _doc.Waypoints(_area).Where(w => { var l = (Vector3)w.Prop("Location"); return (int)l.X == tile.X && (int)l.Y == tile.Y; })
                .Concat(_area.Prop("Triggers").Items().Where(t =>
                {
                    var p = (XPoint)t.Prop("Location"); var s = t.Prop("Size");
                    return tile.X >= p.X && tile.Y >= p.Y && tile.X < p.X + s.Get<int>("W") && tile.Y < p.Y + s.Get<int>("H");
                })).ToList();

        /// <summary>A waypoint on the tile, else a trigger covering it (cycling through several on repeated Alt+clicks).</summary>
        private object PickMarker((int X, int Y) tile)
        {
            var markers = MarkersAt(tile);
            if (markers.Count == 0) return null;
            int i = markers.IndexOf(_selected);
            return markers[(i + 1) % markers.Count];
        }

        private bool IsCreature(object entity)
        {
            var creature = _game.TypeForTag("CEA");
            return entity.Prop("Aspects").Items().Any(a => creature.IsInstanceOfType(a));
        }

        private bool IsTrigger(object o) => o != null && _game.TypeForTag("T").IsInstanceOfType(o);
        private bool IsWaypoint(object o) => o != null && _game.TypeForTag("W").IsInstanceOfType(o);
        private bool IsWall(object entity) => entity.Prop("Aspects").Items().Any(a => _game.TypeForTag("WEA").IsInstanceOfType(a));

        // ================= Entity edits (each records its undo) =================

        private void SceneAdd(object e) => CopyToBitmap(_scene.Add(e));
        private void SceneRemove(object e) => CopyToBitmap(_scene.Remove(e));
        private void SceneUpdate(object e) => CopyToBitmap(_scene.Update(e));

        /// <summary>Lets walls at and next to the given tiles pick their frames again.</summary>
        private void Reconnect(IEnumerable<Vector3> spots)
        {
            if (ConnectWallsBox.IsChecked != true) return;
            var all = _area.Prop("Entities").Items().ToList();
            var walls = spots.SelectMany(l => Entities.At(all, (int)l.X, (int)l.Y)).Where(IsWall).Distinct().ToList();
            // ConnectWalls also takes in the neighbours of these walls; spots without a wall anymore still need their neighbours.
            var neighbours = spots.SelectMany(l => new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.SelectMany(d => Entities.At(all, (int)l.X + d.Item1, (int)l.Y + d.Item2)))
                .Where(IsWall).Distinct();
            var changed = walls.Concat(neighbours).Distinct().ToList();
            if (changed.Count == 0) return;
            foreach (var w in _doc.ConnectWalls(_area, changed))
                SceneUpdate(w);
        }

        private static Vector3 Spot(object entity) => (Vector3)entity.Prop("Location");

        private void Changed()
        {
            UpdateTitle();
            UpdateUndoButtons();
            CheckSoon();
        }

        private static readonly Random Variants = new Random();

        /// <summary>
        /// Paints the picked palette item at a tile. An area floor (from the asset studio) goes down whole, its top-left tile
        /// here, each tile with its own part of the picture (only on the click, not while dragging). With Mix floors, other
        /// floors get one of their variants at random.
        /// </summary>
        private void PlaceAt((int X, int Y) tile, bool dragging = false)
        {
            if (!(PaletteList.SelectedItem is PaletteItem picked)) { Status.Text = "Pick something in the Palette tab first."; LeftTabs.SelectedIndex = 0; return; }
            var bp = picked.Blueprint;
            if (bp.Area != null)
            {
                if (dragging) return;
                int placed = 0;
                for (int y = 0; y < bp.Area.GetLength(1); y++)
                    for (int x = 0; x < bp.Area.GetLength(0); x++)
                        if (bp.Area[x, y] && InArea((tile.X + x, tile.Y + y)))
                        {
                            PlaceOne(bp, (tile.X + x, tile.Y + y), new XPoint(x, y));
                            placed++;
                        }
                Status.Text = $"Placed {bp.Name}: {placed} floor tiles from tile {tile.X}, {tile.Y}.";
                return;
            }
            XPoint? frame = null;
            if (bp.Template == "TrT" && MixFloorsBox.IsChecked == true && _renderer.Sprites.Model(bp.Model) is SpriteModel m)
            {
                int n = Variants.Next((m.Frames.X + 1) * (m.Frames.Y + 1));
                frame = new XPoint(n % (m.Frames.X + 1), n / (m.Frames.X + 1));
            }
            PlaceOne(bp, tile, frame);
        }

        private void PlaceOne(Blueprint bp, (int X, int Y) tile, XPoint? frame)
        {
            if (!InArea(tile)) return;
            try
            {
                var entity = _doc.Place(_area, _blueprints, bp, new Vector3(tile.X, tile.Y, 0));
                if (frame != null) SpriteAspect(entity)?.Set("SEA:F", frame.Value);
                bool toLayer = _doc.IsLayerEntity(_area, entity);
                var replaced = new List<object>();
                if ((bool)entity.Prop("IsFloor"))
                {
                    // Painting a floor replaces the floor already on the tile.
                    foreach (var old in Entities.At(_scene.Entities.ToList(), tile.X, tile.Y).Where(x => x != entity && (bool)x.Prop("IsFloor") && !_doc.IsLayerEntity(_area, x)).ToList())
                    {
                        _doc.Delete(_area, old);
                        SceneRemove(old);
                        replaced.Add(old);
                    }
                }
                SceneAdd(entity);
                var spot = Spot(entity);
                Reconnect(new[] { spot });
                _undo.Add($"placing {bp.Name}",
                    undo: () =>
                    {
                        _doc.Delete(_area, entity); SceneRemove(entity);
                        foreach (var old in replaced) { _doc.Restore(_area, old, false); SceneAdd(old); }
                        Reconnect(new[] { spot });
                        if (_selected == entity) _selected = null;
                    },
                    redo: () =>
                    {
                        foreach (var old in replaced) { _doc.Delete(_area, old); SceneRemove(old); }
                        _doc.Restore(_area, entity, toLayer); SceneAdd(entity);
                        Reconnect(new[] { spot });
                    });
                Select(entity);
                Changed();
            }
            catch (Exception ex)
            {
                _painting = false;
                Status.Text = $"Could not place {bp.Path}: {ex.Message}";
            }
        }

        private void EraseAt(MouseEventArgs e)
        {
            var hit = PickAt(e.GetPosition(MapImage));
            if (hit != null) DeleteEntity(hit);
        }

        private void DeleteEntity(object entity)
        {
            if (entity == _selected) Select(null);
            bool toLayer = _doc.IsLayerEntity(_area, entity);
            var spot = Spot(entity);
            _doc.Delete(_area, entity);
            SceneRemove(entity);
            Reconnect(new[] { spot });
            _undo.Add("deleting",
                undo: () => { _doc.Restore(_area, entity, toLayer); SceneAdd(entity); Reconnect(new[] { spot }); },
                redo: () => { _doc.Delete(_area, entity); SceneRemove(entity); Reconnect(new[] { spot }); if (_selected == entity) _selected = null; });
            Changed();
        }

        private void MoveEntity(object entity, Vector3 to)
        {
            var from = Spot(entity);
            if (from == to) return;
            void Apply(Vector3 a, Vector3 b)
            {
                _doc.Move(_area, entity, b);
                SceneUpdate(entity);
                if (IsWall(entity)) Reconnect(new[] { a, b });
            }
            Apply(from, to);
            _undo.Add("moving", undo: () => Apply(to, from), redo: () => Apply(from, to));
            Select(entity);
            Changed();
        }

        private void SetFrame(object entity, XPoint frame)
        {
            var aspect = SpriteAspect(entity);
            if (aspect == null) return;
            var old = (XPoint)aspect.Get("SEA:F");
            void Apply(XPoint f) { aspect.Set("SEA:F", f); _doc.Touch(_area, entity); SceneUpdate(entity); }
            Apply(frame);
            _undo.Add("changing the frame", undo: () => Apply(old), redo: () => Apply(frame));
            Select(entity);
            Changed();
        }

        private void RenameEntity(object entity, string name)
        {
            var old = entity.Get("E2:N") as string;
            void Apply(string n) { entity.Set("E2:N", string.IsNullOrEmpty(n) ? null : n); _doc.Touch(_area, entity); }
            Apply(name);
            _undo.Add("renaming", undo: () => Apply(old), redo: () => Apply(name));
            Select(entity);
            Changed();
        }

        private void StepFrame(int delta)
        {
            var aspect = _selected == null ? null : SpriteAspect(_selected);
            if (aspect == null) return;
            var f = (XPoint)aspect.Get("SEA:F");
            var model = _scene.PiecesOf(_selected).FirstOrDefault()?.Model;
            int count = model == null ? int.MaxValue : model.Frames.X + 1;
            SetFrame(_selected, new XPoint(((f.X + delta) % count + count) % count, f.Y));
        }

        // ================= Trigger and waypoint edits =================

        private string UniqueTriggerName(string prefix)
        {
            var names = new HashSet<string>(_area.Prop("Triggers").Items().Select(t => (string)t.Prop("Name")), StringComparer.OrdinalIgnoreCase);
            for (int i = 1; ; i++) if (!names.Contains(prefix + i)) return prefix + i;
        }

        private string UniqueWaypointName(string prefix)
        {
            var names = new HashSet<string>(_doc.Zone.Prop("Waypoints").Items().Select(w => (string)w.Prop("Name")), StringComparer.OrdinalIgnoreCase);
            for (int i = 1; ; i++) if (!names.Contains(prefix + i)) return prefix + i;
        }

        private void AddExit(int x, int y, int w, int h)
        {
            var trigger = _doc.AddExit(_area, UniqueTriggerName("Exit"), new XPoint(x, y), w, h, "", "");
            _undo.Add("adding an exit",
                undo: () => { _doc.DeleteTrigger(_area, trigger); if (_selected == trigger) _selected = null; },
                redo: () => _doc.RestoreTrigger(_area, trigger));
            RefreshMarkers();
            Select(trigger);
            Changed();
            Status.Text = $"Exit {trigger.Prop("Name")} at {x},{y} ({w}×{h}). Choose the zone and waypoint it leads to in the inspector, then Apply.";
            ExitZone.Focus();
        }

        private void SetTriggerBounds(object trigger, XPoint location, int w, int h)
        {
            var oldLocation = (XPoint)trigger.Prop("Location");
            var oldSize = trigger.Prop("Size");
            int ow = oldSize.Get<int>("W"), oh = oldSize.Get<int>("H");
            w = Math.Max(1, w); h = Math.Max(1, h);
            location = new XPoint(Math.Max(0, Math.Min(_scene.TilesWide - w, location.X)), Math.Max(0, Math.Min(_scene.TilesHigh - h, location.Y)));
            if (location == oldLocation && w == ow && h == oh) return;
            Apply(location, w, h);
            _undo.Add("moving a trigger", undo: () => Apply(oldLocation, ow, oh), redo: () => Apply(location, w, h));
            Changed();

            void Apply(XPoint l, int ww, int hh) => _doc.SetTriggerBounds(trigger, l, ww, hh);
        }

        private void SetTriggerName(object trigger, string name)
        {
            var old = (string)trigger.Prop("Name");
            if (old == name || string.IsNullOrWhiteSpace(name)) return;
            _doc.SetTriggerName(trigger, name);
            _undo.Add("renaming a trigger", undo: () => _doc.SetTriggerName(trigger, old), redo: () => _doc.SetTriggerName(trigger, name));
            AfterMarkerEdit();
        }

        private void SetExitDestination(object trigger, string zone, string waypoint)
        {
            var (oldZone, oldWaypoint) = _doc.ExitDestination(trigger);
            if (oldZone == zone && oldWaypoint == waypoint) return;
            _doc.SetExitDestination(trigger, zone, waypoint);
            _undo.Add("changing an exit", undo: () => _doc.SetExitDestination(trigger, oldZone, oldWaypoint), redo: () => _doc.SetExitDestination(trigger, zone, waypoint));
            AfterMarkerEdit();
            var known = _catalog.Any(z => string.Equals(z.Name, zone, StringComparison.OrdinalIgnoreCase));
            Status.Text = known ? $"Exit {trigger.Prop("Name")} leads to {zone} / {waypoint}." : $"Warning: no zone named {zone} in the game or the campaign.";
        }

        private void DeleteTrigger(object trigger)
        {
            _selected = null;
            _doc.DeleteTrigger(_area, trigger);
            _undo.Add("deleting a trigger", undo: () => _doc.RestoreTrigger(_area, trigger), redo: () => _doc.DeleteTrigger(_area, trigger));
            AfterMarkerEdit();
        }

        private void AddWaypointAt((int X, int Y) tile)
        {
            var waypoint = _doc.AddWaypoint(_area, UniqueWaypointName("Waypoint"), new Vector3(tile.X, tile.Y, 0), "South");
            _undo.Add("adding a waypoint",
                undo: () => { _doc.DeleteWaypoint(waypoint); if (_selected == waypoint) _selected = null; },
                redo: () => _doc.RestoreWaypoint(waypoint));
            _selected = waypoint;
            AfterMarkerEdit();
            WaypointName.Focus();
            WaypointName.SelectAll();
        }

        private void SetWaypoint(object waypoint, string name, Vector3 location, string direction)
        {
            var old = ((string)waypoint.Prop("Name"), (Vector3)waypoint.Prop("Location"), waypoint.Prop("Direction").ToString());
            if (old == (name, location, direction) || string.IsNullOrWhiteSpace(name)) return;
            _doc.SetWaypoint(waypoint, name, location, direction);
            _undo.Add("changing a waypoint", undo: () => _doc.SetWaypoint(waypoint, old.Item1, old.Item2, old.Item3), redo: () => _doc.SetWaypoint(waypoint, name, location, direction));
            AfterMarkerEdit();
        }

        private void DeleteWaypoint(object waypoint)
        {
            _selected = null;
            _doc.DeleteWaypoint(waypoint);
            _undo.Add("deleting a waypoint", undo: () => _doc.RestoreWaypoint(waypoint), redo: () => _doc.DeleteWaypoint(waypoint));
            AfterMarkerEdit();
        }

        private void AfterMarkerEdit()
        {
            RefreshMarkers();
            RefreshSelection();
            Changed();
        }

        private void DeleteSelected()
        {
            if (_selected == null) return;
            if (IsTrigger(_selected)) DeleteTrigger(_selected);
            else if (IsWaypoint(_selected)) DeleteWaypoint(_selected);
            else DeleteEntity(_selected);
        }

        private void OnDelete(object sender, RoutedEventArgs e) => DeleteSelected();

        private void OnUndo(object sender, RoutedEventArgs e) => Undo();
        private void OnRedo(object sender, RoutedEventArgs e) => Redo();

        private void Undo()
        {
            if (_busy || !_undo.CanUndo) return;
            var name = _undo.UndoName;
            _undo.Undo();
            AfterMarkerEdit();
            Status.Text = $"Undid {name}.";
        }

        private void Redo()
        {
            if (_busy || !_undo.CanRedo) return;
            var name = _undo.RedoName;
            _undo.Redo();
            AfterMarkerEdit();
            Status.Text = $"Redid {name}.";
        }

        // ================= Keyboard and fields =================

        private void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (ctrl && e.Key == Key.S) { Save(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.O) { OnOpenZone(null, null); e.Handled = true; return; }
            if (e.Key == Key.F1) { HelpWindow.Show(this); e.Handled = true; return; }
            if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox || _busy || _scene == null) return;
            if (ctrl && e.Key == Key.Z) { Undo(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.Y) { Redo(); e.Handled = true; return; }
            (int dx, int dy)? arrow = e.Key == Key.Up ? (0, -1) : e.Key == Key.Down ? (0, 1) : e.Key == Key.Left ? (-1, 0) : e.Key == Key.Right ? (1, 0) : ((int, int)?)null;
            bool entity = _selected != null && !IsTrigger(_selected) && !IsWaypoint(_selected);
            switch (e.Key)
            {
                case Key.S: SelectTool.IsChecked = true; break;
                case Key.P: PlaceTool.IsChecked = true; break;
                case Key.E: EraseTool.IsChecked = true; break;
                case Key.X: ExitTool.IsChecked = true; break;
                case Key.T: TriggerTool.IsChecked = true; break;
                case Key.W: WaypointTool.IsChecked = true; break;
                case Key.V: CycleWallView(); break;
                case Key.Delete: DeleteSelected(); break;
                case Key.Escape: Select(null); if (PaletteList.SelectedItem != null) PutDownPalette(); break;
                case Key.F when entity: StepFrame(shift ? -1 : 1); break;
                case Key.PageUp when entity: MoveEntity(_selected, Spot(_selected) + new Vector3(0, 0, 1)); break;
                case Key.PageDown when entity: MoveEntity(_selected, Spot(_selected) + new Vector3(0, 0, -1)); break;
                default:
                    if (arrow == null || _selected == null) return;
                    var (dx, dy) = arrow.Value;
                    if (IsTrigger(_selected))
                    {
                        var p = (XPoint)_selected.Prop("Location"); var s = _selected.Prop("Size");
                        if (shift) SetTriggerBounds(_selected, p, s.Get<int>("W") + dx, s.Get<int>("H") + dy);
                        else SetTriggerBounds(_selected, new XPoint(p.X + dx, p.Y + dy), s.Get<int>("W"), s.Get<int>("H"));
                        AfterMarkerEdit();
                    }
                    else if (IsWaypoint(_selected))
                        SetWaypoint(_selected, (string)_selected.Prop("Name"), (Vector3)_selected.Prop("Location") + new Vector3(dx, dy, 0), _selected.Prop("Direction").ToString());
                    else
                        MoveEntity(_selected, Spot(_selected) + new Vector3(dx, dy, 0));
                    break;
            }
            e.Handled = true;
        }

        private static float F(TextBox b) => float.Parse(b.Text, CultureInfo.InvariantCulture);
        private static int I(TextBox b) => int.Parse(b.Text, CultureInfo.InvariantCulture);

        private void OnFieldKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || _selected == null) return;
            e.Handled = true;
            try
            {
                if (sender == NameBox) RenameEntity(_selected, NameBox.Text);
                else if (sender == FrameX || sender == FrameY) SetFrame(_selected, new XPoint(I(FrameX), I(FrameY)));
                else MoveEntity(_selected, new Vector3(F(LocX), F(LocY), F(LocZ)));
            }
            catch (FormatException) { Status.Text = "Not a number."; }
        }

        private void OnTriggerKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || !IsTrigger(_selected)) return;
            e.Handled = true;
            try
            {
                if (sender == TriggerName) SetTriggerName(_selected, TriggerName.Text.Trim());
                else { SetTriggerBounds(_selected, new XPoint(I(TriggerX), I(TriggerY)), I(TriggerW), I(TriggerH)); AfterMarkerEdit(); }
            }
            catch (FormatException) { Status.Text = "Not a number."; }
        }

        private void OnWaypointKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || !IsWaypoint(_selected)) return;
            e.Handled = true;
            try { SetWaypoint(_selected, WaypointName.Text.Trim(), new Vector3(F(WaypointX), F(WaypointY), F(WaypointZ)), (string)WaypointDirection.SelectedItem); }
            catch (FormatException) { Status.Text = "Not a number."; }
        }

        private bool _filling;

        private void OnWaypointDirection(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || !IsWaypoint(_selected) || WaypointDirection.SelectedItem == null) return;
            SetWaypoint(_selected, (string)_selected.Prop("Name"), (Vector3)_selected.Prop("Location"), (string)WaypointDirection.SelectedItem);
        }

        private async void OnExitZoneChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling) return;
            await LoadExitWaypoints(ExitZone.SelectedItem as string ?? ExitZone.Text);
        }

        private async void OnExitZoneLostFocus(object sender, RoutedEventArgs e)
        {
            if (_filling) return;
            await LoadExitWaypoints(ExitZone.Text);
        }

        private string _waypointsFor;

        /// <summary>Fills the waypoint list with the destination zone's waypoints (read from its file).</summary>
        private async Task LoadExitWaypoints(string zone)
        {
            if (string.IsNullOrWhiteSpace(zone) || zone == _waypointsFor) return;
            _waypointsFor = zone;
            var entry = _catalog.FirstOrDefault(z => string.Equals(z.Name, zone, StringComparison.OrdinalIgnoreCase));
            bool self = string.Equals(zone, _doc.Name, StringComparison.OrdinalIgnoreCase);
            if (entry == null && !self) { ExitWaypoint.ItemsSource = null; return; }
            var current = ExitWaypoint.Text;
            var names = self ? _doc.Zone.Prop("Waypoints").Items().Select(w => (string)w.Prop("Name")).Where(n => !IsGeneratedName(n)).ToList()
                : await Task.Run(() => ZoneDocument.WaypointNames(_game, entry));
            if (_waypointsFor != zone) return;
            ExitWaypoint.ItemsSource = names;
            ExitWaypoint.Text = names.Contains(current) ? current : names.FirstOrDefault(n => n.StartsWith("From", StringComparison.OrdinalIgnoreCase)) ?? names.FirstOrDefault() ?? "";
        }

        private void OnExitApply(object sender, RoutedEventArgs e)
        {
            if (!IsTrigger(_selected) || !_doc.IsExit(_selected)) return;
            SetExitDestination(_selected, ExitZone.Text.Trim(), ExitWaypoint.Text.Trim());
        }

        // ================= Selection and inspector =================

        private void Select(object o)
        {
            _selected = o;
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            var o = _selected;
            // An undo may have removed the selected thing.
            if (o != null && ((IsTrigger(o) && !_area.Prop("Triggers").Items().Contains(o)) || (IsWaypoint(o) && !_doc.Zone.Prop("Waypoints").Items().Contains(o))
                || (!IsTrigger(o) && !IsWaypoint(o) && !_scene.Entities.Contains(o))))
                o = _selected = null;
            _filling = true;
            EntityPanel.Visibility = TriggerPanel.Visibility = WaypointPanel.Visibility = Visibility.Collapsed;
            DeleteButton.IsEnabled = o != null;
            SetKind(o);
            if (o == null)
            {
                SelectionTitle.Text = "Click something on the map with the Select tool.";
            }
            else if (IsTrigger(o))
            {
                TriggerPanel.Visibility = Visibility.Visible;
                var p = (XPoint)o.Prop("Location"); var s = o.Prop("Size");
                bool exit = _doc.IsExit(o);
                SelectionTitle.Text = (string)o.Prop("Name");
                TriggerName.Text = (string)o.Prop("Name");
                TriggerX.Text = p.X.ToString(); TriggerY.Text = p.Y.ToString();
                TriggerW.Text = s.Get<int>("W").ToString(); TriggerH.Text = s.Get<int>("H").ToString();
                ExitFields.Visibility = exit ? Visibility.Visible : Visibility.Collapsed;
                FillScript(o);
                bool described = !exit && _script == null;
                TriggerInfoPanel.Visibility = described ? Visibility.Visible : Visibility.Collapsed;
                TriggerInfo.Text = described ? TriggerWords(o) : "";
                FillGuard(o);
                if (exit)
                {
                    var (zone, waypoint) = _doc.ExitDestination(o);
                    ExitZone.Text = zone ?? "";
                    ExitWaypoint.Text = waypoint ?? "";
                    _waypointsFor = null;
                    _ = LoadExitWaypoints(zone);
                }
            }
            else if (IsWaypoint(o))
            {
                WaypointPanel.Visibility = Visibility.Visible;
                var l = (Vector3)o.Prop("Location");
                SelectionTitle.Text = (string)o.Prop("Name");
                WaypointName.Text = (string)o.Prop("Name");
                WaypointX.Text = l.X.ToString(CultureInfo.InvariantCulture);
                WaypointY.Text = l.Y.ToString(CultureInfo.InvariantCulture);
                WaypointZ.Text = l.Z.ToString(CultureInfo.InvariantCulture);
                WaypointDirection.SelectedItem = o.Prop("Direction").ToString();
                WaypointInfo.Text = WaypointWords(o);
            }
            else
            {
                EntityPanel.Visibility = Visibility.Visible;
                var l = Spot(o);
                SelectionTitle.Text = Describe(o);
                NameBox.Text = o.Get("E2:N") as string ?? "";
                LocX.Text = l.X.ToString(CultureInfo.InvariantCulture);
                LocY.Text = l.Y.ToString(CultureInfo.InvariantCulture);
                LocZ.Text = l.Z.ToString(CultureInfo.InvariantCulture);
                var aspect = SpriteAspect(o);
                var f = aspect != null ? (XPoint)aspect.Get("SEA:F") : default;
                FrameX.Text = aspect != null ? f.X.ToString() : "";
                FrameY.Text = aspect != null ? f.Y.ToString() : "";
                SelectionDetails.Text = Details(o, out var unnamed);
                SelectionDetails.ToolTip = unnamed.Count == 0 ? null : "The game's codes for the parts without words: " + string.Join(", ", unnamed);
                FillObject(o);
            }
            _filling = false;
            MarkerList.SelectionChanged -= OnMarkerSelected;
            MarkerList.SelectedItem = (MarkerList.ItemsSource as List<ListItem>)?.FirstOrDefault(i => i.Value == o);
            MarkerList.SelectionChanged += OnMarkerSelected;
            UpdateTitle();
            RedrawOverlay();
        }

        private void ShowTile((int X, int Y) tile)
        {
            TileList.SelectionChanged -= OnTileListSelected;
            TileList.ItemsSource = InArea(tile)
                ? Entities.At(_scene.Entities, tile.X, tile.Y).Select(x => new ListItem { Value = x, Title = Describe(x) }).ToList()
                : null;
            TileList.SelectedItem = (TileList.ItemsSource as List<ListItem>)?.FirstOrDefault(i => i.Value == _selected);
            TileList.SelectionChanged += OnTileListSelected;

            // Exits, triggers and waypoints there: the map click picks things with a picture, these are picked here (or Alt+click).
            TileMarkerList.SelectionChanged -= OnTileListSelected;
            var markers = InArea(tile) ? MarkersAt(tile).Select(m => new ListItem { Value = m, Title = MarkerTitle(m) }).ToList() : new List<ListItem>();
            TileMarkerList.ItemsSource = markers;
            TileMarkerList.SelectedItem = markers.FirstOrDefault(i => i.Value == _selected);
            TileMarkerList.SelectionChanged += OnTileListSelected;
            TileMarkerTitle.Text = InArea(tile) ? $"MARKERS ON TILE {tile.X},{tile.Y}" : "MARKERS ON THIS TILE";
            TileMarkerNone.Visibility = markers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TileMarkerList.Visibility = markers.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>A marker in one line: "exit to_cc21 → cc21 / FromEast", "trigger GuardedBurglar1 · guarded area", "waypoint pb1".</summary>
        private string MarkerTitle(object m)
        {
            if (IsWaypoint(m)) return IsGeneratedName((string)m.Prop("Name")) ? "waypoint (an unnamed patrol point)" : $"waypoint {m.Prop("Name")}";
            if (_doc.IsExit(m))
            {
                var (zone, waypoint) = _doc.ExitDestination(m);
                return $"exit {m.Prop("Name")} → {(string.IsNullOrEmpty(zone) ? "(no destination)" : $"{zone} / {waypoint}")}";
            }
            return $"trigger {ShortName((string)m.Prop("Name"))} · {(_triggers.IsScriptTrigger(m) ? "runs jobs" : TriggerKind(m))}";
        }

        private void OnTileListSelected(object sender, SelectionChangedEventArgs e)
        {
            if ((sender as ListBox)?.SelectedItem is ListItem item) Select(item.Value);
        }

        /// <summary>Lists the area's triggers and the zone's named waypoints.</summary>
        private void RefreshMarkers()
        {
            if (_doc == null || _area == null) return;
            var items = new List<ListItem>();
            foreach (var t in _area.Prop("Triggers").Items())
            {
                var p = (XPoint)t.Prop("Location"); var s = t.Prop("Size");
                bool exit = _doc.IsExit(t);
                var (zone, waypoint) = exit ? _doc.ExitDestination(t) : (null, null);
                items.Add(new ListItem
                {
                    Value = t,
                    Title = (string)t.Prop("Name"),
                    Subtitle = (exit ? $"exit → {(string.IsNullOrEmpty(zone) ? "(no destination yet)" : $"{zone} / {waypoint}")}" : _triggers.IsScriptTrigger(t) ? "script trigger (runs jobs)" : $"trigger: {TriggerKind(t)}")
                        + $"  ·  tiles {p.X},{p.Y}  {s.Get<int>("W")}×{s.Get<int>("H")}",
                    Brush = (Brush)FindResource(exit ? "ExitBrush" : "TriggerBrush"),
                });
            }
            int unnamed = 0;
            foreach (var w in _doc.Waypoints(_area))
            {
                var name = (string)w.Prop("Name");
                if (IsGeneratedName(name)) { unnamed++; continue; }
                var l = (Vector3)w.Prop("Location");
                items.Add(new ListItem { Value = w, Title = name, Subtitle = $"waypoint  ·  tile {l.X:0.#},{l.Y:0.#}  ·  facing {w.Prop("Direction")}", Brush = (Brush)FindResource("WaypointBrush") });
            }
            MarkerList.SelectionChanged -= OnMarkerSelected;
            MarkerList.ItemsSource = items;
            MarkerList.SelectionChanged += OnMarkerSelected;
            ZoneDetails.Text = $"{_doc.Name}  ({_doc.Entry.Source})\n{_doc.Entry.ZonePath ?? "not saved yet"}" + (unnamed > 0 ? $"\n{unnamed} unnamed waypoints (patrol points) not listed" : "");
            RedrawOverlay();
        }

        private void OnMarkerSelected(object sender, SelectionChangedEventArgs e)
        {
            if (MarkerList.SelectedItem is ListItem item) Select(item.Value);
        }

        private sealed class ListItem
        {
            public object Value { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
            public Brush Brush { get; set; }
            public override string ToString() => Title;
        }

        /// <summary>The inspector's header: what kind of thing is selected, and what it does in the game.</summary>
        private void SetKind(object o)
        {
            string kind, explain;
            Brush brush;
            if (o == null) { kind = "NOTHING SELECTED"; explain = ""; brush = (Brush)FindResource("BorderBrush"); }
            else if (IsTrigger(o) && _doc.IsExit(o))
            {
                kind = "EXIT"; brush = (Brush)FindResource("ExitBrush");
                explain = "When the player steps into this rectangle the game loads the zone below and puts the player on its waypoint.";
            }
            else if (IsTrigger(o))
            {
                bool script = _triggers.IsScriptTrigger(o);
                kind = script ? "SCRIPT TRIGGER · RUNS JOBS" : "TRIGGER · " + TriggerKind(o).ToUpperInvariant(); brush = (Brush)FindResource("TriggerBrush");
                explain = script ? "When someone steps in (or out), it checks its requirements and does its jobs: set variables, start a dialog, start or finish a quest. Jobs from the game's own editor are listed in words and kept."
                    : "Runs game logic when someone is inside it. It was made with the game's own editor: you can move, resize, rename or delete it; what it does is below.";
            }
            else if (IsWaypoint(o))
            {
                kind = "WAYPOINT"; brush = (Brush)FindResource("WaypointBrush");
                explain = "A named spot. It doesn't trigger anything: exits arrive at waypoints, NPCs patrol between them and scripts move people to them.";
            }
            else
            {
                bool layer = _doc.IsLayerEntity(_area, o), marker = IsEditorMarker(o), composite = IsComposite(o);
                kind = marker ? "EDITOR MARKER" : IsCreature(o) ? "NPC / CREATURE" : (bool)o.Prop("IsFloor") ? "FLOOR" : IsWall(o) ? "WALL" : layer ? "OBJECT (LAYER)" : "OBJECT";
                if (composite && !marker) kind += " · COMPOSITE";
                if (!marker && !IsCreature(o) && ObjectKind(o) is string objectKind) kind = objectKind;
                brush = (Brush)FindResource(layer || IsCreature(o) ? "Accent" : "Dim");
                explain = marker ? "The game's editor marks tiles with this, and the game doesn't draw it. Floor\\MetaTiles marks a tile nobody can walk on "
                        + "(formation code 1) that you see through, to what lies below (the building under a bridge) or to black at the map's edge. "
                        + "It shows only with View → Hidden."
                    : layer ? "Lives in the zone's layer (_L1.uzl) with the NPCs, doors and containers: its state is saved per playthrough."
                    : "Part of the zone's fixed scenery (.uz).";
                if (composite && !marker)
                    explain += " A composite: several sprites placed as one thing (building shadows, things on a desk); it moves and erases as one.";
            }
            KindText.Text = kind;
            KindBadge.Background = brush;
            SelectionExplain.Text = explain;
            SelectionExplain.Visibility = explain.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private string Describe(object entity)
        {
            if (IsTrigger(entity)) return $"trigger {entity.Prop("Name")}";
            if (IsWaypoint(entity)) return $"waypoint {entity.Prop("Name")}";
            var name = entity.Get("E2:N") as string;
            var kind = (bool)entity.Prop("IsFloor") ? "floor" : _doc.IsLayerEntity(_area, entity) ? "layer" : "static";
            if (IsEditorMarker(entity)) kind += ", editor marker";
            var l = Spot(entity);
            return $"{(string.IsNullOrEmpty(name) ? Looks(entity) : name)} [{kind}] at {l.X:0.##},{l.Y:0.##},{l.Z:0.##}";
        }

        /// <summary>
        /// What the selected thing is, in words: where it is saved, its size, whether it blocks walking, then each part the editor
        /// can name (picture, character, dialog, merchant, door, owner, lock, contents...). The game's other parts (aspects the
        /// editor has no words for: animation, sound, AI settings...) are only counted; their codes are in the tooltip.
        /// </summary>
        private string Details(object entity, out List<string> unnamed)
        {
            var lines = new List<string>();
            unnamed = new List<string>();
            lines.Add(_doc.IsLayerEntity(_area, entity) ? "Saved in the zone's layer (_L1.uzl): each playthrough keeps its own state of it." : "Saved in the zone itself (.uz).");
            var s = (Vector3)entity.Prop("Size");
            lines.Add($"Size {s.X:0.##} × {s.Y:0.##} tiles" + (s.Z > 0 ? $", {s.Z:0.##} high" : ""));
            var codes = ZoneCheck.FormationCodes(entity);
            lines.Add(codes.Count == 0 ? "Doesn't block walking." : $"{(ZoneCheck.BlocksWalking(codes) ? "Blocks walking" : "Doesn't block walking")} (tile formation codes {string.Join(", ", codes.OrderBy(c => c))}{(codes.Contains(0) ? "; 0 blocks sight" : "")}).");
            // A door's or container's owner, lock, contents and sounds have their own sections above.
            var shownAbove = new PlacedObject(_game, entity).HasSettings ? new HashSet<string> { "PEA", "LEA", "DEA", "CEA3", "GICEA" } : new HashSet<string>();
            foreach (var a in entity.Prop("Aspects").Items())
            {
                var tag = TagOf(a);
                if (shownAbove.Contains(tag)) continue;
                string words;
                try
                {
                    if (IsSpriteAspect(a))
                    {
                        var f = (XPoint)a.Get("SEA:F");
                        words = $"Picture: {a.Get("SEA:M")}, frame {f.X},{f.Y}" + (_renderer.IsEditorMarker(a.Get("SEA:M") as string) ? " (an editor marker: the game doesn't draw it)" : "");
                    }
                    else if (tag == "CEA")
                    {
                        var c = a.Get("CEA:C")?.Get("SAP:V");
                        string faction = null;
                        try { faction = c?.Prop("FactionId") as string; } catch (MissingMemberException) { }
                        words = c == null ? $"Creature, body {a.Get("CEA:M")}"
                            : $"Character: {c.Get("C1:N")}" + (c.Get("C1:I") is string cid && cid.Length > 0 ? $" (id {cid})" : "") + $", level {c.Get("C1:L")}" + (string.IsNullOrEmpty(faction) ? "" : $", faction {faction}") + $"; body {a.Get("CEA:M")}";
                    }
                    else if (tag == "LCAEA") words = a.Get("LCAEA:DM") is string d && d.Length > 0 ? $"Dialog: {d}" : "Doesn't talk (no dialog).";
                    else if (tag == "MEA1") words = $"Merchant: store {a.Get("MEA1:S")}";
                    else
                    {
                        words = AspectWords(a, tag).Trim();
                        if (words.Length > 0) words = char.ToUpperInvariant(words[0]) + words.Substring(1);
                    }
                }
                catch (MissingMemberException) { words = ""; }
                if (string.IsNullOrEmpty(words)) unnamed.Add(tag);
                else lines.Add(words);
            }
            if (unnamed.Count > 0)
                lines.Add($"+ {unnamed.Count} more part{(unnamed.Count > 1 ? "s" : "")} of game data the editor keeps as {(unnamed.Count > 1 ? "they are" : "it is")} (animation, sounds, AI...).");
            return string.Join("\n", lines);
        }

        private object SpriteAspect(object entity) => entity.Prop("Aspects").Items().FirstOrDefault(IsSpriteAspect);

        private static bool IsSpriteAspect(object aspect)
        {
            try { Data.Field(aspect.GetType(), "SEA:M"); return true; }
            catch (MissingMemberException) { return false; }
        }

        private string TagOf(object o)
        {
            var t = o.GetType();
            if (!_tags.TryGetValue(t, out var tag))
                _tags[t] = tag = Data.TagOf(_game, t) ?? t.Name;
            return tag;
        }

        // ================= Palette =================

        private void OnPaletteSearch(object sender, EventArgs e)
        {
            if (PaletteList == null || PaletteSearch == null) return;
            var q = PaletteSearch.Text.Trim();
            var category = PaletteCategories.SelectedItem as string ?? "all";
            PaletteList.ItemsSource = _paletteItems.Where(p => (category == "all" || p.Category == category) && (q.Length == 0
                || Contains(p.Blueprint.Path, q) || Contains(p.Blueprint.Name, q) || Contains(p.Blueprint.Model, q) || Contains(p.Blueprint.SubCategory, q))).ToList();
        }

        /// <summary>Clicking the picked palette item again puts it down.</summary>
        private void OnPaletteClick(object sender, MouseButtonEventArgs e)
        {
            var item = (e.OriginalSource as DependencyObject) is DependencyObject d ? ItemsControl.ContainerFromElement(PaletteList, d) as ListBoxItem : null;
            if (item != null && item.IsSelected)
            {
                PutDownPalette();
                e.Handled = true;
            }
        }

        private void OnPaletteRightClick(object sender, MouseButtonEventArgs e)
        {
            PutDownPalette();
            e.Handled = true;
        }

        private void OnPaletteClear(object sender, RoutedEventArgs e) => PutDownPalette();

        private void PutDownPalette()
        {
            PaletteList.SelectedItem = null;
            PaletteTitle.Text = "Nothing picked";
            PaletteInfo.Text = "Click an item to paint with it. Click it again, right-click or press Esc to put it down.";
            PalettePreview.Source = null;
            PaletteClear.Visibility = Visibility.Collapsed;
            if (PlaceTool.IsChecked == true) SelectTool.IsChecked = true;
            OnToolChanged(null, null);
        }

        /// <summary>The palette picture: the blueprint's sprite, or for NPCs (whose blueprints name a character definition, not a
        /// sprite) the NPC built by the game's template, standing.</summary>
        private BitmapSource Thumbnail(Blueprint bp)
        {
            try
            {
                if (!string.IsNullOrEmpty(bp.Model)) return Preview(bp);
                var picture = _renderer.Preview(_blueprints.Create(bp));
                return picture == null ? null : Crop(picture.Value.Texture, picture.Value.Source);
            }
            catch (Exception) { return null; }
        }

        private static bool Contains(string s, string q) => s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

        private void OnPaletteSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!(PaletteList.SelectedItem is PaletteItem item)) return;
            var bp = item.Blueprint;
            PaletteTitle.Text = item.Title;
            PaletteInfo.Text = $"{bp.Path}\n{PaletteItem.KindOf(bp)}{(string.IsNullOrEmpty(bp.SubCategory) ? "" : " · " + bp.SubCategory)}" +
                (ZoneDocument.LayerTemplates.Contains(bp.Template) ? "\nGoes into the zone's NPC layer." : "");
            PalettePreview.Source = item.Thumbnail ?? Thumbnail(bp);
            PaletteClear.Visibility = Visibility.Visible;
            PlaceTool.IsChecked = true;
            OnToolChanged(null, null);
        }

        private BitmapSource Preview(Blueprint bp)
        {
            var model = _renderer.Sprites.Model(bp.Model);
            var texture = model == null ? null : _renderer.Sprites.Texture(model.Texture);
            if (texture == null) return null;
            return Crop(texture, model.Source(XPoint.Zero));
        }

        private static BitmapSource Crop(Texture texture, XRectangle src)
        {
            int w = Math.Min(src.Width, texture.Width - src.X), h = Math.Min(src.Height, texture.Height - src.Y);
            if (w <= 0 || h <= 0) return null;
            var pixels = new uint[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    uint c = texture.Pixels[(src.Y + y) * texture.Width + src.X + x];
                    pixels[y * w + x] = (c & 0xFF00FF00) | ((c & 0xFF) << 16) | ((c >> 16) & 0xFF); // RGBA → BGRA
                }
            return BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        }
    }
}
