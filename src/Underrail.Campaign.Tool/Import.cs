using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// ctool import &lt;campaign&gt; &lt;manifest.json&gt;: makes palette items from pictures as the asset studio does, from a manifest
    /// (format: ART-GUIDE.md, "Batch import"). Writes a preview of each item to &lt;manifest folder&gt;\previews\&lt;id&gt;.png.
    /// </summary>
    internal static class Import
    {
        public static int Run(GameRuntime game, string campaign, string manifestPath)
        {
            var manifest = (Dictionary<string, object>)new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(File.ReadAllText(manifestPath));
            var folder = Path.GetDirectoryName(Path.GetFullPath(manifestPath));
            var previews = Path.Combine(folder, "previews");
            Directory.CreateDirectory(previews);
            var assets = new CampaignAssets(game, campaign);
            var blueprints = new Blueprints(game);
            var sprites = new SpriteLibrary(game);
            sprites.SetCampaigns(new[] { campaign });
            var preview = new AssetPreview(game, blueprints, new ZoneRenderer(game, sprites));
            int failed = 0;
            foreach (Dictionary<string, object> item in (IEnumerable)manifest["items"])
            {
                string id = Text(item, "id");
                try
                {
                    var asset = Build(item, folder, sprites, blueprints);
                    var problem = CampaignAssets.Problem(asset);
                    if (problem != null) throw new InvalidOperationException(problem);
                    assets.Save(asset);
                    sprites.SetCampaigns(new[] { campaign });
                    preview.Render(asset, Text(item, "previewFloor") ?? @"floor\cavelux", true, Point.Zero).Canvas.SavePng(Path.Combine(previews, asset.Id + ".png"));
                    var picture = asset.Image == null ? $"game sprite {asset.GameModel}" : $"{asset.Image.Width}×{asset.Image.Height}, frames {asset.Columns}×{asset.Rows} of {asset.FrameSize.X}×{asset.FrameSize.Y}";
                    Console.WriteLine($"ok   {asset.Id}: {asset.Kind.ToString().ToLowerInvariant()}{(asset.Area != null ? $" area {asset.Columns}×{asset.Rows}" : "")}, {picture}, anchor {asset.Anchor.X:0},{asset.Anchor.Y:0}, " +
                        $"size {asset.Size.X:0.##}×{asset.Size.Y:0.##}×{asset.Size.Z:0.##}, blocks [{string.Join(",", asset.Formation)}]{(asset.Animated ? $", animated {asset.StepMilliseconds} ms" : "")} → previews\\{asset.Id}.png");
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL {id}: {ex.Message}");
                }
            }
            return failed == 0 ? 0 : 3;
        }

        private static Asset Build(Dictionary<string, object> item, string folder, SpriteLibrary sprites, Blueprints blueprints)
        {
            var kind = (Text(item, "kind") ?? "object").ToLowerInvariant();
            var asset = new Asset
            {
                Id = Text(item, "id"),
                Name = Text(item, "name") ?? Text(item, "id"),
                SubCategory = Text(item, "group") ?? "Custom",
                GameModel = Text(item, "gameSprite"),
            };
            var k = kind == "floor" ? AssetKind.Floor : kind == "wall" ? AssetKind.Wall : kind == "object" ? AssetKind.Object
                : throw new ArgumentException($"kind must be object, floor or wall, not '{kind}'.");
            if (Numbers(item, "size") is float[] size)
                asset.Size = new Vector3(size[0], size.Length > 1 ? size[1] : size[0], size.Length > 2 ? size[2] : 1);

            if (asset.GameModel == null)
            {
                var file = Path.Combine(folder, Text(item, "picture") ?? throw new ArgumentException("picture (or gameSprite) is missing."));
                asset.Image = CampaignAssets.LoadImage(file);
                // Trim blank margins of single pictures only: on a sheet of frames it would break the grid.
                bool single = k != AssetKind.Wall && !item.ContainsKey("frames") && !item.ContainsKey("squares") && Flag(item, "animated") == null && !item.ContainsKey("animated");
                if ((Flag(item, "trim") ?? single) && CampaignAssets.ContentBounds(asset.Image) is Rectangle r)
                    asset.Image = CampaignAssets.Crop(asset.Image, r);
                CampaignAssets.SetKind(asset, k);   // the usual frames, anchor and blocking for the kind
                if (Numbers(item, "frames") is float[] frames) { asset.Columns = (int)frames[0]; asset.Rows = (int)frames[1]; }
                if (k == AssetKind.Floor)
                {
                    var convert = (Text(item, "convert") ?? (CampaignAssets.LooksIsometric(asset.Image) ? "none" : "texture")).ToLowerInvariant();
                    if (convert == "texture")
                    {
                        if (Numbers(item, "squares") is float[] squares) { asset.Columns = (int)squares[0]; asset.Rows = (int)squares[1]; }
                        asset.Image = CampaignAssets.SquareToIsometric(asset.Image, asset.Columns, asset.Rows);
                    }
                    else if (convert == "area")
                    {
                        var tiles = Numbers(item, "tiles") ?? throw new ArgumentException("an area needs tiles: [across, down].");
                        int tx = (int)tiles[0], ty = (int)tiles[1];
                        var image = CampaignAssets.MapToIsometric(asset.Image, tx, ty, out var coverage);
                        if (Text(item, "fillWith") is string fill)
                        {
                            var bp = blueprints.All.FirstOrDefault(b => string.Equals(b.Path, fill, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"no game floor '{fill}'.");
                            var model = sprites.Model(bp.Model);
                            CampaignAssets.FillUnder(image, sprites.Texture(model.Texture), model.Source(Point.Zero));
                        }
                        float keep = (Numbers(item, "keep")?[0] ?? 50) / 100f;
                        asset.Area = new bool[tx, ty];
                        for (int y = 0; y < ty; y++) for (int x = 0; x < tx; x++) asset.Area[x, y] = coverage[x, y] >= keep;
                        (asset.Image, asset.Columns, asset.Rows) = (image, tx, ty);
                    }
                    else if (convert != "none") throw new ArgumentException("convert must be texture, area or none.");
                    if (Flag(item, "block") == true && asset.Area == null)
                    {
                        // Every tile of the grid, except fully transparent frames (the picture leaves them out).
                        asset.Area = new bool[asset.Columns, asset.Rows];
                        var fs = asset.FrameSize;
                        for (int x = 0; x < asset.Columns; x++)
                            for (int y = 0; y < asset.Rows; y++)
                            {
                                bool any = false;
                                for (int py = 0; py < fs.Y && !any; py++)
                                    for (int px = 0; px < fs.X && !any; px++)
                                        any = (asset.Image.Pixels[(y * fs.Y + py) * asset.Image.Width + x * fs.X + px] >> 24) > 0;
                                asset.Area[x, y] = any;
                            }
                    }
                }
                if (k == AssetKind.Object)
                {
                    var anchor = item.TryGetValue("anchor", out var a) ? a : "auto";
                    if (anchor is string s && s == "auto") CampaignAssets.AutoAnchor(asset);
                    else if (Numbers(item, "anchor") is float[] xy) asset.Anchor = new Vector2(xy[0], xy[1]);
                }
            }
            else
            {
                asset.Kind = k;
                if (sprites.Model(asset.GameModel) == null) throw new ArgumentException($"the game has no sprite '{asset.GameModel}'.");
                asset.Formation = new List<int> { 1 };
            }

            if (item.TryGetValue("blocks", out var blocks))
                asset.Formation = blocks is string preset
                    ? (preset == "nothing" ? new List<int>() : preset == "obstacle" ? new List<int> { 1 } : preset == "solid" ? new List<int> { 1, 2 }
                        : preset == "wall" ? new List<int> { 0, 1, 2, 17 } : throw new ArgumentException("blocks: nothing, obstacle, solid, wall or a list of codes."))
                    : Numbers(item, "blocks").Select(v => (int)v).ToList();
            if (item.TryGetValue("animated", out var animated) && animated is Dictionary<string, object> anim)
            {
                asset.Animated = true;
                if (anim.TryGetValue("ms", out var ms)) asset.StepMilliseconds = Convert.ToInt32(ms, CultureInfo.InvariantCulture);
                if (anim.TryGetValue("randomStart", out var rs)) asset.RandomStart = Convert.ToBoolean(rs);
            }
            else if (Flag(item, "animated") == true) asset.Animated = true;
            if (Flag(item, "flat") == true) asset.IsGround = true;
            // "floor": drawn as part of the floor, under everyone (the game's large rugs and water do this). A flat object
            // bigger than a tile that is only "flat" (IsGround) can still be drawn over a character standing at its far end.
            if (Flag(item, "floor") == true && k == AssetKind.Object) asset.IsFloor = true;
            if (item.TryGetValue("drawOrder", out var order)) asset.VisualPriority = Convert.ToInt32(order, CultureInfo.InvariantCulture);
            return asset;
        }

        private static string Text(Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) ? v as string : null;
        private static bool? Flag(Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v is bool b ? b : (bool?)null;
        private static float[] Numbers(Dictionary<string, object> d, string key)
            => !d.TryGetValue(key, out var v) ? null
                : v is IEnumerable list && !(v is string) ? list.Cast<object>().Select(x => Convert.ToSingle(x, CultureInfo.InvariantCulture)).ToArray()
                : v is string ? null : new[] { Convert.ToSingle(v, CultureInfo.InvariantCulture) };
    }
}
