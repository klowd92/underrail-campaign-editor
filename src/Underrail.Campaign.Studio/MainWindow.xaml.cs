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
using System.Windows.Threading;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using XPoint = Microsoft.Xna.Framework.Point;
using XRectangle = Microsoft.Xna.Framework.Rectangle;
using Canvas = System.Windows.Controls.Canvas;

namespace Underrail.Campaign.Studio
{
    /// <summary>
    /// The asset studio: makes a campaign's own palette items (objects, floors, walls) from PNG images or from the game's
    /// sprites, previews them standing in a small zone drawn like the game, and saves them where the map editor and the
    /// campaign plugin find them (see <see cref="CampaignAssets"/>).
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>Shared with the map editor, so both tools work on the same campaign.</summary>
        private static readonly string SettingsFile = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnderrailCampaignEditor", "campaign.txt");

        private static readonly (string Label, int[] Codes, string Explain)[] BlockPresets =
        {
            ("Nothing: people walk through it", new int[0], "Decoration only. Floors, rugs, debris, wall pictures."),
            ("Obstacle: blocks walking", new[] { 1 }, "Like the game's rocks: nobody walks through, but you see and shoot past it."),
            ("Solid: blocks walking and aimed spells", new[] { 1, 2 }, "Like large machines: blocks walking, and spells aimed at a spot can't land on it."),
            ("Wall: blocks walking and sight", new[] { 0, 1, 2, 17 }, "Like the game's walls: blocks walking, sight and the pathfinder."),
            ("Custom (codes below)", null, "Tile formation codes as the game uses them: see Help, What blocks."),
        };

        private GameRuntime _game;
        private SpriteLibrary _sprites;
        private ZoneRenderer _renderer;
        private Blueprints _blueprints;
        private AssetPreview _preview;
        private CampaignAssets _assets;

