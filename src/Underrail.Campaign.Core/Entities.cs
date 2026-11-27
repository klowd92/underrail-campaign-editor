using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Adds, removes and moves entities in an area through the game's own methods, which keep the tile index
    /// (each tile's entity list T1:E, each entity's occupied tiles E4:OT) consistent.
    /// </summary>
    public sealed class Entities
    {
        private readonly MethodInfo _add;
        private readonly MethodInfo _undeploy;
        private readonly MethodInfo _applyTiles;
        private readonly MethodInfo _getDelta;
        private readonly FieldInfo _occupied;
        private readonly MethodInfo _tileAt;

        /// <summary>The playfield schema's collision padding (cat, CS1:P; default 0.05).</summary>
        private const float Padding = 0.05f;

        public Entities(GameRuntime game)
        {
            var entity = game.TypeForTag("E4");
            var area = game.TypeForTag("A6");
            // Area: public void (entity): adds to the entity list and registers the entity on its tiles.
            _add = area.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Single(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == entity);
            // Entity: public, no parameters, returns the deployment state enum (E4:S1): removes it from its area and tiles.
            var state = Data.Field(entity, "E4:S1").FieldType;
            _undeploy = entity.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Single(m => m.ReturnType == state && m.GetParameters().Length == 0 && !m.IsVirtual);

            // Tile registration. The game computes an entity's tiles through Zone.Playfield.Schema, which only exists in a running
            // game, so offline it registers nothing. These let the editor do it: the entity's private (CollectionDelta<tile>, bool)
            // update, the game's CollectionDelta helper (GetDelta), the entity's occupied-tile list, and the area's tile indexer.
            var tile = game.TypeForTag("T1");
            var deltaType = game.Assembly.GetType("Ouroboros.Common.Data.CollectionDelta`1", true).MakeGenericType(tile);
            _applyTiles = entity.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Single(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { deltaType, typeof(bool) }));
            _getDelta = game.Types.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Single(m => m.Name == "GetDelta" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2).MakeGenericMethod(tile);
            _occupied = entity.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Single(f => f.FieldType == typeof(List<>).MakeGenericType(tile));
            _tileAt = area.GetProperties().Single(p => p.GetIndexParameters().Length == 2).GetGetMethod();
        }

        /// <summary>Adds an entity to an area and registers it on the tiles it covers.</summary>
        public void Add(object area, object entity)
        {
            GameRuntime.Invoke(_add, area, entity);
            var occupied = (System.Collections.IList)_occupied.GetValue(entity);
            if (occupied.Count > 0)
                return; // the game did it (a running playfield)
            // The game's rule (bnx): tiles from (int)(L + padding) to (int)(L + S − padding − 1e-5) on each axis.
            var l = (Vector3)entity.Prop("Location");
            var s = (Vector3)entity.Prop("Size");
            var size = area.Prop("Size");
            int w = size.Get<int>("W"), h = size.Get<int>("H");
            var tiles = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(_occupied.FieldType.GetGenericArguments()[0]));
            for (int y = (int)(l.Y + Padding); y <= (int)(l.Y + s.Y - (Padding + 1e-5f)); y++)
                for (int x = (int)(l.X + Padding); x <= (int)(l.X + s.X - (Padding + 1e-5f)); x++)
                    if (x >= 0 && y >= 0 && x < w && y < h)
                    {
                        var t = GameRuntime.Invoke(_tileAt, area, x, y);
                        if (t != null) tiles.Add(t);
                    }
            var delta = GameRuntime.Invoke(_getDelta, null, occupied, tiles);
            GameRuntime.Invoke(_applyTiles, entity, delta, false);
        }

        /// <summary>The entities registered on tile (x, y), as the game's tile index has them.</summary>
        public IEnumerable<object> OnTile(object area, int x, int y)
            => ((System.Collections.IEnumerable)GameRuntime.Invoke(_tileAt, area, x, y)?.Prop("Entities") ?? new object[0]).Cast<object>();

        public void Remove(object entity) => GameRuntime.Invoke(_undeploy, entity);

        public void Move(object entity, Vector3 location)
        {
            var area = entity.Prop("Area");
            Remove(entity);
            entity.SetProp("Location", location);
            Add(area, entity);
        }

        /// <summary>
        /// Lets walls pick their frames from their neighbours, as the game's editor did: the wall aspect's public void (bool)
        /// method (true = connect only to walls of the same model). Runs for the given walls and the walls next to them;
        /// returns every wall whose frame changed.
        /// </summary>
        public List<object> ConnectWalls(GameRuntime game, object area, IEnumerable<object> changed)
        {
            var wallType = game.TypeForTag("WEA");
            var connect = wallType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Single(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(bool));
            var all = area.Prop("Entities").Items().ToList();
            var walls = new HashSet<object>();
            foreach (var e in changed)
            {
                var l = (Vector3)e.Prop("Location");
                foreach (var (dx, dy) in new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1) })
                    foreach (var w in At(all, (int)l.X + dx, (int)l.Y + dy))
                        if (w.Prop("Aspects").Items().Any(a => wallType.IsInstanceOfType(a)))
                            walls.Add(w);
            }
            var result = new List<object>();
            foreach (var w in walls)
            {
                var aspect = w.Prop("Aspects").Items().First(a => wallType.IsInstanceOfType(a));
                var before = aspect.Get("SEA:F");
                GameRuntime.Invoke(connect, aspect, true);
                if (!Equals(before, aspect.Get("SEA:F")))
                    result.Add(w);
            }
            return result;
        }

        /// <summary>The entities whose footprint covers tile (x, y).</summary>
        public static IEnumerable<object> At(IEnumerable<object> entities, int x, int y) => entities.Where(e =>
        {
            var l = (Vector3)e.Prop("Location");
            var s = (Vector3)e.Prop("Size");
            return x >= Math.Floor(l.X) && x < l.X + Math.Max(1, s.X) && y >= Math.Floor(l.Y) && y < l.Y + Math.Max(1, s.Y);
        });
    }

    /// <summary>A palette entry (.upeb, tag EB): an entity template plus parameters, e.g. template SiObT with Model = Objects\Natural\ClassicRock.</summary>
    public sealed class Blueprint
    {
        public string Path;          // relative to data\Meta\Playfield\Blueprints\Locale, without extension
        public string Name;
        public string Category;      // EB:GC (GeneralEntityCategory)
        public string SubCategory;   // EB:SC, e.g. Natural.Caves
        public string Template;      // EB:T
        public string Model;         // parameter "Model", if any
        public string Source = "game"; // or the campaign folder's name
        public string Dialog;        // a campaign NPC's default dialog (Characters.DialogProperty)
        public string Store;         // a campaign merchant's store (Merchants.StoreProperty)
        public bool[,] Area;         // an area floor: its tiles, placed together (see CampaignAssets.AreaProperty)
        public object GameObject;

        public override string ToString() => Path;
    }

    /// <summary>
    /// The game's palette: 2,981 blueprints in data\Meta\Playfield\Blueprints\Locale and the templates that build entities
    /// from them (classes marked with a one-string attribute naming the template, deriving from the template base whose public
    /// method (blueprint, Guid?, bool) returns an entity).
    /// </summary>
    public sealed class Blueprints
    {
        private readonly GameRuntime _game;
        private readonly Dictionary<string, object> _templates = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly MethodInfo _create;
        private List<Blueprint> _all;

        public Blueprints(GameRuntime game)
        {
            _game = game;
            Root = System.IO.Path.Combine(game.DataDirectory, @"Meta\Playfield\Blueprints\Locale");
            var blueprintType = game.TypeForTag("EB");
            var entityType = game.TypeForTag("E4");
            _create = game.Types.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                .Single(m => entityType.IsAssignableFrom(m.ReturnType) && m.GetParameters().Select(p => p.ParameterType)
                    .SequenceEqual(new[] { blueprintType, typeof(Guid?), typeof(bool) }));
            var templateBase = _create.DeclaringType;
            foreach (var t in game.Types.Where(t => !t.IsAbstract && templateBase.IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null))
            {
                var id = t.GetCustomAttributesData().Where(a => a.ConstructorArguments.Count == 1)
                    .Select(a => a.ConstructorArguments[0].Value as string).FirstOrDefault(s => s != null);
                if (id != null)
                    _templates[id] = Activator.CreateInstance(t);
            }
        }

        public string Root { get; }
        public IReadOnlyCollection<string> TemplateIds => _templates.Keys;

        /// <summary>Every blueprint (read once, in parallel).</summary>
        public IReadOnlyList<Blueprint> All
        {
            get
            {
                if (_all == null)
                {
                    var files = Directory.GetFiles(Root, "*.upeb", SearchOption.AllDirectories);
                    var list = new Blueprint[files.Length];
                    // The serializer's data-model-version context is [ThreadStatic], so parallel reads are safe (as in the save editor).
                    System.Threading.Tasks.Parallel.For(0, files.Length, i => list[i] = Read(files[i]));
                    _all = list.OrderBy(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList();
                }
                return _all;
            }
        }

        /// <summary>A campaign's own palette items (data\Meta\Playfield\Blueprints\Locale below the campaign folder), read now.</summary>
        public List<Blueprint> Campaign(string campaignFolder)
        {
            var root = System.IO.Path.Combine(campaignFolder, @"data\Meta\Playfield\Blueprints\Locale");
            if (!Directory.Exists(root)) return new List<Blueprint>();
            var source = System.IO.Path.GetFileName(campaignFolder.TrimEnd('\\'));
            var list = new List<Blueprint>();
            foreach (var file in Directory.GetFiles(root, "*.upeb", SearchOption.AllDirectories))
            {
                try
                {
                    var b = Read(file, root);
                    b.Source = source;
                    PointAtCampaignDefinition(b, campaignFolder);
                    list.Add(b);
                }
                catch (Exception) { } // unreadable: not offered
            }
            return list.OrderBy(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public Blueprint Read(string file) => Read(file, Root);

        /// <summary>
        /// A campaign NPC item names its definition like the game's (Custom\&lt;campaign&gt;\&lt;id&gt;, below data\Rules\Characters);
        /// the game's loader joins that folder with the name, so pointing the item (in memory) at the campaign's file with an
        /// absolute name makes the template build the campaign's NPC.
        /// </summary>
        private static void PointAtCampaignDefinition(Blueprint b, string campaignFolder)
        {
            if (b.Template != "ChT") return;
            var properties = b.GameObject.Get("EB:P1");
            var definition = properties?.Get("PC:P").Items().FirstOrDefault(p => (string)p.Get("P:N") == "Definition");
            if (!(definition?.Get("P:V") is string name) || System.IO.Path.IsPathRooted(name)) return;
            var file = System.IO.Path.Combine(campaignFolder, "data", Characters.Folder, name + ".char");
            if (File.Exists(file)) definition.Set("P:V", System.IO.Path.ChangeExtension(file, null));
        }

        private Blueprint Read(string file, string root)
        {
            var eb = _game.Read(file, "EB");
            var parameters = eb.Get("EB:P1");
            string model = null, area = null, dialog = null, store = null;
            if (parameters != null)
                foreach (var p in parameters.Get("PC:P").Items())
                    if ((string)p.Get("P:N") == "Model")
                        model = p.Get("P:V") as string;
                    else if ((string)p.Get("P:N") == CampaignAssets.AreaProperty)
                        area = p.Get("P:V") as string;
                    else if ((string)p.Get("P:N") == Characters.DialogProperty)
                        dialog = p.Get("P:V") as string;
                    else if ((string)p.Get("P:N") == Merchants.StoreProperty)
                        store = p.Get("P:V") as string;
            return new Blueprint
            {
                Path = System.IO.Path.ChangeExtension(file.Substring(root.Length).TrimStart('\\'), null),
                Name = (string)eb.Get("EB:N"),
                Category = eb.Get("EB:GC")?.ToString(),
                SubCategory = (string)eb.Get("EB:SC"),
                Template = (string)eb.Get("EB:T"),
                Model = model,
                Area = CampaignAssets.DecodeArea(area),
                Dialog = dialog,
                Store = store,
                GameObject = eb,
            };
        }

        /// <summary>A new entity built by the blueprint's template, with a new id, at (0, 0, 0) and in no area.</summary>
        public object Create(Blueprint blueprint)
        {
            if (!_templates.TryGetValue(blueprint.Template ?? "", out var template))
                throw new InvalidOperationException($"Blueprint '{blueprint.Path}' uses unknown template '{blueprint.Template}'.");
            return GameRuntime.Invoke(_create, template, blueprint.GameObject, (Guid?)Guid.NewGuid(), false)
                ?? throw new InvalidOperationException($"Template '{blueprint.Template}' made no entity for '{blueprint.Path}'.");
        }
    }
}
