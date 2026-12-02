using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;
using XRectangle = Microsoft.Xna.Framework.Rectangle;

namespace Underrail.Campaign.Npcs
{
    /// <summary>
    /// The NPC studio: a campaign's own NPCs, each a character definition made from one of the game's characters (name,
    /// character id, gender, level, faction, look, portrait, default dialog, attributes, skills), with a palette item so the map
    /// editor places it (see <see cref="Characters"/>).
    /// </summary>
    public partial class MainWindow : Window
    {
        private static readonly string SettingsFile = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnderrailCampaignEditor", "campaign.txt");

        private GameRuntime _game;
        private Characters _characters;
        private Blueprints _blueprints;
        private ZoneRenderer _renderer;
        private List<CharacterEntry> _gameCharacters = new List<CharacterEntry>();

        private Npc _npc;             // shown; editable unless _readOnly
        private string _fileId, _dialog, _savedId, _store;
        private bool _readOnly, _dirty, _filling, _previewQueued;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += async (s, e) => await StartAsync();
            PreviewKeyDown += OnKey;
            Closing += (s, e) => { if (!ConfirmDiscard()) e.Cancel = true; };
        }

        // ================= Startup and campaign =================

        private async Task StartAsync()
        {
            SetStatus("Loading the game…");
            try
            {
                List<string> factions = null, portraits = null, models = null, dialogs = null;
                await Task.Run(() =>
                {
                    _game = GameRuntime.Load(GameRuntime.LocateGame());
                    _characters = new Characters(_game);
                    _blueprints = new Blueprints(_game);
                    _ = _blueprints.All;
                    _renderer = new ZoneRenderer(_game, new SpriteLibrary(_game));
                    _gameCharacters = _characters.Describe(_characters.GameCatalog());
                    factions = Characters.Factions(_gameCharacters);
                    portraits = _characters.Portraits();
                    models = _characters.Models();
                    dialogs = Dialogs(Path.Combine(_game.DataDirectory, "Dialogs"));
                });
                FactionBox.ItemsSource = factions;
                PortraitBox.ItemsSource = new[] { "" }.Concat(portraits).ToList();
                ModelBox.ItemsSource = models;
                _gameDialogs = dialogs;
                OnGameSearch(null, null);
                CampaignBox.Text = DefaultCampaign();
                OpenCampaign();
                EmptyText.Text = "Make your own NPCs from the game's characters: name, look, faction, stats and a dialog. Pick a game character in the Game characters tab and press New NPC.";
                SetStatus($"Game loaded: {_gameCharacters.Count} characters, {models.Count} bodies, {portraits.Count} portraits. Looking for the NPCs that live only in zones...");
                // Many of the game's people exist only where they stand in a zone (Heidi, Lenny...): read every zone layer in
                // the background (half a minute) and add them.
                var known = _gameCharacters.ToList();
                var placed = await Task.Run(() => _characters.ZoneCharacters(known));
                _gameCharacters = known.Concat(placed).ToList();
                // Refill the list keeping what's picked, without picking it again (that would reload it).
                var picked = (GameList.SelectedItem as Item)?.Entry;
                GameList.SelectionChanged -= OnGameSelected;
                OnGameSearch(null, null);
                GameList.SelectedItem = GameList.Items.Cast<Item>().FirstOrDefault(i => i.Entry == picked);
                GameList.SelectionChanged += OnGameSelected;
                SetStatus($"{_gameCharacters.Count} game characters ({placed.Count} of them from zones), {models.Count} bodies, {portraits.Count} portraits.");
            }
            catch (Exception ex)
            {
                SetStatus("Could not load the game: " + ex.Message);
                MessageBox.Show(this, ex.ToString(), "Could not load the game", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private List<string> _gameDialogs = new List<string>();

        private static List<string> Dialogs(string root)
            => Directory.Exists(root) ? Directory.GetFiles(root, "*.udlg", SearchOption.AllDirectories)
                .Select(f => Path.ChangeExtension(f.Substring(root.Length).TrimStart('\\'), null)).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

        private string CampaignFolder => CampaignBox.Text.Trim();
        private string Campaign => Path.GetFileName(CampaignFolder.TrimEnd('\\'));

        private string DefaultCampaign()
        {
            var saved = File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile).Trim() : null;
            if (!string.IsNullOrEmpty(saved) && Directory.Exists(saved)) return saved;
            // Campaigns\ (the campaign plugin), or Mods\ when UnderRailWorks is installed.
            return CampaignLocations.All(_game.GameDirectory).FirstOrDefault() ?? Path.Combine(CampaignLocations.Root(_game.GameDirectory), "MyCampaign");
        }

        private string _openCampaign;

        private void OpenCampaign()
        {
            _openCampaign = CampaignFolder;
            Items.UseCampaigns(_game, string.IsNullOrWhiteSpace(CampaignFolder) ? new string[0] : new[] { CampaignFolder });
            StatusCampaign.Text = "Campaign: " + Campaign;
            DialogBox.ItemsSource = new[] { "" }.Concat(Dialogs(Path.Combine(CampaignFolder, "data", "Dialogs"))).Concat(_gameDialogs).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            RefreshList(null);
            Show(null, null, true);
        }

        private void OnCampaignChanged(object sender, RoutedEventArgs e)
        {
            if (_game == null || string.Equals(_openCampaign, CampaignFolder, StringComparison.OrdinalIgnoreCase)) return;
            if (!ConfirmDiscard()) { CampaignBox.Text = _openCampaign; return; }
            try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); File.WriteAllText(SettingsFile, CampaignFolder); } catch (IOException) { }
            OpenCampaign();
        }

