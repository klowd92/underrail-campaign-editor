using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core.Rendering;
using Point = Microsoft.Xna.Framework.Point;

namespace Underrail.Campaign.Core
{
    /// <summary>What a palette item builds: the game template that turns it into an entity.</summary>
    public enum AssetKind
    {
        Object,   // SiObT: scenery, one tile or more
        Floor,    // TrT: a 96×48 floor tile; its frames are variants the game picks from
        Wall,     // WlT: 6×2 frames (a third row: variants) that walls pick from their neighbours
    }

    /// <summary>
    /// A palette item of a campaign: its sprite (a texture and a sprite model, or a game model) and its blueprint.
    /// Files (below the campaign's data folder; &lt;c&gt; = the campaign's folder name, &lt;id&gt; = <see cref="Id"/>):
    /// Locale\Custom\&lt;c&gt;\&lt;id&gt;.xnb, Meta\Materialization\Locale\Custom\&lt;c&gt;\&lt;id&gt;.mu,
    /// Meta\Playfield\Blueprints\Locale\Custom\&lt;c&gt;\&lt;id&gt;.upeb.
    /// </summary>
    public sealed class Asset
    {
        public string Id;                     // file name, no spaces needed but allowed: letters, digits, _ and -
        public string Name;                   // shown in the palette
        public AssetKind Kind;
        public string SubCategory;            // EB:SC, e.g. Custom.Furniture
        public string GameModel;              // a game sprite model instead of an own image (no texture, no .mu written)

        // Own sprite: the image is cut into Columns × Rows frames of equal size.
        public Texture Image;                 // premultiplied, null when the asset uses a game model or wasn't loaded
        public int Columns = 1, Rows = 1;
        public Vector2 Anchor;                // MU:TO: top-left of the tile's 96×48 box inside a frame, in pixels

        // Behaviour in the game.
        public Vector3 Size = new Vector3(1, 1, 1);  // tiles covered (x, y) and height
        public List<int> Formation = new List<int>(); // tile formation codes (ZoneCheck.BlocksWalking)
        public int? VisualPriority;
        public bool IsGround;
        public bool IsFloor;                  // drawn with the floor, under everything (the game's big rugs, water)

        // Area (floors): the frames are a Columns × Rows grid of tiles of one picture, placed together as a block;
        // Area[x, y] says which tiles are placed (empty parts of the picture are left out). Null for ordinary floors.
        public bool[,] Area;

        // Animation (objects): the frames play in a loop, row by row (the game's SimpleAnimation).
        public bool Animated;
        public int StepMilliseconds = 120;    // how long each frame shows
        public bool RandomStart = true;       // copies don't play in step

        public Point FrameSize => Image == null ? Point.Zero : new Point(Image.Width / Math.Max(1, Columns), Image.Height / Math.Max(1, Rows));
        public string Template => Kind == AssetKind.Floor ? "TrT" : Kind == AssetKind.Wall ? "WlT" : "SiObT";

        public override string ToString() => Name ?? Id;
    }

    /// <summary>Reads and writes a campaign's own palette items (see <see cref="Asset"/>).</summary>
    public sealed class CampaignAssets
    {
        public const int TileWidth = 96, TileHeight = 48;

        private readonly GameRuntime _game;

        public CampaignAssets(GameRuntime game, string campaignFolder)
        {
            _game = game;
            CampaignFolder = campaignFolder;
            Campaign = Path.GetFileName(campaignFolder.TrimEnd('\\'));
        }

        public string CampaignFolder { get; }
        public string Campaign { get; }
        private string DataFolder => Path.Combine(CampaignFolder, "data");

        /// <summary>The model name the game looks up (and entities store): Custom\&lt;campaign&gt;\&lt;id&gt;.</summary>
        public string ModelName(string id) => $@"Custom\{Campaign}\{id}";
        /// <summary>The texture path the model names: below data, without extension.</summary>
        public string TexturePath(string id) => $@"Locale\Custom\{Campaign}\{id}";
        public string TextureFile(string id) => Path.Combine(DataFolder, TexturePath(id) + ".xnb");
        public string ModelFile(string id) => Path.Combine(DataFolder, @"Meta\Materialization\Locale", ModelName(id) + ".mu");
        public string BlueprintFolder => Path.Combine(DataFolder, @"Meta\Playfield\Blueprints\Locale\Custom", Campaign);
        public string BlueprintFile(string id) => Path.Combine(BlueprintFolder, id + ".upeb");

