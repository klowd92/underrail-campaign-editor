using System;
using System.Drawing;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;
using Underrail.Campaign.Core.Rendering;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// Campaign art end to end, into a scratch campaign: images → .xnb, .mu, .upeb; read back; placed in a zone from the palette;
    /// rendered with the campaign laid over the game (asset-test.png in the campaign folder).
    /// </summary>
    internal static class AssetTest
    {
        private static object SpriteAspectOf(object entity) => entity.Prop("Aspects").Items().First(x => { try { x.Get("SEA:M"); return true; } catch (MissingMemberException) { return false; } });

        /// <summary>Writes the test pillar (two frames, blocking) into a campaign, for in-game checks.</summary>
        public static void MakeTestAssets(GameRuntime game, string campaign)
        {
            Directory.CreateDirectory(campaign);
            var png = Path.Combine(campaign, "pillar.png");
            DrawPillar(png);
            new CampaignAssets(game, campaign).Save(new Asset
            {
                Id = "pillar", Name = "Test Pillar", Kind = AssetKind.Object, SubCategory = "Custom.Test", Image = CampaignAssets.LoadImage(png),
                Columns = 2, Rows = 1, Anchor = new Vector2(0, 84), Size = new Vector3(1, 1, 2), Formation = { 1, 2 },
            });
        }

        private static void DrawPillar(string path)
        {
            using (var bmp = new Bitmap(192, 132))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                for (int f = 0; f < 2; f++)
                {
                    var color = f == 0 ? System.Drawing.Color.FromArgb(255, 200, 60, 200) : System.Drawing.Color.FromArgb(255, 60, 200, 220);
                    g.FillEllipse(new SolidBrush(System.Drawing.Color.FromArgb(120, 0, 0, 0)), f * 96 + 20, 96, 56, 26);
                    g.FillRectangle(new SolidBrush(color), f * 96 + 34, 10, 28, 100);
                    g.FillEllipse(new SolidBrush(color), f * 96 + 34, 98, 28, 14);
                    g.FillEllipse(new SolidBrush(System.Drawing.Color.White), f * 96 + 34, 4, 28, 14);
                }
                bmp.Save(path);
            }
        }

        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            Directory.CreateDirectory(campaign);
            var assets = new CampaignAssets(game, campaign);

            // A two-frame pillar (96×132 frames: the tile's box is the bottom 48 rows) with soft edges, and a floor tile.
            var pillarPng = Path.Combine(campaign, "pillar.png");
            DrawPillar(pillarPng);
            var floorPng = Path.Combine(campaign, "floor.png");
            using (var bmp = new Bitmap(96, 48))
            using (var g = Graphics.FromImage(bmp))
            {
                g.FillPolygon(new SolidBrush(System.Drawing.Color.FromArgb(255, 90, 110, 70)), new[] { new PointF(48, 0), new PointF(96, 24), new PointF(48, 48), new PointF(0, 24) });
                g.DrawLine(Pens.Yellow, 48, 2, 48, 46);
                bmp.Save(floorPng);
            }

            var image = CampaignAssets.LoadImage(pillarPng);
            var corner = image.Pixels[0];
            var body = image.Pixels[50 * image.Width + 48];
            Check(image.Width == 192 && corner == 0 && (body >> 24) == 255 && (body & 0xFF) == 200, $"image loads premultiplied (body {body:X8})");

            var pillar = new Asset
            {
                Id = "pillar", Name = "Test Pillar", Kind = AssetKind.Object, SubCategory = "Custom.Test",
                Image = image, Columns = 2, Rows = 1, Anchor = new Vector2(0, 84), Size = new Vector3(1, 1, 2), Formation = { 1, 2 },
            };
            var floor = new Asset { Id = "moss", Name = "Test Moss", Kind = AssetKind.Floor, Image = CampaignAssets.LoadImage(floorPng) };
            var rock = new Asset { Id = "soft_rock", Name = "Walk-through rock", Kind = AssetKind.Object, GameModel = @"Objects\Natural\ClassicRock" };
            Check(CampaignAssets.Problem(new Asset { Id = "bad id", Name = "x", GameModel = "m" }) != null, "an id with a space is refused");
            Check(CampaignAssets.Problem(new Asset { Id = "w", Name = "x", Kind = AssetKind.Wall, Image = image, Columns = 2 }) != null, "a wall without 6 × 2 frames is refused");
            foreach (var a in new[] { pillar, floor, rock }) assets.Save(a);
            Check(File.Exists(assets.TextureFile("pillar")) && File.Exists(assets.ModelFile("pillar")) && File.Exists(assets.BlueprintFile("pillar")), "object: texture, model, blueprint written");
            Check(!File.Exists(assets.ModelFile("soft_rock")) && File.Exists(assets.BlueprintFile("soft_rock")), "game-sprite item: blueprint only");

            var list = assets.List();
            var back = list.Single(a => a.Id == "pillar");
            Check(list.Count == 3 && back.Name == "Test Pillar" && back.Columns == 2 && back.Anchor == new Vector2(0, 84) && back.Size == new Vector3(1, 1, 2)
                && back.Formation.SequenceEqual(new[] { 1, 2 }) && back.Image.Pixels.SequenceEqual(image.Pixels), "read back: same frames, anchor, size, formation, pixels");
            Check(list.Single(a => a.Id == "soft_rock").GameModel == @"Objects\Natural\ClassicRock", "read back: game sprite");
            Check(list.Single(a => a.Id == "moss").Kind == AssetKind.Floor, "read back: floor");

            // In the editor's palette, placed into a zone, drawn.
            var blueprints = new Blueprints(game);
            var palette = blueprints.Campaign(campaign);
            Check(palette.Count == 3 && palette.All(b => b.Source == Path.GetFileName(campaign)), "palette lists the campaign's items: " + string.Join(", ", palette.Select(b => b.Path)));
            var doc = ZoneDocument.New(game, "asset_test", 6, 5, blueprints, palette.Single(b => b.Path.EndsWith("moss")), null);
            var area = doc.Area(0);
            var placed = doc.Place(area, blueprints, palette.Single(b => b.Path.EndsWith("pillar")), new Vector3(2, 2, 0));
            Check(ZoneCheck.FormationCodes(placed).SetEquals(new[] { 1, 2 }) && (Vector3)placed.Prop("Size") == new Vector3(1, 1, 2), "placed pillar blocks (codes 1, 2) and has its size");
            var soft = doc.Place(area, blueprints, palette.Single(b => b.Path.EndsWith("soft_rock")), new Vector3(3, 2, 0));
            Check(ZoneCheck.FormationCodes(soft).Count == 0, "walk-through rock has no formation codes");
            var second = doc.Place(area, blueprints, palette.Single(b => b.Path.EndsWith("pillar")), new Vector3(2, 3, 0));
            second.Prop("Aspects").Items().First(x => { try { x.Get("SEA:M"); return true; } catch (MissingMemberException) { return false; } }).Set("SEA:F", new Microsoft.Xna.Framework.Point(1, 0));

            var sprites = new SpriteLibrary(game);
            var renderer = new ZoneRenderer(game, sprites);
            var without = renderer.Render(doc.Zone, doc.Layer, 0);
            sprites.SetCampaigns(new[] { campaign });
            var scene = renderer.Render(doc.Zone, doc.Layer, 0);
            Check(without.MissingModels > 0 && scene.MissingModels == 0, $"drawn with the campaign laid over the game ({without.MissingModels} missing without it, {scene.SpriteCount} sprites)");
            scene.Canvas.SavePng(Path.Combine(campaign, "asset-test.png"));

            // Previews as the studio shows them: an object with a barrel for scale, a floor's variants, a wall room.
            var preview = new AssetPreview(game, blueprints, renderer);
            preview.Render(pillar, @"floor\cavelux", true, new Microsoft.Xna.Framework.Point(0, 0)).Canvas.SavePng(Path.Combine(campaign, "preview-object.png"));
            preview.Render(floor, null, false, Microsoft.Xna.Framework.Point.Zero).Canvas.SavePng(Path.Combine(campaign, "preview-floor.png"));
            var wallPng = Path.Combine(campaign, "wall.png");
            using (var bmp = new Bitmap(96 * 6, 150 * 3))
            using (var g = Graphics.FromImage(bmp))
            {
                for (int i = 0; i < 18; i++)
                {
                    int fx = i % 6 * 96, fy = i / 6 * 150;
                    g.FillPolygon(new SolidBrush(System.Drawing.Color.FromArgb(255, 120, 100, 160)), new[] { new PointF(fx + 48, fy + 102 - 60), new PointF(fx + 96, fy + 126 - 60), new PointF(fx + 96, fy + 126), new PointF(fx + 48, fy + 150), new PointF(fx, fy + 126), new PointF(fx, fy + 126 - 60) });
                    g.DrawString(i.ToString(), new Font("Arial", 18, System.Drawing.FontStyle.Bold), Brushes.White, fx + 34, fy + 80);
                }
                bmp.Save(wallPng);
            }
            var wall = new Asset { Id = "brick", Name = "Test Wall", Kind = AssetKind.Wall, Image = CampaignAssets.LoadImage(wallPng), Columns = 6, Rows = 3, Anchor = new Vector2(0, 102), Formation = { 0, 1, 2, 17 } };
            Check(CampaignAssets.Problem(wall) == null, "an 18-frame wall is accepted");
            var wallScene = preview.Render(wall, @"floor\cavelux", false, Microsoft.Xna.Framework.Point.Zero);
            wallScene.Canvas.SavePng(Path.Combine(campaign, "preview-wall.png"));
            var wallFrames = wallScene.Entities.Select(e => e.Prop("Aspects").Items().Select(x => { try { return x.Get("SEA:F"); } catch (MissingMemberException) { return null; } }).FirstOrDefault(f => f != null))
                .Where(f => f != null).Distinct().Count();
            Check(wallScene.MissingModels == 0 && wallFrames >= 5, $"wall preview joins walls ({wallFrames} distinct frames incl. floor)");

            // Square top-down tiles → the game's floor diamonds, with the game's own edge.
            var squares = new Texture { Width = 128, Height = 64, Pixels = new uint[128 * 64] };
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 128; x++)
                    squares.Pixels[y * 128 + x] = ((x / 8 + y / 8) % 2 == 0 ? 0xFF2040C0u : 0xFFC0C0C0u);
            var iso = CampaignAssets.SquareToIsometric(squares, 2, 1);
            var (gw, gh, gameFloor) = Xnb.ReadTexture(Path.Combine(game.DataDirectory, @"Locale\Floor\CaveLux.xnb"));
            int edgeDiff = 0;
            for (int y = 0; y < 48; y++)
                for (int x = 0; x < 96; x++)
                    if (((iso.Pixels[y * iso.Width + x] >> 24) == 255) != (gameFloor[y * gw + x].A == 255) || ((iso.Pixels[y * iso.Width + 96 + x] >> 24) == 255) != (gameFloor[y * gw + x].A == 255))
                        edgeDiff++;
            // CaveLux has two hand-drawn irregular pixels (rows 34, 42); the rest is the rule.
            Check(iso.Width == 192 && iso.Height == 48 && edgeDiff <= 4, $"square tiles → 96×48 diamonds with the game floor's edge ({edgeDiff} pixels differ)");
            var cobble = new Asset { Id = "checker", Name = "Checker", Kind = AssetKind.Floor, Image = iso, Columns = 2, Rows = 1 };
            Check(CampaignAssets.Problem(cobble) == null, "converted floor is valid");
            preview.Render(cobble, null, false, Microsoft.Xna.Framework.Point.Zero).Canvas.SavePng(Path.Combine(campaign, "preview-iso.png"));

            // An area: a top-down picture spread over tiles, its tile map kept in the blueprint for the editor.
            var mapPicture = new Texture { Width = 400, Height = 400, Pixels = new uint[400 * 400] };
            for (int y = 0; y < 400; y++)
                for (int x = 0; x < 400; x++)
                    mapPicture.Pixels[y * 400 + x] = x < 200 && y < 200 ? 0u : 0xFF30A040u;   // top-left quarter empty
            var mapTiles = CampaignAssets.MapToIsometric(mapPicture, 4, 4, out var mapCoverage);
            var areaMask = new bool[4, 4];
            for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) areaMask[x, y] = mapCoverage[x, y] >= 0.5f;
            Check(!areaMask[0, 0] && !areaMask[1, 1] && areaMask[2, 0] && areaMask[3, 3] && mapCoverage[2, 2] > 0.99f, "area: empty quarter left out, the rest kept");
            assets.Save(new Asset { Id = "island", Name = "Island", Kind = AssetKind.Floor, Image = mapTiles, Columns = 4, Rows = 4, Area = areaMask });
            var islandBlueprint = blueprints.Campaign(campaign).Single(b => b.Path.EndsWith("island"));
            Check(islandBlueprint.Area != null && islandBlueprint.Area.Cast<bool>().Count(t => t) == 12 && assets.Read("island").Area[3, 3], "area read back by the palette and the studio (12 of 16 tiles)");
            preview.Render(assets.Read("island"), @"floor\cavelux", false, Microsoft.Xna.Framework.Point.Zero).Canvas.SavePng(Path.Combine(campaign, "preview-area.png"));
            assets.Delete("island");

            // Blank margins (what image generators add) are found and cut.
            var framed = new Texture { Width = 300, Height = 200, Pixels = Enumerable.Repeat(0xFF000000u, 300 * 200).ToArray() };
            for (int y = 50; y < 98; y++) for (int x = 20; x < 212; x++) framed.Pixels[y * 300 + x] = 0xFF406080u;
            var content = CampaignAssets.ContentBounds(framed);
            Check(content == new Microsoft.Xna.Framework.Rectangle(20, 50, 192, 48) && CampaignAssets.Crop(framed, content.Value).Width == 192, $"blank black margins found: {content}");
            Check(CampaignAssets.ContentBounds(iso) == null || CampaignAssets.ContentBounds(image) != null, "pictures without margins are left alone");

            // An animation: the game's SimpleAnimation properties, read back.
            var smoke = new Asset { Id = "smoke", Name = "Smoke", Kind = AssetKind.Object, Image = image, Columns = 2, Rows = 1, Anchor = new Vector2(0, 84),
                Animated = true, StepMilliseconds = 150, RandomStart = true };
            assets.Save(smoke);
            var smokeBack = assets.Read("smoke");
            var smokeEntity = blueprints.Create(blueprints.Campaign(campaign).Single(b => b.Path.EndsWith("smoke")));
            Check(smokeBack.Animated && smokeBack.StepMilliseconds == 150 && smokeBack.RandomStart, "animation read back");
            Check(Data.TagOf(game, SpriteAspectOf(smokeEntity).GetType()) != Data.TagOf(game, SpriteAspectOf(placed).GetType()),
                $"animated object gets the game's animated sprite aspect ({Data.TagOf(game, SpriteAspectOf(smokeEntity).GetType())} vs {Data.TagOf(game, SpriteAspectOf(placed).GetType())})");
            assets.Delete("smoke");

            assets.Delete("soft_rock");
            Check(assets.List().Count == 2 && !File.Exists(assets.BlueprintFile("soft_rock")), "delete");
        }
    }
}