        private void OnBrowseCampaign(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Campaign folder (<game>\\Campaigns\\<name>)", SelectedPath = CampaignFolder })
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) { CampaignBox.Text = dialog.SelectedPath; OnCampaignChanged(null, null); }
        }

        private void SetStatus(string text) => Status.Text = text;

        // ================= Lists =================

        private sealed class Item
        {
            public CharacterEntry Entry { get; set; }
            public string Title { get; set; }
            public override string ToString() => Title;
        }

        private void RefreshList(string select)
        {
            var mine = Directory.Exists(CampaignFolder) ? _characters.Campaign(CampaignFolder).Where(c => c.Definition.StartsWith(@"Custom\" + Campaign + @"\", StringComparison.OrdinalIgnoreCase)).ToList() : new List<CharacterEntry>();
            var items = mine.Select(c =>
            {
                string name;
                try { name = _characters.Read(c.File).Name; } catch (Exception) { name = "(unreadable)"; }
                return new Item { Entry = c, Title = $"{name}   ·   {Path.GetFileName(c.Definition)}" };
            }).ToList();
            NpcList.SelectionChanged -= OnNpcSelected;
            NpcList.ItemsSource = items;
            NpcList.SelectedItem = items.FirstOrDefault(i => Path.GetFileName(i.Entry.Definition) == select);
            NpcList.SelectionChanged += OnNpcSelected;
            NpcCount.Text = items.Count == 0 ? "None yet: pick a game character (next tab) and press New NPC."
                : $"{items.Count} NPC{(items.Count == 1 ? "" : "s")}; the map editor's palette lists them under \"{Campaign}\".";
        }

        private void OnGameSearch(object sender, TextChangedEventArgs e)
        {
            var q = GameSearch.Text.Trim();
            // By file or by the name players see ("six" finds prototypes\characters\rahmumbra).
            GameList.ItemsSource = _gameCharacters.Where(c => q.Length == 0 || c.Definition.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || (c.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(c => new Item { Entry = c, Title = c.Title }).ToList();
        }

        private void OnNpcSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!(NpcList.SelectedItem is Item item)) return;
            var id = Path.GetFileName(item.Entry.Definition);
            if (id == _savedId && !_readOnly) return;
            if (!ConfirmDiscard()) { RefreshList(_savedId); return; }
            try { Show(_characters.Read(item.Entry), id, false, id, _characters.DialogOf(CampaignFolder, id), _characters.StoreOf(CampaignFolder, id)); }
            catch (Exception ex) { SetStatus($"Could not read {id}: {ex.Message}"); }
        }

        private void OnGameSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!(GameList.SelectedItem is Item item) || !ConfirmDiscard()) return;
            try
            {
                var npc = _characters.Read(item.Entry);
                Show(npc, null, true, null, npc.SourceDialog);
                SetStatus($"{item.Entry.Definition}: press New NPC to make your own from it." + (item.Entry.IsPrototype ? " (One of the game's ready-made NPCs.)" : item.Entry.Entity != null ? " (An NPC placed in that zone.)" : ""));
            }
            catch (Exception ex) { SetStatus($"Could not read {item.Entry.Definition}: {ex.Message}"); }
        }

        private void OnGameDoubleClick(object sender, MouseButtonEventArgs e) => OnNew(null, null);

        // ================= New, save, copy, delete =================

        private void OnNew(object sender, RoutedEventArgs e)
        {
            if (_game == null) return;
            if (!(GameList.SelectedItem is Item item)) { LeftTabs.SelectedIndex = 1; SetStatus("Pick the game character to start from, then press New NPC."); return; }
            if (!ConfirmDiscard()) return;
            var npc = _characters.Read(item.Entry);
            var id = UniqueId(Path.GetFileName(item.Entry.Definition).ToLowerInvariant());
            npc.Id = Campaign.ToLowerInvariant().Replace(' ', '_') + "_" + id;
            // A prototype's own dialog comes along (the game's: change it to your own).
            Show(npc, id, false, null, npc.SourceDialog);
            _dirty = true;
            UpdateButtons();
            SetStatus($"A new NPC from {item.Entry.Definition}. Give it a name and a character id, then Save.");
        }

        private string UniqueId(string name)
        {
            var id = new string(name.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray()).Trim('_');
            if (id.Length == 0) id = "npc";
            var taken = new HashSet<string>(_characters.Campaign(CampaignFolder).Select(c => Path.GetFileName(c.Definition)), StringComparer.OrdinalIgnoreCase);
            var result = id;
            for (int i = 2; taken.Contains(result); i++) result = $"{id}_{i}";
            return result;
        }

        private void OnSave(object sender, RoutedEventArgs e) => Save();

        private bool Save()
        {
            if (_npc == null || _readOnly) return false;
            var problem = Problem();
            if (problem != null) { SetStatus("Not saved: " + problem); return false; }
            try
            {
                _characters.Save(CampaignFolder, _fileId, _npc, _dialog, _store);
                _savedId = _fileId;
                _dirty = false;
                RefreshList(_fileId);
                Fill();
                UpdateButtons();
                SetStatus($"Saved {_npc.Name} into {Campaign}. In the map editor it's in the palette under \"{Campaign}\" (switch to the editor and back to refresh).");
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.ToString(), "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void OnCopy(object sender, RoutedEventArgs e)
        {
            if (_npc == null || _readOnly || !ConfirmDiscard()) return;
            var copy = _characters.Read(Characters.DefinitionFile(CampaignFolder, _savedId));
            var id = UniqueId(_savedId + "_copy");
            copy.Id = copy.Id + "_copy";
            copy.Name += " (copy)";
            Show(copy, id, false, null, _dialog, _store);
            _dirty = true;
            UpdateButtons();
            SetStatus($"A copy with the file id {id}: change the name and character id, then Save.");
        }

        private void OnRevert(object sender, RoutedEventArgs e)
        {
            if (_savedId == null) return;
            Show(_characters.Read(Characters.DefinitionFile(CampaignFolder, _savedId)), _savedId, false, _savedId, _characters.DialogOf(CampaignFolder, _savedId));
            SetStatus("Back to the saved version.");
        }

        private void OnDelete(object sender, RoutedEventArgs e)
        {
            if (_npc == null || _readOnly) return;
            if (_savedId != null)
            {
                if (MessageBox.Show(this, $"Delete {_npc.Name} from the campaign?\n\nCopies already placed in zones stay, but no longer update from it.", "Delete",
                        MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                _characters.Delete(CampaignFolder, _savedId);
            }
            _dirty = false;
            Show(null, null, true);
            RefreshList(null);
            SetStatus("Deleted.");
        }

        private bool ConfirmDiscard()
        {
            if (_npc == null || _readOnly || !_dirty) return true;
            var r = MessageBox.Show(this, $"Save {_npc.Name}?", "Unsaved NPC", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return r == MessageBoxResult.No || (r == MessageBoxResult.Yes && Save());
        }

        private void UpdateButtons()
        {
            bool mine = _npc != null && !_readOnly;
            SaveButton.IsEnabled = mine && (_dirty || _savedId == null);
            CopyButton.IsEnabled = DeleteButton.IsEnabled = mine;
            RevertButton.IsEnabled = mine && _dirty && _savedId != null;
            NewButton.IsEnabled = _game != null;
            Title = _npc == null ? "Underrail NPC Studio" : $"{_npc.Name}{(_readOnly ? "  (game character)" : _dirty ? "  •  unsaved" : "")}  —  Underrail NPC Studio";
        }

        // ================= Fields =================

        private void Show(Npc npc, string fileId, bool readOnly, string savedId = null, string dialog = null, string store = null)
        {
            _npc = npc; _fileId = fileId; _readOnly = readOnly; _savedId = savedId; _dialog = dialog; _store = store; _dirty = false;
            EmptyState.Visibility = npc == null ? Visibility.Visible : Visibility.Collapsed;
            PreviewPanel.Visibility = npc == null ? Visibility.Collapsed : Visibility.Visible;
            Inspector.Visibility = npc == null ? Visibility.Collapsed : Visibility.Visible;
            InspectorEmpty.Visibility = npc == null ? Visibility.Visible : Visibility.Collapsed;
            if (npc != null) Fill();
            UpdateButtons();
            QueuePreview();
        }

        private void Fill()
        {
            _filling = true;
            var n = _npc;
            ReadOnlyCard.Visibility = _readOnly ? Visibility.Visible : Visibility.Collapsed;
            foreach (var c in new Control[] { NameBox, CharacterIdBox, FileIdBox, GenderBox, LevelBox, FactionBox, ModelBox, PortraitBox, DialogBox })
                c.IsEnabled = !_readOnly;
            NameBox.Text = n.Name;
            CharacterIdBox.Text = n.Id;
            FileIdBox.Text = _fileId ?? "";
            FileIdBox.IsReadOnly = _savedId != null;
            GenderBox.ItemsSource = n.Genders;
            GenderBox.SelectedItem = n.Gender;
            LevelBox.Text = n.Level.ToString();
            FactionBox.Text = n.Faction ?? "";
            ModelBox.Text = n.Model ?? "";
            PortraitBox.Text = n.Portrait ?? "";
            DialogBox.Text = _dialog ?? "";
            StoreBox.IsEnabled = !_readOnly;
            StoreBox.ItemsSource = new[] { "" }.Concat(StoreDocument.Names(_game, CampaignFolder)).ToList();
            StoreBox.Text = _store ?? "";
            AttributeList.ItemsSource = n.Attributes.Select(StatRow).ToList();
            SkillList.ItemsSource = n.Skills.Select(StatRow).ToList();
            FillGear();
            _filling = false;
            ShowProblem();
            FilesText.Text = _readOnly || _fileId == null ? "" : "Files in the campaign:\n" +
                Characters.DefinitionFile(CampaignFolder, _fileId).Substring(CampaignFolder.Length).TrimStart('\\') + "\n" +
                Characters.BlueprintFile(CampaignFolder, _fileId).Substring(CampaignFolder.Length).TrimStart('\\');
        }

        private FrameworkElement StatRow(Stat stat)
        {
            var row = new DockPanel { Margin = new Thickness(2) };
            var box = new TextBox { Width = 52, Text = stat.Value.ToString(), IsEnabled = !_readOnly, ToolTip = stat.Name };
            box.TextChanged += (s, e) =>
            {
                if (_filling || _readOnly) return;
                if (int.TryParse(box.Text, out int v) && v >= 0 && v <= 300) { stat.Value = v; Changed(); }
            };
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(stat.Name) ? "?" : stat.Name, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Dim") });
            return row;
        }

        // ================= Gear =================

        private void FillGear()
        {
            var gear = new NpcGear(_game, _npc);
            GearAddRow.Visibility = _readOnly ? Visibility.Collapsed : Visibility.Visible;
            if (GearItemBox.ItemsSource == null) GearItemBox.ItemsSource = new Items(_game).Labels();
            Button Act(string text, string tip, Action action, string of = null)
            {
                var b = new Button { Content = text, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(4, 0, 0, 0), ToolTip = tip, IsEnabled = !_readOnly };
                if (of != null) System.Windows.Automation.AutomationProperties.SetName(b, $"{text} {of}");
                b.Click += (s, e) => GearChanged(action);
                DockPanel.SetDock(b, Dock.Right);
                return b;
            }
            FrameworkElement Row(string text, params Button[] buttons)
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                foreach (var b in buttons.Reverse()) row.Children.Add(b);
                row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                return row;
            }
            FrameworkElement None(string text) => new TextBlock { Text = text, Foreground = (Brush)FindResource("Dim"), FontStyle = FontStyles.Italic };

            WornList.Children.Clear();
            foreach (var w in gear.Worn.OrderBy(w => w.Slot))
                WornList.Children.Add(Row($"{w.Slot}: {w}", Act("Take off", "Into the bag", () => gear.Unequip(w), w.Path ?? w.Name)));
            if (WornList.Children.Count == 0) WornList.Children.Add(None("nothing (random gear may dress the NPC)"));

            CarriedList.Children.Clear();
            foreach (var c in gear.Carried)
            {
                var item = c;
                var count = new TextBox { Width = 44, Text = item.Stacks.ToString(), Margin = new Thickness(4, 0, 0, 0), IsEnabled = !_readOnly, ToolTip = "How many" };
                count.LostFocus += (s, e) => { if (int.TryParse(count.Text, out var n) && n >= 1 && n != item.Stacks) GearChanged(() => gear.SetStacks(item, n)); };
                DockPanel.SetDock(count, Dock.Right);
                var row = (DockPanel)Row(item.Name,
                    Act("Equip", "Put it on: the slot it fits (weapons, armor, helmet, belt, boots, shield; anything else a quick slot)", () =>
                    {
                        if (gear.Equip(item) == null) SetStatus($"{item.Name} fits no slot.");
                    }, item.Path ?? item.Name),
                    Act("Remove", "Take it out of the NPC's bag", () => gear.Remove(item), item.Path ?? item.Name));
                row.Children.Insert(row.Children.Count - 1, count);
                CarriedList.Children.Add(row);
            }
            if (CarriedList.Children.Count == 0) CarriedList.Children.Add(None("nothing"));

            RandomList.Children.Clear();
            foreach (var r in gear.Random)
                RandomList.Children.Add(Row(r.Words, Act("Remove", "The NPC won't roll this", () => gear.RemoveRandom(r), r.Words)));
            if (RandomList.Children.Count == 0) RandomList.Children.Add(None("none"));
        }

        private void GearChanged(Action change)
        {
            if (_readOnly || _npc == null) return;
            try { change(); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { SetStatus(ex.Message); }
            _filling = true;
            FillGear();
            _filling = false;
            Changed();
            QueuePreview();
        }

        private void OnAddGear(object sender, RoutedEventArgs e)
        {
            var info = new Items(_game).Resolve(GearItemBox.Text);
            if (info == null) { SetStatus("Pick an item from the list (type part of its name)."); return; }
            if (!int.TryParse(GearCountBox.Text, out var count) || count < 1) count = 1;
            GearChanged(() => new NpcGear(_game, _npc).Add(info.Path, count));
            SetStatus($"Added {count} × {info.Name}. Equip puts it on.");
        }

        private void OnFieldChanged(object sender, RoutedEventArgs e)
        {
            if (_filling || _npc == null || _readOnly) return;
            var n = _npc;
            n.Name = NameBox.Text.Trim();
            n.Id = CharacterIdBox.Text.Trim();
            if (_savedId == null) _fileId = FileIdBox.Text.Trim();
            if (GenderBox.SelectedItem is string g && g != n.Gender) n.Gender = g;
            if (int.TryParse(LevelBox.Text, out int level) && level >= 1 && level <= 30) n.Level = level;
            n.Faction = (FactionBox.SelectedItem as string ?? FactionBox.Text).Trim();
            var model = (ModelBox.SelectedItem as string ?? ModelBox.Text).Trim();
            if (model.Length > 0 && model != n.Model) { n.Model = model; QueuePreview(); }
            var portrait = (PortraitBox.SelectedItem as string ?? PortraitBox.Text).Trim();
            if (portrait != (n.Portrait ?? "")) { n.Portrait = portrait.Length == 0 ? null : portrait; QueuePreview(); }
            _dialog = (DialogBox.SelectedItem as string ?? DialogBox.Text).Trim();
            _store = (StoreBox.SelectedItem as string ?? StoreBox.Text).Trim();
            Changed();
        }

        private void Changed()
        {
            _dirty = true;
            ShowProblem();
            UpdateButtons();
            ShowInfo();
        }

        private void ShowInfo()
        {
            PreviewTitle.Text = _npc.Name;
            PreviewInfo.Text = $"level {_npc.Level} · {_npc.Gender.ToLowerInvariant()} · {(string.IsNullOrEmpty(_npc.Faction) ? "no faction" : _npc.Faction)} · body {_npc.Model}" +
                (string.IsNullOrEmpty(_dialog) ? "" : $" · talks: {_dialog}");
        }

        private string Problem()
        {
            var n = _npc;
            if (string.IsNullOrWhiteSpace(n.Name)) return "Give it a name.";
            if (string.IsNullOrWhiteSpace(n.Id) || n.Id.Any(char.IsWhiteSpace)) return "The character id must be one word (letters, digits, _), e.g. marta.";
            if (!CampaignAssets.IsValidId(_fileId)) return "The file id may only have letters, digits, _ and -.";
            if (_savedId == null && File.Exists(Characters.DefinitionFile(CampaignFolder, _fileId))) return $"The campaign already has an NPC with the file id '{_fileId}'.";
            if (!int.TryParse(LevelBox.Text, out int level) || level < 1 || level > 30) return "The level is 1 to 30.";
            if (ModelBox.ItemsSource is IEnumerable<string> bodies && !bodies.Contains(n.Model, StringComparer.OrdinalIgnoreCase)) return $"The game has no body '{n.Model}'.";
            if (!string.IsNullOrEmpty(_dialog) && !((IEnumerable<string>)DialogBox.ItemsSource).Contains(_dialog, StringComparer.OrdinalIgnoreCase))
                return $"There is no dialog '{_dialog}' yet (data\\Dialogs\\{_dialog}.udlg): it's saved anyway, but talking does nothing until it exists.";
            if (!string.IsNullOrEmpty(_store) && !StoreDocument.Exists(_game, CampaignFolder, _store))
                return $"There is no store '{_store}' yet: make it with Stores, or the merchant has nothing to sell.";
            return null;
        }

        private void ShowProblem()
        {
            var problem = _npc == null || _readOnly ? null : Problem();
            ProblemCard.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
            ProblemText.Text = problem ?? "";
        }

        // ================= Preview =================

        private void QueuePreview()
        {
            if (_previewQueued) return;
            _previewQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { _previewQueued = false; RenderPreview(); }), DispatcherPriority.Background);
        }

        private void RenderPreview()
        {
            if (_npc == null) return;
            ShowInfo();
            try
            {
                var entity = _characters.Build(_npc, _blueprints);
                var picture = _renderer.Preview(entity);
                SpriteImage.Source = picture == null ? null : Bitmap(picture.Value.Texture, picture.Value.Source);
            }
            catch (Exception ex) { SpriteImage.Source = null; SetStatus("Preview failed: " + ex.Message); }
            var portrait = _characters.PortraitFile(_npc.Portrait);
            try
            {
                if (portrait == null) PortraitImage.Source = null;
                else
                {
                    var (w, h, pixels) = Xnb.ReadTexture(portrait);
                    PortraitImage.Source = Bitmap(new Texture { Width = w, Height = h, Pixels = pixels.Select(p => p.PackedValue).ToArray() }, new XRectangle(0, 0, w, h));
                }
            }
            catch (Exception) { PortraitImage.Source = null; }
        }

        private static BitmapSource Bitmap(Texture t, XRectangle r)
        {
            r = XRectangle.Intersect(r, new XRectangle(0, 0, t.Width, t.Height));
            if (r.Width <= 0 || r.Height <= 0) return null;
            var pixels = new uint[r.Width * r.Height];
            for (int y = 0; y < r.Height; y++)
                for (int x = 0; x < r.Width; x++)
                {
                    uint p = t.Pixels[(r.Y + y) * t.Width + r.X + x];
                    pixels[y * r.Width + x] = (p & 0xFF00FF00) | ((p & 0xFF) << 16) | ((p >> 16) & 0xFF);
                }
            var bmp = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, r.Width * 4);
            bmp.Freeze();
            return bmp;
        }

        // ================= Dialogs =================

        private void OnDialogs(object sender, RoutedEventArgs e) => OpenDialogs(null);

        private void OnEditDialog(object sender, RoutedEventArgs e)
        {
            if (_npc == null) return;
            OpenDialogs(string.IsNullOrWhiteSpace(_dialog) ? null : _dialog);
        }

        /// <summary>The dialog editor; a dialog saved there becomes the shown NPC's dialog if it had none or had that one.</summary>
        private void OpenDialogs(string open)
        {
            if (_game == null) return;
            var window = new DialogWindow(_game, CampaignFolder, _readOnly ? null : _npc?.Id, open) { Owner = this };
            var forNpc = _readOnly ? null : _npc;
            window.Saved += name =>
            {
                DialogBox.ItemsSource = new[] { "" }.Concat(Dialogs(Path.Combine(CampaignFolder, "data", "Dialogs"))).Concat(_gameDialogs).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (forNpc != null && _npc == forNpc && (string.IsNullOrWhiteSpace(_dialog) || _dialog == open))
                {
                    _dialog = name;
                    _filling = true; DialogBox.Text = name; _filling = false;
                    Changed();
                    SetStatus($"{_npc.Name} now talks with {name}: save the NPC to keep it.");
                }
            };
            window.Show();
        }

        // ================= Keyboard, help =================

        private void OnKey(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.S) { Save(); e.Handled = true; }
            else if (e.Key == Key.F1) { OnHelp(null, null); e.Handled = true; }
        }

        private void OnHelp(object sender, RoutedEventArgs e) => UI.HelpWindow.Show(this, "Help — Underrail NPC Studio", NpcHelp.Pages);

        private void OnStores(object sender, RoutedEventArgs e)
        {
            if (_game == null) return;
            UI.StoreWindow.Show(this, _game, CampaignFolder, () =>
            {
                _filling = true;
                var keep = StoreBox.Text;
                StoreBox.ItemsSource = new[] { "" }.Concat(StoreDocument.Names(_game, CampaignFolder)).ToList();
                StoreBox.Text = keep;
                _filling = false;
            }, string.IsNullOrWhiteSpace(_store) ? null : _store);
        }

        private void OnPackage(object sender, RoutedEventArgs e) { if (_game != null) UI.PackageWindow.Show(this, _game, CampaignFolder); }

        private void OnItems(object sender, RoutedEventArgs e)
        {
            if (_game == null) return;
            if (string.IsNullOrWhiteSpace(CampaignFolder)) { SetStatus("Choose a campaign folder first (Campaign box)."); return; }
            // Gear pickers list item labels: refresh them after a save.
            UI.ItemWindow.Show(this, _game, CampaignFolder, () => GearItemBox.ItemsSource = new Items(_game).Labels());
        }

        private void OnQuests(object sender, RoutedEventArgs e) => UI.QuestWindow.Show(this, CampaignFolder, null);
    }
}