        /// <summary>
        /// A blueprint property only the campaign tools read (the game's templates read properties by name and ignore others):
        /// an area floor's tiles, rows separated by ';', '1' = placed, e.g. "0110;1111".
        /// </summary>
        public const string AreaProperty = "CampaignArea";

        public static string EncodeArea(bool[,] area)
            => string.Join(";", Enumerable.Range(0, area.GetLength(1)).Select(y => new string(Enumerable.Range(0, area.GetLength(0)).Select(x => area[x, y] ? '1' : '0').ToArray())));

        public static bool[,] DecodeArea(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var rows = text.Split(';');
            var area = new bool[rows.Max(r => r.Length), rows.Length];
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                    area[x, y] = rows[y][x] == '1';
            return area;
        }

        /// <summary>
        /// The part of a picture inside its blank margins: margins are what matches the corners (transparent, or one solid colour
        /// such as the black or white background image generators add). Null when the corners differ or nothing would be cut.
        /// </summary>
        public static Microsoft.Xna.Framework.Rectangle? ContentBounds(Texture t)
        {
            var corners = new[] { t.Pixels[0], t.Pixels[t.Width - 1], t.Pixels[(t.Height - 1) * t.Width], t.Pixels[t.Height * t.Width - 1] };
            bool Close(uint p, uint q)
            {
                if ((p >> 24) < 16 && (q >> 24) < 16) return true;   // both (nearly) transparent
                for (int shift = 0; shift < 32; shift += 8)
                    if (Math.Abs((int)((p >> shift) & 0xFF) - (int)((q >> shift) & 0xFF)) > 12) return false;
                return true;
            }
            if (!corners.All(c => Close(c, corners[0]))) return null;
            int left = t.Width, top = t.Height, right = -1, bottom = -1;
            for (int y = 0; y < t.Height; y++)
                for (int x = 0; x < t.Width; x++)
                    if (!Close(t.Pixels[y * t.Width + x], corners[0]))
                    {
                        if (x < left) left = x;
                        if (x > right) right = x;
                        if (y < top) top = y;
                        if (y > bottom) bottom = y;
                    }
            if (right < 0) return null;
            var r = new Microsoft.Xna.Framework.Rectangle(left, top, right - left + 1, bottom - top + 1);
            return r.Width * r.Height > t.Width * t.Height * 0.97 ? (Microsoft.Xna.Framework.Rectangle?)null : r;
        }

        public static Texture Crop(Texture t, Microsoft.Xna.Framework.Rectangle r)
        {
            var result = new Texture { Width = r.Width, Height = r.Height, Pixels = new uint[r.Width * r.Height] };
            for (int y = 0; y < r.Height; y++)
                Array.Copy(t.Pixels, (r.Y + y) * t.Width + r.X, result.Pixels, y * r.Width, r.Width);
            return result;
        }

        /// <summary>Draws <paramref name="under"/> (a 96×48 floor frame) beneath each frame of a floor picture: fills its empty parts.</summary>
        public static void FillUnder(Texture floors, Texture under, Microsoft.Xna.Framework.Rectangle source)
        {
            for (int fy = 0; fy < floors.Height / TileHeight; fy++)
                for (int fx = 0; fx < floors.Width / TileWidth; fx++)
                    for (int y = 0; y < TileHeight; y++)
                        for (int x = 0; x < TileWidth; x++)
                        {
                            int i = (fy * TileHeight + y) * floors.Width + fx * TileWidth + x;
                            uint top = floors.Pixels[i], bottom = under.Pixels[(source.Y + y) * under.Width + source.X + x];
                            uint ka = 255 - (top >> 24);
                            uint Mix(int shift) => Math.Min(255, ((top >> shift) & 0xFF) + (((bottom >> shift) & 0xFF) * ka + 127) / 255);
                            floors.Pixels[i] = Mix(0) | (Mix(8) << 8) | (Mix(16) << 16) | (Mix(24) << 24);
                        }
        }

        public static bool IsValidId(string id)
            => !string.IsNullOrWhiteSpace(id) && id.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-');

        // ----- Images -----

