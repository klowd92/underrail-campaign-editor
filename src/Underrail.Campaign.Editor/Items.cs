using System;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Editor
{
    /// <summary>A palette entry for the list: title, kind, and a thumbnail drawn the first time it is shown.</summary>
    internal sealed class PaletteItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private readonly Func<Blueprint, BitmapSource> _thumbnail;
        private BitmapSource _image;
        private bool _drawn;

        public PaletteItem(Blueprint blueprint, Func<Blueprint, BitmapSource> thumbnail)
        {
            Blueprint = blueprint;
            _thumbnail = thumbnail;
            var parts = blueprint.Path.Split('\\');
            bool own = blueprint.Source != "game";
            // The campaign's own items (made in the asset studio) under the campaign's name, the game's by folder.
            Category = own ? blueprint.Source : parts.Length > 1 ? parts[0] : "other";
            Title = string.IsNullOrWhiteSpace(blueprint.Name) ? parts[parts.Length - 1] : blueprint.Name;
            Subtitle = (blueprint.Area != null ? $"area {blueprint.Area.GetLength(0)}×{blueprint.Area.GetLength(1)} tiles" : KindOf(blueprint))
                + " · " + (own ? "your campaign · " + parts[parts.Length - 1] : blueprint.Path);
        }

        public Blueprint Blueprint { get; }
        public string Category { get; }
        public string Title { get; }
        public string Subtitle { get; }

        /// <summary>An icon for items without a sprite of their own (NPCs, effects).</summary>
        public string Glyph
        {
            get
            {
                switch (Blueprint.Template)
                {
                    case "ChT": case "ChPlT": case "ChGrPlT": return "\uE77B";  // contact (person)
                    case "EfT": return "\uE945";                                 // lightning bolt
                    case "ProtoEn": return "\uE8F1";                             // library
                    default: return "\uE7B3";                                    // picture
                }
            }
        }

        /// <summary>Drawn in the background the first time the list shows it (NPCs are built by their template first: ~70 ms).</summary>
        public BitmapSource Thumbnail
        {
            get
            {
                if (!_drawn)
                {
                    _drawn = true;
                    System.Windows.Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                    {
                        _image = _thumbnail(Blueprint);
                        _image?.Freeze();
                        if (_image != null) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
                    }));
                }
                return _image;
            }
        }

        /// <summary>What a blueprint's template makes, in words.</summary>
        public static string KindOf(Blueprint b)
        {
            switch (b.Template)
            {
                case "TrT": return "floor";
                case "WlT": return "wall";
                case "SiObT": return "object";
                case "ChT": case "ChPlT": case "ChGrPlT": return "NPC / creature";
                case "CntT": return "container";
                case "DrT": return "door";
                case "CmpObT": return "door / composite";
                case "EfT": return "effect";
                case "RmT": return "remains";
                case "OCUsT": return "usable object";
                default: return b.Template ?? "?";
            }
        }
    }

    /// <summary>A zone for the Zones tab.</summary>
    internal sealed class ZoneItem
    {
        private static readonly Brush Game = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAE));
        private static readonly Brush Campaign = new SolidColorBrush(Color.FromRgb(0xF0, 0xA0, 0x28));

        public ZoneItem(ZoneEntry entry) => Entry = entry;

        public ZoneEntry Entry { get; }
        public string Name => Entry.Name;
        public string DisplayName => Entry.DisplayName ?? "(no locale definition)";
        public string Source => Entry.Source;
        public Brush BadgeBrush => Entry.Source == "game" ? Game : Campaign;
    }
}
