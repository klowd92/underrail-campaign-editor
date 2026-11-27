using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core.Rendering
{
    /// <summary>
    /// A sprite model (.mu, tag MU): a texture cut into equal frames. Frame (fx, fy) is the rectangle
    /// (Origin + (fx, fy) * FrameSize, FrameSize). The sprite is drawn with its top-left at screen position − Anchor.
    /// </summary>
    public sealed class SpriteModel
    {
        public string Name;
        public string Texture;      // MU:T, relative to data, without .xnb
        public Point FrameSize;     // MU:S
        public Point Origin;        // MU:UO
        public Vector2 Anchor;      // MU:TO
        public Point Frames;        // MU:MS, the last frame index on each axis (requested frames are clamped to it)

        public Rectangle Source(Point frame)
        {
            frame = new Point(Math.Min(frame.X, Frames.X), Math.Min(frame.Y, Frames.Y));
            return new Rectangle(Origin.X + frame.X * FrameSize.X, Origin.Y + frame.Y * FrameSize.Y, FrameSize.X, FrameSize.Y);
        }
    }

    /// <summary>A decoded texture: premultiplied pixels, packed like XNA's Color (R in the low byte, A in the high byte).</summary>
    public sealed class Texture
    {
        public int Width, Height;
        public uint[] Pixels;
    }

    /// <summary>
    /// The game's sprite models and textures, looked up the way its model library does: models by their path below
    /// data\Meta\Materialization\Locale without extension ("Floor\CaveLux"); .mux files hold several models each, named
    /// "&lt;path without \_agg&gt;\&lt;model name&gt;" (creature models: "ag1\a1").
    /// </summary>
    public sealed class SpriteLibrary
    {
        private readonly GameRuntime _game;
        private readonly string _root;
        private readonly Dictionary<string, string> _gameModelFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _modelFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SpriteModel> _models = new Dictionary<string, SpriteModel>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _complexFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _loadedComplexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Texture> _textures = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);

        public SpriteLibrary(GameRuntime game)
        {
            _game = game;
            _root = Path.Combine(game.DataDirectory, @"Meta\Materialization\Locale");
            foreach (var file in Directory.GetFiles(_root, "*.mu", SearchOption.AllDirectories))
                _gameModelFiles[Key(_root, file)] = _modelFiles[Key(_root, file)] = file;
            foreach (var file in Directory.GetFiles(_root, "*.mux", SearchOption.AllDirectories))
                _complexFiles[Key(_root, file).Replace(@"\_agg", "")] = file;
        }

        /// <summary>Overlay folders searched before the game's data folder (campaign content), each mirroring data\.</summary>
        public List<string> OverlayDataFolders { get; } = new List<string>();

        /// <summary>
        /// Lays campaigns over the game, as the plugin does in the game: their sprite models (data\Meta\Materialization\Locale\*.mu)
        /// and textures (data\**\*.xnb) come first. Also forgets everything loaded, so call it again after a campaign's art changed.
        /// </summary>
        public void SetCampaigns(IEnumerable<string> campaignFolders)
        {
            OverlayDataFolders.Clear();
            _modelFiles.Clear();
            foreach (var kv in _gameModelFiles) _modelFiles[kv.Key] = kv.Value;
            foreach (var campaign in campaignFolders.Reverse())
            {
                var data = Path.Combine(campaign, "data");
                OverlayDataFolders.Insert(0, data);
                var root = Path.Combine(data, @"Meta\Materialization\Locale");
                if (Directory.Exists(root))
                    foreach (var file in Directory.GetFiles(root, "*.mu", SearchOption.AllDirectories))
                        _modelFiles[Key(root, file)] = file;
            }
            _models.Clear();
            _textures.Clear();
            _loadedComplexes.Clear();
        }

        public SpriteModel Model(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            if (_models.TryGetValue(name, out var model))
                return model;
            if (_modelFiles.TryGetValue(name, out var file))
                model = FromGame(_game.Read(file, "MU"));
            else
            {
                // A creature model: load the complex named by the path's folder, then look again.
                var folder = Path.GetDirectoryName(name);
                if (!string.IsNullOrEmpty(folder) && _complexFiles.TryGetValue(folder, out var complex) && _loadedComplexes.Add(folder))
                {
                    foreach (var unit in ((IEnumerable)_game.Read(complex, "MUX").Get("MUX:U")).Cast<object>())
                    {
                        var m = FromGame(unit);
                        _models[Path.Combine(folder, m.Name)] = m;
                    }
                    _models.TryGetValue(name, out model);
                }
            }
            _models[name] = model;
            return model;
        }

        /// <summary>The names of every single-model file (.mu) the game and the campaigns have, e.g. "Objects\Natural\ClassicRock".</summary>
        public IEnumerable<string> ModelNames => _modelFiles.Keys;

        /// <summary>Defines (or replaces) a model and its texture in memory, e.g. art being made that isn't saved yet.</summary>
        public void Define(string modelName, SpriteModel model, Texture texture)
        {
            _models[modelName] = model;
            _textures[model.Texture] = texture;
        }

        /// <summary>Names of the models in a creature model complex (e.g. "ag1" → "ag1\a1", ...).</summary>
        public IEnumerable<string> ComplexModels(string complex)
        {
            Model(Path.Combine(complex, "?"));
            return _models.Keys.Where(k => k.StartsWith(complex + "\\", StringComparison.OrdinalIgnoreCase) && _models[k] != null).ToList();
        }

        /// <summary>A texture by its path relative to data without extension ("Locale\Floor\CaveLux"); null if missing.</summary>
        public Texture Texture(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            if (_textures.TryGetValue(path, out var texture))
                return texture;
            var file = OverlayDataFolders.Select(d => Path.Combine(d, path + ".xnb")).FirstOrDefault(File.Exists)
                ?? Path.Combine(_game.DataDirectory, path + ".xnb");
            if (File.Exists(file))
            {
                var (w, h, pixels) = Xnb.ReadTexture(file);
                var packed = new uint[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                    packed[i] = pixels[i].PackedValue;
                texture = new Texture { Width = w, Height = h, Pixels = packed };
            }
            _textures[path] = texture;
            return texture;
        }

        private static string Key(string root, string file) => Path.ChangeExtension(file.Substring(root.Length).TrimStart('\\'), null);

        private static SpriteModel FromGame(object mu) => new SpriteModel
        {
            Name = (string)mu.Get("MU:N"),
            Texture = (string)mu.Get("MU:T"),
            FrameSize = (Point)mu.Get("MU:S"),
            Origin = (Point)mu.Get("MU:UO"),
            Anchor = (Vector2)mu.Get("MU:TO"),
            Frames = (Point)mu.Get("MU:MS"),
        };
    }
}