        /// <summary>Loads a PNG (or any image GDI+ reads) as premultiplied pixels.</summary>
        public static Texture LoadImage(string path)
        {
            using (var source = new Bitmap(path))
            using (var bmp = source.Clone(new System.Drawing.Rectangle(0, 0, source.Width, source.Height), PixelFormat.Format32bppArgb))
            {
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var argb = new int[bmp.Width * bmp.Height];
                for (int y = 0; y < bmp.Height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, argb, y * bmp.Width, bmp.Width);
                bmp.UnlockBits(data);
                var pixels = new uint[argb.Length];
                for (int i = 0; i < argb.Length; i++)
                {
                    uint p = (uint)argb[i];
                    uint a = p >> 24, r = (p >> 16) & 0xFF, g = (p >> 8) & 0xFF, b = p & 0xFF;
                    r = (r * a + 127) / 255; g = (g * a + 127) / 255; b = (b * a + 127) / 255;
                    pixels[i] = r | (g << 8) | (b << 16) | (a << 24);  // XNA Color: R in the low byte
                }
                return new Texture { Width = bmp.Width, Height = bmp.Height, Pixels = pixels };
            }
        }

        /// <summary>Saves part of a texture as a PNG with straight alpha (e.g. a game sprite's frames, to draw over).</summary>
        public static void SavePng(Texture texture, Microsoft.Xna.Framework.Rectangle source, string path)
        {
            using (var bmp = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb))
            {
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, source.Width, source.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var row = new int[source.Width];
                for (int y = 0; y < source.Height; y++)
                {
                    for (int x = 0; x < source.Width; x++)
                    {
                        uint p = texture.Pixels[(source.Y + y) * texture.Width + source.X + x];
                        uint a = p >> 24, r = p & 0xFF, g = (p >> 8) & 0xFF, b = (p >> 16) & 0xFF;
                        if (a > 0 && a < 255) { r = Math.Min(255, r * 255 / a); g = Math.Min(255, g * 255 / a); b = Math.Min(255, b * 255 / a); }
                        row[x] = (int)((a << 24) | (r << 16) | (g << 8) | b);
                    }
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, source.Width);
                }
                bmp.UnlockBits(data);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        /// <summary>
        /// Turns square, top-down tiles (a picture cut into <paramref name="columns"/> × <paramref name="rows"/> squares, e.g. a
        /// 64×64 cobblestone texture) into the game's floor tiles: each square becomes a 96×48 diamond, turned 45° and squashed as
        /// the game's view sees the ground. The diamond's edge is the game's own (rows widen by 4 pixels, hard alpha), and sampling
        /// wraps around, so seamless textures stay seamless.
        /// </summary>
        public static Texture SquareToIsometric(Texture source, int columns, int rows)
        {
            int cw = source.Width / columns, ch = source.Height / rows;
            const int W = TileWidth, H = TileHeight;
            // A diamond's side covers about 68 output pixels: average bigger squares down first (to about twice that), else the
            // few pixels each output pixel samples turn fine detail into noise.
            int k = Math.Max(1, Math.Min(cw, ch) / 136);
            var cells = new Texture[columns, rows];
            for (int cy = 0; cy < rows; cy++)
                for (int cx = 0; cx < columns; cx++)
                    cells[cx, cy] = Shrink(source, cx * cw, cy * ch, cw, ch, k);
            var result = new Texture { Width = columns * W, Height = rows * H, Pixels = new uint[columns * W * rows * H] };
            for (int cy = 0; cy < rows; cy++)
                for (int cx = 0; cx < columns; cx++)
                    for (int y = 0; y < H; y++)
                    {
                        int half = y < H / 2 ? 2 * (y + 1) : 2 * (H - y);
                        for (int x = W / 2 - half; x < W / 2 + half; x++)
                        {
                            // Screen offset from the tile's top corner → position on the square (0..1): x − y = X / 48, x + y = Y / 24.
                            double sx = x + 0.5 - W / 2.0, sy = y + 0.5;
                            double u = (sx / (W / 2.0) + sy / (H / 2.0)) / 2, v = (sy / (H / 2.0) - sx / (W / 2.0)) / 2;
                            var cell = cells[cx, cy];
                            result.Pixels[(cy * H + y) * result.Width + cx * W + x] = Sample(cell, 0, 0, cell.Width, cell.Height, u * cell.Width - 0.5, v * cell.Height - 0.5);
                        }
                    }
            return result;
        }