        private Asset _asset;        // being edited
        private string _savedId;     // null until saved
        private bool _dirty, _filling, _renderQueued;
        private XPoint _frame;
        private Scene _scene;
        private WriteableBitmap _bitmap;
        private double _zoom = 1;
        private Point? _dragStart;
        private Vector2 _dragAnchor;
        /// <summary>Each kind's frames, anchor and blocking as last set for this item, so switching kinds back and forth loses nothing.</summary>
        private readonly Dictionary<AssetKind, (int Columns, int Rows, Vector2 Anchor, List<int> Formation)> _kindSettings
            = new Dictionary<AssetKind, (int, int, Vector2, List<int>)>();
        private DispatcherTimer _animation;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += async (s, e) => await StartAsync();
            PreviewKeyDown += OnKey;
            Closing += OnClosing;
            BlockBox.ItemsSource = BlockPresets.Select(p => p.Label).ToList();
        }

        // ================= Startup and campaign =================

        private async Task StartAsync()
        {
            SetBusy(true, "Loading the game…");
            try
            {
                await Task.Run(() =>
                {
                    _game = GameRuntime.Load(GameRuntime.LocateGame());
                    _sprites = new SpriteLibrary(_game);
                    _renderer = new ZoneRenderer(_game, _sprites);
                    _blueprints = new Blueprints(_game);
                    _ = _blueprints.All;
                });
                _preview = new AssetPreview(_game, _blueprints, _renderer);
                var floors = _blueprints.All.Where(b => b.Template == "TrT").Select(b => b.Path).ToList();
                FloorBox.ItemsSource = floors;
                FloorBox.SelectedItem = floors.FirstOrDefault(f => f.Equals(@"floor\cavelux", StringComparison.OrdinalIgnoreCase)) ?? floors.FirstOrDefault();
                CampaignBox.Text = DefaultCampaign();
                OpenCampaign();
                EmptyText.Text = "Make your own palette items: objects, floors and walls from your pictures, or game sprites with your own name and rules. They show up in the map editor's palette.";
                SetBusy(false, $"Game loaded from {_game.GameDirectory}.");
                // UnderrailAssetStudio.exe picture.png: start with that picture.
                var picture = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(File.Exists);
                if (picture != null && _assets != null) Import(picture);
            }
            catch (Exception ex)
            {
                SetBusy(false, "Could not load the game: " + ex.Message);
                MessageBox.Show(this, ex.ToString(), "Could not load the game", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string CampaignFolder => CampaignBox.Text.Trim();

        private string DefaultCampaign()
        {
            var saved = File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile).Trim() : null;
            if (!string.IsNullOrEmpty(saved) && Directory.Exists(saved)) return saved;
            var root = System.IO.Path.Combine(_game.GameDirectory, "Campaigns");
            var existing = Directory.Exists(root) ? Directory.GetDirectories(root).OrderBy(d => d).FirstOrDefault() : null;
            return existing ?? System.IO.Path.Combine(root, "MyCampaign");
        }

        private void OpenCampaign()
        {
            _assets = string.IsNullOrWhiteSpace(CampaignFolder) ? null : new CampaignAssets(_game, CampaignFolder);
            _sprites.SetCampaigns(_assets == null ? new string[0] : new[] { CampaignFolder });
            Items.UseCampaigns(_game, _assets == null ? new string[0] : new[] { CampaignFolder });
            GameModelBox.ItemsSource = _sprites.ModelNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            StatusCampaign.Text = "Campaign: " + (_assets?.Campaign ?? "none");
            RefreshList(null);
            Edit(null, null);
        }

        private void OnCampaignChanged(object sender, RoutedEventArgs e)
        {
            if (_game == null || (_assets != null && string.Equals(_assets.CampaignFolder, CampaignFolder, StringComparison.OrdinalIgnoreCase))) return;
            if (!ConfirmDiscard()) { CampaignBox.Text = _assets?.CampaignFolder ?? ""; return; }
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile));
                File.WriteAllText(SettingsFile, CampaignFolder);
            }
            catch (IOException) { }
            OpenCampaign();
        }

        private void OnBrowseCampaign(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Campaign folder (<game>\\Campaigns\\<name>)", SelectedPath = CampaignFolder })
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    CampaignBox.Text = dialog.SelectedPath;
                    OnCampaignChanged(null, null);
                }
        }

        private void SetBusy(bool busy, string status = null)
        {
            ImportButton.IsEnabled = GameSpriteButton.IsEnabled = !busy && _game != null;
            Cursor = busy ? Cursors.Wait : null;
            if (status != null) Status.Text = status;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            SaveButton.IsEnabled = _asset != null && (_dirty || _savedId == null);
            RevertButton.IsEnabled = _asset != null && _dirty && _savedId != null;
            DeleteButton.IsEnabled = _asset != null;
            CopyButton.IsEnabled = _asset != null && _savedId != null;
            Title = _asset == null ? "Underrail Asset Studio" : $"{_asset.Name}{(_dirty || _savedId == null ? "  •  unsaved" : "")}  —  Underrail Asset Studio";
        }

        // ================= The list =================

        private sealed class ItemView
        {
            public Asset Asset { get; set; }
            public ImageSource Thumbnail { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
        }

        private void RefreshList(string select)
        {
            var items = (_assets?.List() ?? new List<Asset>()).Select(a => new ItemView
            {
                Asset = a, Thumbnail = Thumbnail(a, XPoint.Zero), Title = a.Name,
                Subtitle = $"{a.Kind.ToString().ToLowerInvariant()}  ·  {(a.GameModel != null ? "game sprite" : $"{a.Columns * a.Rows} frame{(a.Columns * a.Rows == 1 ? "" : "s")}")}  ·  {a.Id}",
            }).ToList();
            ItemList.SelectionChanged -= OnItemSelected;
            ItemList.ItemsSource = items;
            ItemList.SelectedItem = items.FirstOrDefault(i => i.Asset.Id == select);
            ItemList.SelectionChanged += OnItemSelected;
            ItemCount.Text = items.Count == 0
                ? "Nothing yet. Make one with Image or Game sprite in the toolbar."
                : $"{items.Count} item{(items.Count == 1 ? "" : "s")}; the map editor lists them in its palette under \"{_assets.Campaign}\".";
        }

        private void OnItemSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!(ItemList.SelectedItem is ItemView view)) return;
            if (view.Asset.Id == _savedId && _asset != null) return;
            if (!ConfirmDiscard()) { RefreshList(_savedId); return; }
            try { Edit(_assets.Read(view.Asset.Id), view.Asset.Id); }
            catch (Exception ex) { Status.Text = $"Could not read {view.Asset.Id}: {ex.Message}"; }
        }

        // ================= New items =================

        private void OnNewFromImage(object sender, RoutedEventArgs e)
        {
            if (_game == null || !ConfirmDiscard()) return;
            if (_assets == null) { Status.Text = "Choose a campaign folder first."; return; }
            var path = PickImage();
            if (path != null) Import(path);
        }

        /// <summary>A new item from a picture file (from the Image button, a dropped file or the command line).</summary>
        private void Import(string path)
        {
            Texture image;
            try { image = CampaignAssets.LoadImage(path); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not read the image", MessageBoxButton.OK, MessageBoxImage.Error); return; }
            if (image.Width > Xnb.MaxTextureSize || image.Height > Xnb.MaxTextureSize)
            {
                MessageBox.Show(this, $"The game's graphics allow pictures up to {Xnb.MaxTextureSize}×{Xnb.MaxTextureSize} pixels; this one is {image.Width}×{image.Height}.", "Image too large", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            var asset = new Asset { Id = UniqueId(name), Name = Pretty(name), Image = image, SubCategory = "Custom" };
            // A guess from the picture's size; the kind buttons change it.
            if (image.Width == 6 * CampaignAssets.TileWidth && image.Height >= 4 * CampaignAssets.TileHeight)
                SetKind(asset, AssetKind.Wall);
            else if (LooksIsometric(image) || image.Pixels.All(p => p >> 24 == 255))
                SetKind(asset, AssetKind.Floor);   // game-shaped floor tiles, or a texture without transparency
            else
                SetKind(asset, AssetKind.Object);
            Edit(asset, null);
            Status.Text = $"Imported {path} ({image.Width}×{image.Height}) as {asset.Kind.ToString().ToLowerInvariant()}. Check the kind, frames and anchor, then Save.";
        }

        private void OnInventoryItems(object sender, RoutedEventArgs e)
        {
            if (_assets == null) { Status.Text = "Choose a campaign folder first."; return; }
            UI.ItemWindow.Show(this, _game, CampaignFolder, null);
        }

        private void OnNewFromGameSprite(object sender, RoutedEventArgs e)
        {
            if (_game == null || !ConfirmDiscard()) return;
            if (_assets == null) { Status.Text = "Choose a campaign folder first."; return; }
            var asset = new Asset { Id = UniqueId("rock"), Name = "My rock", GameModel = @"Objects\Natural\ClassicRock", SubCategory = "Custom", Kind = AssetKind.Object };
            Edit(asset, null);
            GameModelBox.Focus();
            Status.Text = "Pick the game's sprite (type to search), name it, and choose what it blocks.";
        }

        private static string[] DroppedPictures(DragEventArgs e)
            => e.Data.GetDataPresent(DataFormats.FileDrop)
                ? ((string[])e.Data.GetData(DataFormats.FileDrop)).Where(f => new[] { ".png", ".bmp", ".gif", ".tif", ".tiff", ".jpg", ".jpeg" }
                    .Contains(System.IO.Path.GetExtension(f).ToLowerInvariant())).ToArray()
                : new string[0];

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = _game != null && DroppedPictures(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        /// <summary>Dropped pictures: each becomes a new item (the last one stays open; the others are saved as imported).</summary>
        private void OnDrop(object sender, DragEventArgs e)
        {
            var files = DroppedPictures(e);
            if (files.Length == 0 || _game == null || !ConfirmDiscard()) return;
            if (_assets == null) { Status.Text = "Choose a campaign folder first."; return; }
            foreach (var file in files.Take(files.Length - 1))
            {
                Import(file);
                if (_asset != null && CampaignAssets.Problem(_asset) == null) Save();
            }
            Import(files.Last());
            if (files.Length > 1) Status.Text = $"Imported {files.Length} pictures; the first {files.Length - 1} are saved as they came in, the last is open. " + Status.Text;
        }

        private void OnReplaceImage(object sender, RoutedEventArgs e)
        {
            if (_asset == null) return;
            var path = PickImage();
            if (path == null) return;
            _asset.Area = null;
            try { _asset.Image = CampaignAssets.LoadImage(path); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not read the image", MessageBoxButton.OK, MessageBoxImage.Error); return; }
            Changed();
            Fill();
        }

        private string PickImage()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Images (*.png)|*.png|All images|*.png;*.bmp;*.gif;*.tif;*.jpg", Title = "Picture for the palette item" };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        private string UniqueId(string name)
        {
            var id = new string(name.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray()).Trim('_');
            if (id.Length == 0) id = "item";
            var taken = new HashSet<string>((_assets?.List() ?? new List<Asset>()).Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
            var result = id;
            for (int i = 2; taken.Contains(result); i++) result = $"{id}_{i}";
            return result;
        }

        private static string Pretty(string name)
        {
            var s = name.Replace('_', ' ').Replace('-', ' ').Trim();
            return s.Length == 0 ? "New item" : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        /// <summary>Already the game's floor shape: 96×48 frames whose corners are transparent (diamonds).</summary>
        private static bool LooksIsometric(Texture image) => CampaignAssets.LooksIsometric(image);
        private static void SetKind(Asset a, AssetKind kind) => CampaignAssets.SetKind(a, kind);
        private static void AutoAnchor(Asset a) => CampaignAssets.AutoAnchor(a);

        private void OnAutoAnchor(object sender, RoutedEventArgs e)
        {
            if (_asset == null) return;
            AutoAnchor(_asset);
            Changed();
            Fill();
        }

        // ================= Editing =================

        private void Edit(Asset asset, string savedId)
        {
            _asset = asset;
            _savedId = savedId;
            _dirty = false;
            _kindSettings.Clear();
            _frame = XPoint.Zero;
            Inspector.Visibility = asset != null ? Visibility.Visible : Visibility.Collapsed;
            InspectorEmpty.Visibility = asset == null ? Visibility.Visible : Visibility.Collapsed;
            EmptyState.Visibility = asset == null ? Visibility.Visible : Visibility.Collapsed;
            HintBar.Visibility = asset == null ? Visibility.Collapsed : Visibility.Visible;
            FramePanel.Visibility = asset == null ? Visibility.Collapsed : Visibility.Visible;
            if (asset == null)
            {
                PreviewImage.Source = null;
                Guides.Children.Clear();
                FrameList.ItemsSource = null;
                Title = "Underrail Asset Studio";
            }
            Fill();
            RefreshFrames();
            QueueRender();
            UpdateButtons();
        }

        /// <summary>Shows the asset in the fields.</summary>
        private void Fill()
        {
            if (_asset == null) return;
            _filling = true;
            var a = _asset;
            KindObject.IsChecked = a.Kind == AssetKind.Object;
            KindFloor.IsChecked = a.Kind == AssetKind.Floor;
            KindWall.IsChecked = a.Kind == AssetKind.Wall;
            KindExplain.Text = a.Kind == AssetKind.Object ? "Scenery standing on its tiles. Frames are variants or orientations; in the map editor F steps through them."
                : a.Kind == AssetKind.Floor ? "A floor tile. Each 96×48 frame is a variant; painted floors pick among them, so they should join seamlessly."
                : "A wall set: 6 × 2 frames, one per way of joining (post, runs, corners, T-junctions, crossing); each wall picks its own, as the game's walls do. The preview shows a room. Help, Recipes has the frame map.";
            NameBox.Text = a.Name;
            IdBox.Text = a.Id;
            IdBox.IsReadOnly = _savedId != null;
            GroupBox.Text = a.SubCategory;
            bool own = a.GameModel == null;
            ImageFields.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
            GameModelFields.Visibility = own ? Visibility.Collapsed : Visibility.Visible;
            if (own && a.Image != null)
            {
                ImageInfo.Text = $"Picture {a.Image.Width}×{a.Image.Height} px";
                ColumnsBox.Text = a.Columns.ToString();
                RowsBox.Text = a.Rows.ToString();
                AnchorXBox.Text = a.Anchor.X.ToString(CultureInfo.InvariantCulture);
                AnchorYBox.Text = a.Anchor.Y.ToString(CultureInfo.InvariantCulture);
                FrameSizeText.Text = FrameSizeNote(a);
            }
            var anchor = a.Kind == AssetKind.Floor ? Visibility.Collapsed : Visibility.Visible;
            AnchorLabel.Visibility = AnchorXBox.Visibility = AnchorYBox.Visibility = AutoAnchorButton.Visibility = anchor;
            FramesLabel.Text = NeedsIsometric(a) ? "Squares" : a.Area != null ? "Tiles" : "Frames";
            ColumnsBox.IsReadOnly = RowsBox.IsReadOnly = a.Area != null;
            FloorBlockBox.Visibility = own && a.Kind == AssetKind.Floor && a.Image != null && !NeedsIsometric(a) && a.Columns * a.Rows > 1 ? Visibility.Visible : Visibility.Collapsed;
            FloorBlockBox.IsChecked = a.Area != null;
            ShowTrimCard();
            OnAreaFieldChanged(null, null);
            if (!own) GameModelBox.Text = a.GameModel;
            ObjectFields.Visibility = AnimationFields.Visibility = a.Kind == AssetKind.Object ? Visibility.Visible : Visibility.Collapsed;
            AnimatedBox.IsChecked = a.Animated;
            AnimationTiming.IsEnabled = a.Animated;
            StepBox.Text = a.StepMilliseconds.ToString();
            RandomStartBox.IsChecked = a.RandomStart;
            ShowIsoCard();
            SizeXBox.Text = a.Size.X.ToString(CultureInfo.InvariantCulture);
            SizeYBox.Text = a.Size.Y.ToString(CultureInfo.InvariantCulture);
            SizeZBox.Text = a.Size.Z.ToString(CultureInfo.InvariantCulture);
            PriorityBox.Text = a.VisualPriority?.ToString() ?? "";
            GroundBox.IsChecked = a.IsGround;
            CodesBox.Text = string.Join(", ", a.Formation.OrderBy(c => c));
            ShowBlocking();
            _filling = false;
            ShowProblem();
            FilesText.Text = _assets == null ? "" : "Files in the campaign:\n" + string.Join("\n", (own
                ? new[] { _assets.TextureFile(a.Id), _assets.ModelFile(a.Id), _assets.BlueprintFile(a.Id) }
                : new[] { _assets.BlueprintFile(a.Id) }).Select(f => f.Substring(_assets.CampaignFolder.Length).TrimStart('\\')));
        }

        private void ShowBlocking()
        {
            var codes = _asset.Formation.Distinct().OrderBy(c => c).ToList();
            int preset = Array.FindIndex(BlockPresets, p => p.Codes != null && p.Codes.SequenceEqual(codes));
            if (preset < 0) preset = BlockPresets.Length - 1;
            BlockBox.SelectionChanged -= OnBlockChanged;
            BlockBox.SelectedIndex = preset;
            BlockBox.SelectionChanged += OnBlockChanged;
            BlockExplain.Text = BlockPresets[preset].Explain + (codes.Count == 0 ? "" : ZoneCheck.BlocksWalking(codes) ? "  Blocks walking." : "  Doesn't block walking.");
        }

        private void OnKindChanged(object sender, RoutedEventArgs e)
        {
            if (_filling || _asset == null) return;
            var kind = KindFloor.IsChecked == true ? AssetKind.Floor : KindWall.IsChecked == true ? AssetKind.Wall : AssetKind.Object;
            if (kind == _asset.Kind) return;
            var before = _asset.Kind;
            if (_asset.Area != null) { Status.Text = "An area is a floor; Replace… loads the original picture to start over."; Fill(); return; }
            _kindSettings[before] = (_asset.Columns, _asset.Rows, _asset.Anchor, _asset.Formation.ToList());
            if (_kindSettings.TryGetValue(kind, out var remembered))
            {
                _asset.Kind = kind;
                (_asset.Columns, _asset.Rows, _asset.Anchor, _asset.Formation) = (remembered.Columns, remembered.Rows, remembered.Anchor, remembered.Formation.ToList());
                Status.Text = $"Back to {Word(kind)}, with the frames, anchor and blocking you had for it.";
            }
            else
            {
                SetKind(_asset, kind);
                Status.Text = _asset.Image == null ? $"Now a {Word(kind)}."
                    : $"Now a {Word(kind)}: set to the usual for {Plural(kind)}: frames {_asset.Columns} × {_asset.Rows}, anchor {_asset.Anchor.X:0}, {_asset.Anchor.Y:0}, " +
                      $"blocks {(_asset.Formation.Count == 0 ? "nothing" : string.Join(", ", _asset.Formation))}. Switching back to {Word(before)} restores what you had.";
            }
            _frame = XPoint.Zero;
            Changed();
            Fill();
            RefreshFrames();
        }

        private static string Word(AssetKind k) => k == AssetKind.Object ? "object" : k == AssetKind.Floor ? "floor" : "wall";
        private static string Plural(AssetKind k) => k == AssetKind.Object ? "objects" : k == AssetKind.Floor ? "floors" : "walls";

        private void OnBlockChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || _asset == null || BlockBox.SelectedIndex < 0) return;
            var codes = BlockPresets[BlockBox.SelectedIndex].Codes;
            if (codes == null) return; // custom: the codes box says
            _asset.Formation = codes.ToList();
            Changed();
            Fill();
        }

        private void OnGameModelChanged(object sender, RoutedEventArgs e)
        {
            if (_filling || _asset == null || _asset.GameModel == null) return;
            var name = (GameModelBox.SelectedItem as string) ?? GameModelBox.Text.Trim();
            if (string.IsNullOrEmpty(name) || name == _asset.GameModel || _sprites.Model(name) == null) return;
            _asset.GameModel = name;
            _frame = XPoint.Zero;
            Changed();
            RefreshFrames();
        }

        /// <summary>Takes the typed fields into the asset (fields that don't parse keep the old value; the problem line says).</summary>
        private void OnFieldChanged(object sender, RoutedEventArgs e)
        {
            if (_filling || _asset == null) return;
            var a = _asset;
            a.Name = NameBox.Text.Trim();
            if (_savedId == null) a.Id = IdBox.Text.Trim();
            a.SubCategory = GroupBox.Text.Trim();
            bool framesChanged = false;
            if (int.TryParse(ColumnsBox.Text, out int c) && c > 0 && c != a.Columns) { a.Columns = c; framesChanged = true; }
            if (int.TryParse(RowsBox.Text, out int r) && r > 0 && r != a.Rows) { a.Rows = r; framesChanged = true; }
            if (float.TryParse(AnchorXBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float ax) &&
                float.TryParse(AnchorYBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float ay))
                a.Anchor = new Vector2(ax, ay);
            if (float.TryParse(SizeXBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float sx) &&
                float.TryParse(SizeYBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float sy) &&
                float.TryParse(SizeZBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float sz))
                a.Size = new Vector3(sx, sy, sz);
            a.VisualPriority = int.TryParse(PriorityBox.Text, out int p) ? p : (int?)null;
            a.IsGround = GroundBox.IsChecked == true;
            a.Animated = AnimatedBox.IsChecked == true;
            AnimationTiming.IsEnabled = a.Animated;
            if (int.TryParse(StepBox.Text, out int step) && step > 0) a.StepMilliseconds = step;
            a.RandomStart = RandomStartBox.IsChecked == true;
            var codes = CodesBox.Text.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            if (codes.All(x => int.TryParse(x, out int v) && v >= 0 && v < 64))
                a.Formation = codes.Select(int.Parse).ToList();
            if (a.Image != null) FrameSizeText.Text = FrameSizeNote(a);
            FramesLabel.Text = NeedsIsometric(a) ? "Squares" : "Frames";
            ShowIsoCard();
            _filling = true;
            ShowBlocking();
            _filling = false;
            Changed();
            if (framesChanged) RefreshFrames();
        }

        private void Changed()
        {
            _dirty = true;
            ShowProblem();
            QueueRender();
            UpdateButtons();
        }

        private void ShowProblem()
        {
            var problem = _asset == null ? null : CampaignAssets.Problem(_asset);
            if (problem == null && _asset != null && _savedId == null && File.Exists(_assets.BlueprintFile(_asset.Id)))
                problem = $"The campaign already has an item with the id '{_asset.Id}'.";
            if (problem == null && _asset?.GameModel != null && _sprites.Model(_asset.GameModel) == null)
                problem = $"The game has no sprite model '{_asset.GameModel}'.";
            ProblemCard.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
            ProblemText.Text = problem ?? "";
        }

        // ================= Floors from square pictures =================

        private static bool NeedsIsometric(Asset a) => a != null && a.Kind == AssetKind.Floor && a.GameModel == null && a.Image != null
            && a.FrameSize != new XPoint(CampaignAssets.TileWidth, CampaignAssets.TileHeight);

        private static string FrameSizeNote(Asset a)
        {
            var f = a.FrameSize;
            if (NeedsIsometric(a))
                return a.Image.Width % a.Columns != 0 || a.Image.Height % a.Rows != 0
                    ? $"{a.Image.Width}×{a.Image.Height} doesn't split into {a.Columns} × {a.Rows} equal squares"
                    : $"{a.Columns * a.Rows} square{(a.Columns * a.Rows == 1 ? "" : "s")} of {f.X}×{f.Y} px; each becomes one floor tile";
            if (a.Area != null)
                return $"an area of {a.Columns} × {a.Rows} tiles, {a.Area.Cast<bool>().Count(t => t)} placed; Replace… starts over";
            return $"frames of {f.X}×{f.Y} px";
        }

        /// <summary>Offers the conversion when a floor's frames aren't the game's 96×48 diamond.</summary>
        private void ShowIsoCard()
        {
            var a = _asset;
            bool show = NeedsIsometric(a) && a.Columns > 0 && a.Rows > 0;
            IsoCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            var f = a.FrameSize;
            bool even = a.Image.Width % a.Columns == 0 && a.Image.Height % a.Rows == 0;
            IsoText.Text = !even
                ? $"Set Squares to how many square textures the picture holds side by side (1 × 1 for one). {a.Image.Width}×{a.Image.Height} doesn't split into {a.Columns} × {a.Rows}."
                : $"A flat, top-down texture ({a.Columns * a.Rows} square{(a.Columns * a.Rows == 1 ? "" : "s")} of {f.X}×{f.Y}). The game sees the ground at an angle: " +
                  "a floor tile is a 96×48 diamond, so each square is turned and squashed into one." +
                  (Math.Max(f.X, f.Y) > 384 ? $" A {f.X}-pixel square shrinks to 96 across, so fine detail is lost; 128–256 px textures suit one tile." : "");
        }

        private void OnMakeIsometric(object sender, RoutedEventArgs e)
        {
            var a = _asset;
            if (a?.Image == null || a.Image.Width % a.Columns != 0 || a.Image.Height % a.Rows != 0)
            {
                Status.Text = "Set Squares so the picture splits evenly first (1 × 1 for one square texture).";
                return;
            }
            var before = a.FrameSize;
            a.Image = CampaignAssets.SquareToIsometric(a.Image, a.Columns, a.Rows);
            a.Anchor = Vector2.Zero;
            _frame = XPoint.Zero;
            Changed();
            Fill();
            RefreshFrames();
            Status.Text = $"Made {a.Columns * a.Rows} floor tile{(a.Columns * a.Rows == 1 ? "" : "s")} of 96×48 from {before.X}×{before.Y} squares. Replace… loads the original picture again.";
        }

        private void OnAreaFieldChanged(object sender, RoutedEventArgs e)
        {
            if (AreaNote == null || _asset?.Image == null) return;
            if (!int.TryParse(AreaXBox.Text, out int tx) || !int.TryParse(AreaYBox.Text, out int ty) || tx < 1 || ty < 1) { AreaNote.Text = "Tiles across and down, e.g. 8 × 8."; return; }
            double px = Math.Min(_asset.Image.Width / (double)tx, _asset.Image.Height / (double)ty);
            AreaNote.Text = $"{px:0} picture pixels per tile" + (px < 80 ? ": blurry; fewer tiles or a bigger picture keep detail (100+ is good)."
                : px > 400 ? ": much detail will be lost; more tiles would show it." : ".") +
                (tx * CampaignAssets.TileWidth > Xnb.MaxTextureSize || ty * CampaignAssets.TileHeight > Xnb.MaxTextureSize
                    ? $" Too many tiles: at most {Xnb.MaxTextureSize / CampaignAssets.TileWidth} across and {Xnb.MaxTextureSize / CampaignAssets.TileHeight} down per item." : "");
        }

        private void OnMakeArea(object sender, RoutedEventArgs e)
        {
            var a = _asset;
            if (a?.Image == null) return;
            if (!int.TryParse(AreaXBox.Text, out int tx) || !int.TryParse(AreaYBox.Text, out int ty) || tx < 1 || ty < 1
                || tx * CampaignAssets.TileWidth > Xnb.MaxTextureSize || ty * CampaignAssets.TileHeight > Xnb.MaxTextureSize)
            {
                Status.Text = $"Tiles: 1 to {Xnb.MaxTextureSize / CampaignAssets.TileWidth} across, 1 to {Xnb.MaxTextureSize / CampaignAssets.TileHeight} down.";
                return;
            }
            float min = float.TryParse(AreaMinBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float m) ? Math.Max(1, Math.Min(100, m)) / 100f : 0.5f;
            var tiles = CampaignAssets.MapToIsometric(a.Image, tx, ty, out var coverage);
            if (AreaFillBox.IsChecked == true && _blueprints.All.FirstOrDefault(b => b.Path == FloorBox.SelectedItem as string) is Blueprint floor
                && _sprites.Model(floor.Model) is SpriteModel model && _sprites.Texture(model.Texture) is Texture under)
                CampaignAssets.FillUnder(tiles, under, model.Source(XPoint.Zero));
            var area = new bool[tx, ty];
            int kept = 0;
            for (int y = 0; y < ty; y++)
                for (int x = 0; x < tx; x++)
                    if (area[x, y] = coverage[x, y] >= min) kept++;
            a.Image = tiles;
            a.Columns = tx;
            a.Rows = ty;
            a.Anchor = Vector2.Zero;
            a.Area = area;
            _frame = XPoint.Zero;
            Changed();
            Fill();
            RefreshFrames();
            Status.Text = $"An area of {tx} × {ty} tiles: {kept} kept, {tx * ty - kept} left out (under {min * 100:0}% picture). In the map editor it goes down as one block. Replace… loads the original picture again.";
        }

        // ================= Trim, block =================

        private Microsoft.Xna.Framework.Rectangle? _trim;

        private void ShowTrimCard()
        {
            // Only for single pictures: trimming a sheet of frames (an animation, a wall set) would break its grid.
            _trim = _asset?.Image == null || _asset.GameModel != null || _asset.Kind == AssetKind.Wall || _asset.Area != null
                || (!NeedsIsometric(_asset) && _asset.Columns * _asset.Rows > 1) ? null : CampaignAssets.ContentBounds(_asset.Image);
            TrimCard.Visibility = _trim == null ? Visibility.Collapsed : Visibility.Visible;
            if (_trim is Microsoft.Xna.Framework.Rectangle r)
                TrimText.Text = $"The picture has blank margins: its content is {r.Width}×{r.Height} of {_asset.Image.Width}×{_asset.Image.Height}. Image generators often add them; trim them before setting frames?";
        }

        private void OnTrim(object sender, RoutedEventArgs e)
        {
            if (!(_trim is Microsoft.Xna.Framework.Rectangle r) || _asset?.Image == null) return;
            var before = (_asset.Image.Width, _asset.Image.Height);
            _asset.Image = CampaignAssets.Crop(_asset.Image, r);
            _asset.Area = null;
            SetKind(_asset, _asset.Kind);
            _kindSettings.Clear();
            _frame = XPoint.Zero;
            Changed();
            Fill();
            RefreshFrames();
            Status.Text = $"Trimmed {before.Width}×{before.Height} to {r.Width}×{r.Height}. Replace… loads the original again.";
        }

        private void OnFloorBlock(object sender, RoutedEventArgs e)
        {
            if (_filling || _asset == null) return;
            if (FloorBlockBox.IsChecked == true)
            {
                _asset.Area = new bool[_asset.Columns, _asset.Rows];
                for (int x = 0; x < _asset.Columns; x++) for (int y = 0; y < _asset.Rows; y++) _asset.Area[x, y] = true;
                Status.Text = $"A block of {_asset.Columns} × {_asset.Rows} tiles: the map editor places all of them with one click. On screen a row of tiles runs diagonally (↘), as the game's x axis does.";
            }
            else
            {
                _asset.Area = null;
                Status.Text = "Versions of one tile: painting picks one at random for each tile.";
            }
            Changed();
            Fill();
            RefreshFrames();
        }

        // ================= Copy, export =================

        private void OnCopy(object sender, RoutedEventArgs e)
        {
            if (_asset == null || _savedId == null || !ConfirmDiscard()) return;
            var copy = _assets.Read(_savedId);
            copy.Id = UniqueId(copy.Id + "_copy");
            copy.Name += " (copy)";
            Edit(copy, null);
            Status.Text = $"A copy with the id {copy.Id}: change the id or name if you like, then Save.";
        }

        private void OnExportPicture(object sender, RoutedEventArgs e)
        {
            var model = _asset?.GameModel == null ? null : _sprites.Model(_asset.GameModel);
            var texture = model == null ? null : _sprites.Texture(model.Texture);
            if (texture == null) return;
            var area = XRectangle.Intersect(new XRectangle(model.Origin.X, model.Origin.Y, (model.Frames.X + 1) * model.FrameSize.X, (model.Frames.Y + 1) * model.FrameSize.Y),
                new XRectangle(0, 0, texture.Width, texture.Height));
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PNG|*.png", FileName = System.IO.Path.GetFileName(_asset.GameModel) + ".png",
                Title = "Save the sprite's frames as a template",
            };
            if (dialog.ShowDialog(this) != true) return;
            CampaignAssets.SavePng(texture, area, dialog.FileName);
            Status.Text = $"Saved {model.Frames.X + 1} × {model.Frames.Y + 1} frames of {model.FrameSize.X}×{model.FrameSize.Y} px ({area.Width}×{area.Height}) to {dialog.FileName}; " +
                $"its anchor is {model.Anchor.X:0}, {model.Anchor.Y:0}. Draw over it and import it with Image.";
        }

        // ================= Saving =================

        private void OnSave(object sender, RoutedEventArgs e) => Save();

        private bool Save()
        {
            if (_asset == null) return false;
            ShowProblem();
            if (ProblemCard.Visibility == Visibility.Visible) { Status.Text = "Not saved: " + ProblemText.Text; return false; }
            try
            {
                _assets.Save(_asset);
                _savedId = _asset.Id;
                _dirty = false;
                _sprites.SetCampaigns(new[] { CampaignFolder });
                RefreshList(_asset.Id);
                Fill();
                QueueRender();
                UpdateButtons();
                Status.Text = $"Saved {_asset.Name} into {_assets.Campaign}. In the map editor it's in the palette under \"{_assets.Campaign}\".";
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.ToString(), "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void OnRevert(object sender, RoutedEventArgs e)
        {
            if (_savedId == null) return;
            Edit(_assets.Read(_savedId), _savedId);
            Status.Text = "Back to the saved version.";
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_asset == null) return;
            if (_savedId == null) { _dirty = false; Edit(null, null); return; }
            var answer = MessageBox.Show(this, $"Delete {_asset.Name} from the campaign?\n\nCopies already placed in zones will be missing in the game and drawn as missing in the editor.",
                "Delete", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.OK) return;
            _assets.Delete(_savedId);
            _sprites.SetCampaigns(new[] { CampaignFolder });
            Status.Text = $"Deleted {_asset.Name}.";
            _dirty = false;
            Edit(null, null);
            RefreshList(null);
        }

        private bool ConfirmDiscard()
        {
            if (_asset == null || (!_dirty && _savedId != null)) return true;
            var r = MessageBox.Show(this, $"Save {_asset.Name}?", "Unsaved item", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return r == MessageBoxResult.No || (r == MessageBoxResult.Yes && Save());
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (!ConfirmDiscard()) e.Cancel = true;
        }

        // ================= Frames =================

        private void RefreshFrames()
        {
            if (_asset == null) return;
            var (columns, rows) = FrameGrid();
            var frames = new List<ItemView>();
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < columns; x++)
                    frames.Add(new ItemView { Thumbnail = Thumbnail(_asset, new XPoint(x, y)), Title = rows == 1 ? $"{x}" : $"{x}, {y}", Asset = null, Subtitle = $"{x},{y}" });
            FrameList.SelectionChanged -= OnFrameSelected;
            FrameList.ItemsSource = frames;
            FrameList.SelectedIndex = Math.Min(frames.Count - 1, _frame.Y * columns + _frame.X);
            FrameList.SelectionChanged += OnFrameSelected;
            FrameTitle.Text = _asset.Kind == AssetKind.Object ? $"FRAMES ({frames.Count}) — click one to preview it; F / Shift+F step"
                : _asset.Kind == AssetKind.Floor && _asset.Area != null ? $"AREA {columns} × {rows} TILES — placed together, each frame on its own tile"
                : _asset.Kind == AssetKind.Floor ? $"{frames.Count} VARIANTS — versions of one floor tile; painting picks one at random per tile (the preview shows them mixed)"
                : $"WALL FRAMES ({frames.Count}) — the preview room picks them as the game does";
        }

        private (int Columns, int Rows) FrameGrid()
        {
            if (_asset.GameModel == null) return (Math.Max(1, _asset.Columns), Math.Max(1, _asset.Rows));
            var m = _sprites.Model(_asset.GameModel);
            return m == null ? (1, 1) : (m.Frames.X + 1, m.Frames.Y + 1);
        }

        private void OnFrameSelected(object sender, SelectionChangedEventArgs e)
        {
            if (FrameList.SelectedIndex < 0 || _asset == null) return;
            var (columns, _) = FrameGrid();
            _frame = new XPoint(FrameList.SelectedIndex % columns, FrameList.SelectedIndex / columns);
            QueueRender();
        }

        private void StepFrame(int delta)
        {
            if (FrameList.Items.Count == 0) return;
            FrameList.SelectedIndex = (FrameList.SelectedIndex + delta + FrameList.Items.Count) % FrameList.Items.Count;
        }

        /// <summary>A frame of an asset as a WPF image (own picture or game sprite).</summary>
        private ImageSource Thumbnail(Asset a, XPoint frame)
        {
            Texture texture;
            XRectangle source;
            if (a.GameModel == null)
            {
                if (a.Image == null) return null;
                var f = a.FrameSize;
                if (f.X == 0 || f.Y == 0) return null;
                texture = a.Image;
                source = new XRectangle(frame.X * f.X, frame.Y * f.Y, f.X, f.Y);
            }
            else
            {
                var model = _sprites.Model(a.GameModel);
                texture = model == null ? null : _sprites.Texture(model.Texture);
                if (texture == null) return null;
                source = model.Source(frame);
            }
            source = XRectangle.Intersect(source, new XRectangle(0, 0, texture.Width, texture.Height));
            if (source.Width <= 0 || source.Height <= 0) return null;
            var pixels = new uint[source.Width * source.Height];
            for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                {
                    uint p = texture.Pixels[(source.Y + y) * texture.Width + source.X + x];   // R low, A high
                    pixels[y * source.Width + x] = (p & 0xFF00FF00) | ((p & 0xFF) << 16) | ((p >> 16) & 0xFF); // → B low (Pbgra32)
                }
            var bmp = BitmapSource.Create(source.Width, source.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, source.Width * 4);
            bmp.Freeze();
            return bmp;
        }

        // ================= Preview =================

        private void OnViewChanged(object sender, RoutedEventArgs e) => QueueRender();

        /// <summary>An animated object plays in the preview as in the game: frame after frame, row by row.</summary>
        private void UpdateAnimation()
        {
            bool play = _asset != null && _asset.Kind == AssetKind.Object && _asset.Animated;
            if (!play) { _animation?.Stop(); return; }
            if (_animation == null)
            {
                _animation = new DispatcherTimer();
                _animation.Tick += (s, e) =>
                {
                    var (columns, rows) = FrameGrid();
                    int n = (_frame.Y * columns + _frame.X + 1) % Math.Max(1, columns * rows);
                    _frame = new XPoint(n % columns, n / columns);
                    QueueRender();
                };
            }
            _animation.Interval = TimeSpan.FromMilliseconds(Math.Max(16, _asset.StepMilliseconds));
            if (!_animation.IsEnabled) _animation.Start();
        }

        /// <summary>Draws once the current burst of changes is over (typing, dragging).</summary>
        private void QueueRender()
        {
            if (_renderQueued || _preview == null) return;
            _renderQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { _renderQueued = false; RenderPreview(); }), DispatcherPriority.Background);
        }

        private void RenderPreview()
        {
            if (_asset == null) return;
            UpdateAnimation();
            var cannot = _asset.GameModel != null ? (_sprites.Model(_asset.GameModel) == null ? "The game has no sprite by that name." : null)
                : _asset.Image == null ? "No picture yet."
                : _asset.Image.Width % Math.Max(1, _asset.Columns) != 0 || _asset.Image.Height % Math.Max(1, _asset.Rows) != 0 ? CampaignAssets.Problem(_asset)
                : _asset.Kind == AssetKind.Floor && _asset.FrameSize != new XPoint(CampaignAssets.TileWidth, CampaignAssets.TileHeight)
                    ? $"Floor frames must be the game's tile shape, 96×48; these are {_asset.FrameSize.X}×{_asset.FrameSize.Y}. Use Make isometric floor tiles (right), or set Frames so each frame is 96×48."
                : null;
            if (cannot != null)
            {
                // Nothing that would mislead: no picture of the previous item, no guides.
                PreviewImage.Source = null;
                _bitmap = null;
                Guides.Children.Clear();
                HintTitle.Text = "Can't show it yet";
                HintText.Text = cannot;
                return;
            }
            try
            {
                _scene = _preview.Render(_asset, FloorBox.SelectedItem as string, BarrelBox.IsChecked == true, _frame);
            }
            catch (Exception ex)
            {
                Status.Text = "Preview failed: " + ex.Message;
                return;
            }
            var c = _scene.Canvas;
            if (_bitmap == null || _bitmap.PixelWidth != c.Width || _bitmap.PixelHeight != c.Height)
            {
                _bitmap = new WriteableBitmap(c.Width, c.Height, 96, 96, PixelFormats.Pbgra32, null);
                PreviewImage.Source = _bitmap;
                Guides.Width = InputLayer.Width = c.Width;
                Guides.Height = InputLayer.Height = c.Height;
            }
            _bitmap.WritePixels(new Int32Rect(0, 0, c.Width, c.Height), c.Pixels, c.Width * 4, 0);
            DrawGuides();
            bool drag = _asset.GameModel == null && _asset.Kind != AssetKind.Floor;
            InputLayer.Cursor = drag ? Cursors.SizeAll : Cursors.Arrow;
            HintTitle.Text = drag ? "Stand it on its tiles" : _asset.Kind == AssetKind.Floor ? "Floor" : "Game sprite";
            HintText.Text = drag
                ? "Drag the picture (or use the arrow keys) until its base sits on the amber tiles. The dashed box is the tile the anchor numbers refer to."
                : _asset.Kind == AssetKind.Floor ? "Tiles of your floor side by side: check that the edges join without seams."
                : "Uses the game's own anchor. Set the name, the size in tiles and what it blocks.";
        }

        private void DrawGuides()
        {
            Guides.Children.Clear();
            if (GuidesBox.IsChecked != true || _scene == null) return;
            var t = _preview.AssetTile;
            Point P(float x, float y) { var p = _scene.Project(x, y, 0); return new Point(p.X + ZoneRenderer.HalfWidth, p.Y); }
            if (_asset.Kind == AssetKind.Object)
            {
                float w = Math.Max(0.1f, _asset.Size.X), h = Math.Max(0.1f, _asset.Size.Y);
                Guides.Children.Add(new Polygon
                {
                    Points = new PointCollection { P(t.X, t.Y), P(t.X + w, t.Y), P(t.X + w, t.Y + h), P(t.X, t.Y + h) },
                    Stroke = (Brush)FindResource("Accent"), StrokeThickness = 1.5, Fill = new SolidColorBrush(Color.FromArgb(0x28, 0xF0, 0xA0, 0x28)),
                });
            }
            if (_asset.Kind != AssetKind.Floor)
            {
                var box = _scene.Project(t.X, t.Y, 0);
                var r = new Rectangle { Width = CampaignAssets.TileWidth, Height = CampaignAssets.TileHeight, Stroke = Brushes.White, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 }, Opacity = 0.7 };
                Canvas.SetLeft(r, box.X);
                Canvas.SetTop(r, box.Y);
                Guides.Children.Add(r);
            }
        }

        private void OnPreviewDown(object sender, MouseButtonEventArgs e)
        {
            if (_asset?.GameModel != null || _asset == null || _asset.Kind == AssetKind.Floor) return;
            _dragStart = e.GetPosition(InputLayer);
            _dragAnchor = _asset.Anchor;
            InputLayer.CaptureMouse();
        }

        private void OnPreviewMove(object sender, MouseEventArgs e)
        {
            if (_dragStart == null) return;
            var p = e.GetPosition(InputLayer);
            // The sprite's top-left is the tile box's minus the anchor: moving the picture right lowers the anchor's x.
            var anchor = new Vector2((float)Math.Round(_dragAnchor.X - (p.X - _dragStart.Value.X)), (float)Math.Round(_dragAnchor.Y - (p.Y - _dragStart.Value.Y)));
            if (anchor == _asset.Anchor) return;
            _asset.Anchor = anchor;
            _filling = true;
            AnchorXBox.Text = anchor.X.ToString(CultureInfo.InvariantCulture);
            AnchorYBox.Text = anchor.Y.ToString(CultureInfo.InvariantCulture);
            _filling = false;
            Changed();
        }

        private void OnPreviewUp(object sender, MouseButtonEventArgs e)
        {
            _dragStart = null;
            InputLayer.ReleaseMouseCapture();
        }

        private void Nudge(int dx, int dy)
        {
            if (_asset?.GameModel != null || _asset == null || _asset.Kind == AssetKind.Floor) return;
            _asset.Anchor = new Vector2(_asset.Anchor.X - dx, _asset.Anchor.Y - dy);
            Changed();
            Fill();
        }

        private void OnZoomIn(object sender, RoutedEventArgs e) => Zoom(_zoom * 1.25);
        private void OnZoomOut(object sender, RoutedEventArgs e) => Zoom(_zoom / 1.25);

        private void OnPreviewWheel(object sender, MouseWheelEventArgs e)
        {
            Zoom(_zoom * (e.Delta > 0 ? 1.25 : 0.8));
            e.Handled = true;
        }

        private void Zoom(double zoom)
        {
            _zoom = Math.Max(0.25, Math.Min(6, zoom));
            PreviewScale.ScaleX = PreviewScale.ScaleY = _zoom;
            ZoomText.Text = $"{_zoom * 100:0}%";
        }

        // ================= Keyboard and help =================

        private void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (ctrl && e.Key == Key.S) { Save(); e.Handled = true; return; }
            if (e.Key == Key.F1) { OnHelp(null, null); e.Handled = true; return; }
            if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox || _asset == null) return;
            switch (e.Key)
            {
                case Key.Left: Nudge(-1, 0); break;
                case Key.Right: Nudge(1, 0); break;
                case Key.Up: Nudge(0, -1); break;
                case Key.Down: Nudge(0, 1); break;
                case Key.F: StepFrame(shift ? -1 : 1); break;
                default: return;
            }
            e.Handled = true;
        }

        private void OnHelp(object sender, RoutedEventArgs e) => UI.HelpWindow.Show(this, "Help — Underrail Asset Studio", StudioHelp.Pages);
    }
}
