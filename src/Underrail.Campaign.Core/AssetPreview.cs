using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Shows an asset as the game would: a small zone built with the game's templates (floor, the asset, a barrel for scale),
    /// with the asset's sprite in place of the template's, drawn by the zone renderer. Walls are laid out as a small room and
    /// joined by the game's own rule; floors cover the zone, cycling through their variants.
    /// </summary>
    public sealed class AssetPreview
    {
        private const string PreviewModel = @"Preview\Asset";
        private readonly GameRuntime _game;
        private readonly Blueprints _blueprints;
        private readonly ZoneRenderer _renderer;

        public AssetPreview(GameRuntime game, Blueprints blueprints, ZoneRenderer renderer)
        {
            _game = game;
            _blueprints = blueprints;
            _renderer = renderer;
        }

        /// <summary>Where the asset's tile is (zone tile coordinates), for overlays.</summary>
        public Point AssetTile { get; private set; }

        /// <param name="floor">Blueprint path of the floor around an object or wall (e.g. floor\cavelux).</param>
        /// <param name="frame">The frame to show (objects; floors and walls pick their own).</param>
        public Scene Render(Asset asset, string floor, bool scaleReference, Point frame)
        {
            string model = asset.GameModel;
            if (model == null && asset.Image != null)
            {
                model = PreviewModel;
                var texture = "preview:" + asset.Id;
                _renderer.Sprites.Define(model, new SpriteModel
                {
                    Name = model, Texture = texture, FrameSize = asset.FrameSize, Origin = Point.Zero, Anchor = asset.Anchor,
                    Frames = new Point(asset.Columns - 1, asset.Rows - 1),
                }, asset.Image);
            }

            var floorBlueprint = _blueprints.All.FirstOrDefault(b => string.Equals(b.Path, floor, StringComparison.OrdinalIgnoreCase))
                ?? _blueprints.All.First(b => b.Template == "TrT");
            int w, h;
            if (asset.Kind == AssetKind.Object) { w = Math.Max(5, (int)Math.Ceiling(asset.Size.X) + 4); h = Math.Max(5, (int)Math.Ceiling(asset.Size.Y) + 4); }
            else if (asset.Kind == AssetKind.Wall) { w = 8; h = 7; }
            else { w = h = 6; }

            var doc = ZoneDocument.New(_game, "asset_preview", w, h, _blueprints, asset.Kind == AssetKind.Floor ? null : floorBlueprint, null);
            var area = doc.Area(0);
            var entities = new Entities(_game);
            object Make(string template, Vector3 at, Point f)
            {
                // Plain game items of each template (no lights, animations or extra parts), else any of the template.
                var plain = template == "TrT" ? @"floor\cavelux" : template == "WlT" ? @"walls\cavelux" : @"objects\natural\classicrock";
                var e = _blueprints.Create(_blueprints.All.FirstOrDefault(b => string.Equals(b.Path, plain, StringComparison.OrdinalIgnoreCase))
                    ?? _blueprints.All.First(b => b.Template == template && b.Model != null));
                var sprite = SpriteAspect(e);
                if (sprite != null && model != null)
                {
                    sprite.Set("SEA:M", model);
                    sprite.Set("SEA:F", f);
                }
                e.SetProp("Location", at);
                return e;
            }

            if (asset.Kind == AssetKind.Floor && asset.Area != null)
            {
                // The block as the editor places it, on the preview floor.
                int aw = asset.Area.GetLength(0), ah = asset.Area.GetLength(1);
                w = aw + 2; h = ah + 2;
                doc = ZoneDocument.New(_game, "asset_preview", w, h, _blueprints, null, null);
                area = doc.Area(0);
                for (int x = 0; x < w; x++)
                    for (int y = 0; y < h; y++)
                    {
                        bool mine = x >= 1 && y >= 1 && x <= aw && y <= ah && asset.Area[x - 1, y - 1];
                        if (mine) entities.Add(area, Make("TrT", new Vector3(x, y, 0), new Point(x - 1, y - 1)));
                        else
                        {
                            // Around the block and in its left-out tiles: the zone's floor stays (as in the map editor).
                            var around = _blueprints.Create(floorBlueprint);
                            around.SetProp("Location", new Vector3(x, y, 0));
                            entities.Add(area, around);
                        }
                    }
                AssetTile = new Point(1, 1);
            }
            else if (asset.Kind == AssetKind.Floor)
            {
                int variants = Math.Max(1, asset.Columns * asset.Rows);
                for (int x = 0; x < w; x++)
                    for (int y = 0; y < h; y++)
                    {
                        int v = (x * 3 + y * 5) % variants;
                        entities.Add(area, Make("TrT", new Vector3(x, y, 0), new Point(v % asset.Columns, v / asset.Columns)));
                    }
                AssetTile = new Point(w / 2, h / 2);
            }
            else if (asset.Kind == AssetKind.Wall)
            {
                // A room with a doorway, an inner corner and a free-standing post: every way walls join.
                var cells = new List<(int X, int Y)>();
                for (int x = 1; x <= 6; x++) { cells.Add((x, 1)); if (x != 3) cells.Add((x, 5)); }
                for (int y = 2; y <= 4; y++) { cells.Add((1, y)); cells.Add((6, y)); }
                cells.Add((4, 2)); cells.Add((4, 3));
                var walls = cells.Select(c => { var e = Make("WlT", new Vector3(c.X, c.Y, 0), Point.Zero); entities.Add(area, e); return e; }).ToList();
                doc.ConnectWalls(area, walls);
                AssetTile = new Point(1, 1);
            }
            else
            {
                AssetTile = new Point(w / 2 - (int)Math.Ceiling(asset.Size.X) / 2, h / 2 - (int)Math.Ceiling(asset.Size.Y) / 2);
                var e = Make("SiObT", new Vector3(AssetTile.X, AssetTile.Y, 0), frame);
                e.SetProp("Size", asset.Size);
                if (asset.VisualPriority != null) e.SetProp("VisualPriority", asset.VisualPriority.Value);
                e.SetProp("IsGround", asset.IsGround);
                entities.Add(area, e);
                if (scaleReference)
                {
                    var barrel = _blueprints.All.FirstOrDefault(b => b.Model != null && b.Model.EndsWith(@"\barrel1lid", StringComparison.OrdinalIgnoreCase));
                    if (barrel != null)
                        doc.Place(area, _blueprints, barrel, new Vector3(Math.Max(0, AssetTile.X - 1), AssetTile.Y + (int)Math.Ceiling(asset.Size.Y), 0));
                }
            }
            foreach (var wp in doc.Waypoints(area).ToList()) doc.DeleteWaypoint(wp);
            return _renderer.Render(doc.Zone, doc.Layer, 0, new RenderOptions { Overlays = false });
        }

        private static object SpriteAspect(object entity) => entity.Prop("Aspects").Items().FirstOrDefault(a =>
        {
            try { Data.Field(a.GetType(), "SEA:M"); return true; }
            catch (MissingMemberException) { return false; }
        });
    }
}