        /// <summary>
        /// Turns a top-down picture of a whole area (a map) into floor tiles: the picture is spread over
        /// <paramref name="tilesX"/> × <paramref name="tilesY"/> tiles and each tile's part becomes one 96×48 diamond frame,
        /// frame (x, y) for tile (x, y). Unlike <see cref="SquareToIsometric"/> the sampling runs across tile borders, so
        /// neighbouring tiles continue into each other; beyond the picture's edge it is transparent.
        /// <paramref name="coverage"/> gets each tile's opaque share (0..1), to leave out empty tiles.
        /// </summary>
        public static Texture MapToIsometric(Texture source, int tilesX, int tilesY, out float[,] coverage)
        {
            const int W = TileWidth, H = TileHeight;
            int k = Math.Max(1, (int)Math.Min(source.Width / (double)tilesX, source.Height / (double)tilesY) / 136);
            source = Shrink(source, 0, 0, source.Width, source.Height, k);
            double cw = source.Width / (double)tilesX, ch = source.Height / (double)tilesY;
            var result = new Texture { Width = tilesX * W, Height = tilesY * H, Pixels = new uint[tilesX * W * tilesY * H] };
            coverage = new float[tilesX, tilesY];
            for (int ty = 0; ty < tilesY; ty++)
                for (int tx = 0; tx < tilesX; tx++)
                {
                    double opaque = 0; int count = 0;
                    for (int y = 0; y < H; y++)
                    {
                        int half = y < H / 2 ? 2 * (y + 1) : 2 * (H - y);
                        for (int x = W / 2 - half; x < W / 2 + half; x++)
                        {
                            double sx = x + 0.5 - W / 2.0, sy = y + 0.5;
                            double u = (sx / (W / 2.0) + sy / (H / 2.0)) / 2, v = (sy / (H / 2.0) - sx / (W / 2.0)) / 2;
                            var p = SampleClamped(source, (tx + u) * cw - 0.5, (ty + v) * ch - 0.5);
                            result.Pixels[(ty * H + y) * result.Width + tx * W + x] = p;
                            opaque += (p >> 24) / 255.0; count++;
                        }
                    }
                    coverage[tx, ty] = (float)(opaque / count);
                }
            return result;
        }

        /// <summary>A part of a texture made <paramref name="k"/> times smaller by averaging k × k blocks (premultiplied, so exact).</summary>
        private static Texture Shrink(Texture t, int ox, int oy, int w, int h, int k)
        {
            int nw = Math.Max(1, w / k), nh = Math.Max(1, h / k);
            var result = new Texture { Width = nw, Height = nh, Pixels = new uint[nw * nh] };
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    long r = 0, g = 0, b = 0, a = 0; int n = 0;
                    for (int j = 0; j < k && y * k + j < h; j++)
                        for (int i = 0; i < k && x * k + i < w; i++)
                        {
                            uint p = t.Pixels[(oy + y * k + j) * t.Width + ox + x * k + i];
                            r += p & 0xFF; g += (p >> 8) & 0xFF; b += (p >> 16) & 0xFF; a += p >> 24; n++;
                        }
                    result.Pixels[y * nw + x] = (uint)(r / n) | ((uint)(g / n) << 8) | ((uint)(b / n) << 16) | ((uint)(a / n) << 24);
                }
            return result;
        }

        /// <summary>Bilinear sample of a premultiplied texture; outside it, transparent.</summary>
        private static uint SampleClamped(Texture t, double x, double y)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            double r = 0, g = 0, b = 0, a = 0;
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                {
                    int px = x0 + i, py = y0 + j;
                    if (px < 0 || py < 0 || px >= t.Width || py >= t.Height) continue;
                    double weight = (i == 0 ? 1 - fx : fx) * (j == 0 ? 1 - fy : fy);
                    uint p = t.Pixels[py * t.Width + px];
                    r += weight * (p & 0xFF); g += weight * ((p >> 8) & 0xFF); b += weight * ((p >> 16) & 0xFF); a += weight * (p >> 24);
                }
            return (uint)Math.Round(r) | ((uint)Math.Round(g) << 8) | ((uint)Math.Round(b) << 16) | ((uint)Math.Round(a) << 24);
        }

        /// <summary>Bilinear sample of a cell of a premultiplied texture, wrapping around the cell's edges.</summary>
        private static uint Sample(Texture t, int ox, int oy, int w, int h, double x, double y)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            double r = 0, g = 0, b = 0, a = 0;
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                {
                    double weight = (i == 0 ? 1 - fx : fx) * (j == 0 ? 1 - fy : fy);
                    int px = ((x0 + i) % w + w) % w, py = ((y0 + j) % h + h) % h;
                    uint p = t.Pixels[(oy + py) * t.Width + ox + px];
                    r += weight * (p & 0xFF); g += weight * ((p >> 8) & 0xFF); b += weight * ((p >> 16) & 0xFF); a += weight * (p >> 24);
                }
            return (uint)Math.Round(r) | ((uint)Math.Round(g) << 8) | ((uint)Math.Round(b) << 16) | ((uint)Math.Round(a) << 24);
        }

        // ----- Kinds: the usual frames, anchor and blocking (the studio's and ctool import's defaults) -----

        /// <summary>Already the game's floor shape: 96×48 frames whose corners are transparent (diamonds).</summary>
        public static bool LooksIsometric(Texture image)
        {
            if (image.Width % TileWidth != 0 || image.Height % TileHeight != 0) return false;
            for (int y = 0; y < image.Height; y += TileHeight)
                for (int x = 0; x < image.Width; x += TileWidth)
                    if (image.Pixels[y * image.Width + x] >> 24 != 0 || image.Pixels[(y + TileHeight - 1) * image.Width + x + TileWidth - 1] >> 24 != 0)
                        return false;
            return true;
        }

        /// <summary>Switches an asset to a kind, with that kind's usual frames, anchor and blocking.</summary>
        public static void SetKind(Asset a, AssetKind kind)
        {
            a.Kind = kind;
            if (a.Image == null) return;
            if (kind == AssetKind.Floor)
            {
                if (LooksIsometric(a.Image))
                {
                    a.Columns = a.Image.Width / TileWidth;
                    a.Rows = a.Image.Height / TileHeight;
                }
                else
                {
                    // Square, top-down textures: one square, or several side by side (or stacked), each to become a tile.
                    var (w, h) = (a.Image.Width, a.Image.Height);
                    (a.Columns, a.Rows) = w % h == 0 ? (w / h, 1) : h % w == 0 ? (1, h / w) : (1, 1);
                }
                a.Anchor = Vector2.Zero;
                a.Formation = new List<int>();
            }
            else if (kind == AssetKind.Wall)
            {
                // 6 × 2 frames are all the joins; a third row may hold extra variants (placed by hand). The game's are 96×150.
                a.Columns = 6;
                a.Rows = a.Image.Height % 3 == 0 && Math.Abs(a.Image.Height / 3 - 150) < Math.Abs(a.Image.Height / 2 - 150) ? 3 : 2;
                a.Anchor = new Vector2(0, Math.Max(0, a.Image.Height / a.Rows - TileHeight));
                a.Formation = new List<int> { 0, 1, 2, 17 };
            }
            else
            {
                if (a.Columns < 1 || a.Image.Width % a.Columns != 0) a.Columns = 1;
                if (a.Rows < 1 || a.Image.Height % a.Rows != 0) a.Rows = 1;
                if (a.Formation.Count == 0) a.Formation = new List<int> { 1 };
                AutoAnchor(a);
            }
        }

        /// <summary>
        /// Stands the first frame on the item's tiles: its opaque pixels centred over the footprint, the lowest ones on the
        /// footprint's bottom corner. Corner (i, j) of the footprint is at ((i − j)·48 + 48, (i + j)·24) from the tile box.
        /// </summary>
        public static void AutoAnchor(Asset a)
        {
            if (a.Image == null || a.FrameSize.X == 0) return;
            var f = a.FrameSize;
            int left = f.X, right = -1, bottom = -1;
            for (int y = 0; y < f.Y; y++)
                for (int x = 0; x < f.X; x++)
                    if ((a.Image.Pixels[y * a.Image.Width + x] >> 24) > 24)
                    {
                        left = Math.Min(left, x); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
                    }
            if (right < 0) return;
            float sx = Math.Max(1, a.Size.X), sy = Math.Max(1, a.Size.Y);
            float centre = (left + right + 1) / 2f;
            a.Anchor = new Vector2((float)Math.Round(centre - 48 - 24 * (sx - sy)), (float)Math.Round(bottom + 1 - 24 * (sx + sy)));
        }

        // ----- Reading -----

        /// <summary>The campaign's palette items, read from its blueprints (and their models and textures).</summary>
        public List<Asset> List()
        {
            var result = new List<Asset>();
            if (!Directory.Exists(BlueprintFolder)) return result;
            foreach (var file in Directory.GetFiles(BlueprintFolder, "*.upeb").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try { result.Add(Read(Path.GetFileNameWithoutExtension(file))); }
                catch (Exception) { } // a broken file: leave it out
            }
            return result;
        }

        public Asset Read(string id)
        {
            var eb = _game.Read(BlueprintFile(id), "EB");
            var properties = eb.Get("EB:P1");
            string Property(string name) => properties?.Get("PC:P").Items().Where(p => (string)p.Get("P:N") == name)
                .Select(p => Convert.ToString(p.Get("P:V"), CultureInfo.InvariantCulture)).FirstOrDefault();
            var template = (string)eb.Get("EB:T");
            var asset = new Asset
            {
                Id = id,
                Name = (string)eb.Get("EB:N"),
                SubCategory = (string)eb.Get("EB:SC"),
                Kind = template == "TrT" ? AssetKind.Floor : template == "WlT" ? AssetKind.Wall : AssetKind.Object,
                Formation = (Property("TileFormationModifiers") ?? "").Split(',').Select(c => c.Trim()).Where(c => c.Length > 0).Select(int.Parse).ToList(),
                IsGround = string.Equals(Property("IsGround"), "true", StringComparison.OrdinalIgnoreCase),
                IsFloor = template != "TrT" && string.Equals(Property("IsFloor"), "true", StringComparison.OrdinalIgnoreCase),
            };
            if (int.TryParse(Property("VisualPriority"), out int priority)) asset.VisualPriority = priority;
            asset.Area = DecodeArea(Property(AreaProperty));
            if (Property("SimpleType") == "SimpleAnimation")
            {
                asset.Animated = true;
                if (int.TryParse(Property("StepDuration"), out int step)) asset.StepMilliseconds = step;
                asset.RandomStart = string.Equals(Property("OffsetAnimation"), "true", StringComparison.OrdinalIgnoreCase);
            }
            var size = Property("Size")?.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (size?.Length == 3) asset.Size = new Vector3(size[0], size[1], size[2]);

            var model = Property("Model");
            if (!string.Equals(model, ModelName(id), StringComparison.OrdinalIgnoreCase))
                asset.GameModel = model;
            else
            {
                var mu = _game.Read(ModelFile(id), "MU");
                var frame = (Point)mu.Get("MU:S");
                var last = (Point)mu.Get("MU:MS");
                asset.Anchor = (Vector2)mu.Get("MU:TO");
                asset.Columns = last.X + 1;
                asset.Rows = last.Y + 1;
                if (File.Exists(TextureFile(id)))
                {
                    var (w, h, pixels) = Xnb.ReadTexture(TextureFile(id));
                    asset.Image = new Texture { Width = w, Height = h, Pixels = pixels.Select(p => p.PackedValue).ToArray() };
                }
            }
            return asset;
        }

        // ----- Writing -----

        /// <summary>Checks an asset before saving; returns what is wrong, or null.</summary>
        public static string Problem(Asset a)
        {
            if (!IsValidId(a.Id)) return "The id may only have letters, digits, _ and -.";
            if (string.IsNullOrWhiteSpace(a.Name)) return "Give it a name.";
            if (a.GameModel == null)
            {
                if (a.Image == null) return "Import an image, or pick a game sprite.";
                if (a.Image.Width > Xnb.MaxTextureSize || a.Image.Height > Xnb.MaxTextureSize) return $"The image is larger than {Xnb.MaxTextureSize}×{Xnb.MaxTextureSize}, the game's limit.";
                if (a.Columns < 1 || a.Rows < 1 || a.Image.Width % a.Columns != 0 || a.Image.Height % a.Rows != 0)
                    return $"The image ({a.Image.Width}×{a.Image.Height}) doesn't divide into {a.Columns}×{a.Rows} frames of equal size.";
                if (a.Kind == AssetKind.Floor && a.FrameSize != new Point(TileWidth, TileHeight)) return $"Floor frames must be {TileWidth}×{TileHeight} pixels (a tile).";
                if (a.Kind == AssetKind.Wall && (a.Columns < 6 || a.Rows < 2)) return "A wall needs at least 6 × 2 frames: one for each way of joining its neighbours (see Help, Walls).";
            }
            if (a.Size.X <= 0 || a.Size.Y <= 0) return "The size in tiles must be positive.";
            if (a.Animated && a.GameModel == null && a.Columns * a.Rows < 2) return "An animation needs at least two frames.";
            return null;
        }

        /// <summary>Writes the asset's texture and model (own image) and its blueprint; each file is read back with the game's serializer.</summary>
        public void Save(Asset a)
        {
            var problem = Problem(a);
            if (problem != null) throw new InvalidOperationException(problem);
            if (a.GameModel == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TextureFile(a.Id)));
                Xnb.WriteTexture(TextureFile(a.Id), a.Image.Width, a.Image.Height, a.Image.Pixels);
                Xnb.ReadTexture(TextureFile(a.Id));

                var mu = Activator.CreateInstance(_game.TypeForTag("MU"));
                mu.Set("MU:N", null);
                mu.Set("MU:T", TexturePath(a.Id));
                mu.Set("MU:S", a.FrameSize);
                mu.Set("MU:P", false);
                mu.Set("MU:UO", Point.Zero);
                mu.Set("MU:TO", a.Anchor);
                mu.Set("MU:MS", new Point(a.Columns - 1, a.Rows - 1));
                Write(ModelFile(a.Id), "MU", mu);
            }
            else if (File.Exists(ModelFile(a.Id)))
            {
                // It switched to a game sprite: its own files would only linger.
                File.Delete(ModelFile(a.Id));
                if (File.Exists(TextureFile(a.Id))) File.Delete(TextureFile(a.Id));
            }

            var eb = Activator.CreateInstance(_game.TypeForTag("EB"));
            eb.Set("EB:N", a.Name);
            var category = Data.Field(eb.GetType(), "EB:GC").FieldType;
            eb.Set("EB:GC", Enum.Parse(category, a.Kind == AssetKind.Floor ? "Terrain" : a.Kind == AssetKind.Wall ? "Wall" : "Object"));
            eb.Set("EB:SC", string.IsNullOrWhiteSpace(a.SubCategory) ? "Custom" : a.SubCategory);
            eb.Set("EB:T", a.Template);
            var properties = Activator.CreateInstance(_game.Assembly.GetType("Ouroboros.Common.Data.PropertyCollection", true));
            var set = properties.GetType().GetMethod("SetPropertyValue");
            // Text properties are strings; the templates read IsGround (bool) and VisualPriority (int) only as those types.
            void Property(string name, object value) => set.Invoke(properties, new object[] { name, value });
            Property("Model", a.GameModel ?? ModelName(a.Id));
            if (a.Kind == AssetKind.Floor && a.Area != null)
                Property(AreaProperty, EncodeArea(a.Area));
            if (a.Formation.Count > 0) Property("TileFormationModifiers", string.Join(", ", a.Formation.Distinct().OrderBy(c => c)));
            if (a.Kind == AssetKind.Object)
            {
                Property("Size", string.Join(",", new[] { a.Size.X, a.Size.Y, a.Size.Z }.Select(v => v.ToString(CultureInfo.InvariantCulture))));
                if (a.VisualPriority != null) Property("VisualPriority", a.VisualPriority.Value);
                if (a.IsGround) Property("IsGround", true);
                if (a.IsFloor) Property("IsFloor", true);
                if (a.Animated)
                {
                    // The game's SimpleAnimation: frame = start + (time / StepDuration mod TotalSteps), along a row, continuing
                    // on the next rows every FrameWrap frames.
                    Property("SimpleType", "SimpleAnimation");
                    Property("TotalSteps", Math.Max(1, a.Columns * a.Rows));
                    Property("StepDuration", Math.Max(16, a.StepMilliseconds));
                    if (a.Rows > 1) Property("FrameWrap", a.Columns);
                    if (a.RandomStart) Property("OffsetAnimation", true);
                    Property("Frame", "0, 0");
                }
            }
            eb.Set("EB:P1", properties);
            Write(BlueprintFile(a.Id), "EB", eb);
        }

        public void Delete(string id)
        {
            foreach (var file in new[] { BlueprintFile(id), ModelFile(id), TextureFile(id) })
                if (File.Exists(file)) File.Delete(file);
        }

        private void Write(string path, string tag, object graph)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            _game.Write(temp, tag, graph, compressed: true);
            _game.Read(temp, tag);
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }
    }
}
