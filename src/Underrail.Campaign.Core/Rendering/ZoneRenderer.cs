using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core.Rendering
{
    /// <summary>What an entity is, for the view filters: the game draws floors, then ground things, then the rest.</summary>
    public enum SceneKind { Floor, Ground, Wall, Object, Creature }

    public sealed class RenderOptions
    {
        /// <summary>Also draw sprites the game hides (SEA:D, and the game editor's markers such as Floor\MetaTiles).</summary>
        public bool EditorOnlySprites;
        /// <summary>Outline triggers, mark waypoints and creatures (PNG output; the editor draws its own overlays).</summary>
        public bool Overlays = true;
        /// <summary>Draw the zone layer's entities (NPCs, doors, containers) when a layer is given.</summary>
        public bool LayerEntities = true;
    }

    /// <summary>
    /// The game's isometric projection and draw order (1.3.1.2: a7m.vq, a7m.a(a2f, Vector2), eg0, cx0):
    /// <list type="bullet">
    /// <item>tile (x, y, z) → screen ((x − y)·48, (x + y)·24 − z·53) — base tile half size 48×24 and height unit 53
    ///   from data\Meta\Materialization\timelapse-locale.ums;</item>
    /// <item>a sprite's top-left = screen + half − (anchor + half)·scale, source rectangle = model frame;</item>
    /// <item>order: floors, then ground, then the rest; then visual priority; then the far-to-near sum x + sx + y + sy; then x.</item>
    /// </list>
    /// Lighting is not applied: sprites show at full light times their brightness factor (SEA:B).
    /// </summary>
    public sealed class ZoneRenderer
    {
        public const int HalfWidth = 48, HalfHeight = 24, HeightUnit = 53;

        private static readonly ConcurrentDictionary<Type, bool> SpriteAspectTypes = new ConcurrentDictionary<Type, bool>();
        private readonly GameRuntime _game;
        private CharacterBodies _bodies;
        private bool _bodiesFailed;

        /// <summary>The game's body table (body name → sprite complex), read once; null if it can't be found (then a body is
        /// drawn by the complex of its own name, which is right for most).</summary>
        private CharacterBodies Bodies
        {
            get
            {
                if (_bodies == null && !_bodiesFailed)
                {
                    try { _bodies = new CharacterBodies(_game); }
                    catch (Exception) { _bodiesFailed = true; }
                }
                return _bodies;
            }
        }

        public ZoneRenderer(GameRuntime game, SpriteLibrary sprites)
        {
            _game = game;
            Sprites = sprites;
        }

        public SpriteLibrary Sprites { get; }
        internal GameRuntime Game => _game;

        public static (float X, float Y) Screen(float x, float y, float z) => ((x - y) * HalfWidth, (x + y) * HalfHeight - z * HeightUnit);

        /// <summary>Builds the scene of one area: every entity's sprites in draw order, on a canvas sized to fit.</summary>
        public Scene BuildScene(object zone, object layer, int areaIndex, RenderOptions options = null)
            => new Scene(this, zone, layer, Zones.Area(zone, areaIndex), options ?? new RenderOptions());

        /// <summary>Renders an area to a canvas, with overlays if requested (for PNG output).</summary>
        public Scene Render(object zone, object layer, int areaIndex, RenderOptions options = null)
        {
            options = options ?? new RenderOptions();
            var scene = BuildScene(zone, layer, areaIndex, options);
            scene.Draw(scene.Canvas.Bounds);
            if (options.Overlays)
                scene.DrawOverlays();
            return scene;
        }

        /// <summary>
        /// A picture of one entity (its first sprite, or the creature's standing pose), e.g. for palette previews.
        /// Returns the texture and source rectangle, or null if nothing can be drawn.
        /// </summary>
        public (Texture Texture, Rectangle Source)? Preview(object entity)
        {
            int missing = 0;
            var piece = Pieces(entity, new RenderOptions { EditorOnlySprites = true }, ref missing).FirstOrDefault();
            return piece == null ? ((Texture, Rectangle)?)null : (piece.Texture, piece.Source);
        }

        internal static bool IsSpriteAspect(Type type) => SpriteAspectTypes.GetOrAdd(type, t =>
        {
            try { Data.Field(t, "SEA:M"); return true; }
            catch (MissingMemberException) { return false; }
        });

        /// <summary>Where the game's editor keeps its marker sprites (the Floor\MetaTiles "void" tiles, numbered markers, arrows).</summary>
        public const string EditorMarkerTextures = @"Locale\Meta\";

        /// <summary>
        /// Whether a sprite model is one of the game editor's markers (its texture is in Locale\Meta). Zones use Floor\MetaTiles
        /// (formation code 1: blocked) to mark see-through tiles; in the game they don't show.
        /// </summary>
        public bool IsEditorMarker(string modelName)
        {
            var model = string.IsNullOrEmpty(modelName) ? null : Sprites.Model(modelName);
            return model?.Texture != null && model.Texture.StartsWith(EditorMarkerTextures, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The sprite aspects an entity draws: its own, and the parts of a composite aspect (CEA4: several sprites as one entity,
        /// e.g. a building's shadow or things on a desk; the game draws each part, eg0).
        /// </summary>
        public IEnumerable<object> SpriteAspects(object entity)
        {
            var composite = _game.TypeForTag("CEA4");
            foreach (var aspect in entity.Prop("Aspects").Items())
            {
                if (IsSpriteAspect(aspect.GetType()))
                    yield return aspect;
                else if (composite.IsInstanceOfType(aspect) && aspect.Get("CEA4:C") is System.Collections.IEnumerable parts)
                    foreach (var part in parts)
                        if (part != null && IsSpriteAspect(part.GetType()))
                            yield return part;
            }
        }

        /// <summary>The sprites an entity shows (one per sprite aspect or composite part), at screen positions relative to tile (0, 0).</summary>
        internal List<ScenePiece> Pieces(object entity, RenderOptions options, ref int missing)
        {
            var pieces = new List<ScenePiece>();
            var location = (Vector3)entity.Prop("Location");
            foreach (var aspect in SpriteAspects(entity))
            {
                if ((bool)aspect.Get("SEA:D") && !options.EditorOnlySprites)
                    continue;
                var model = Sprites.Model((string)aspect.Get("SEA:M"));
                if (model == null) { missing++; continue; }
                if (!options.EditorOnlySprites && model.Texture != null && model.Texture.StartsWith(EditorMarkerTextures, StringComparison.OrdinalIgnoreCase))
                    continue;
                var textureOverride = (string)aspect.Get("SEA:T");
                var texture = Sprites.Texture(string.IsNullOrEmpty(textureOverride) ? model.Texture : textureOverride);
                if (texture == null) { missing++; continue; }
                var scale = (Vector2)aspect.Get("SEA:S");
                if (scale.X <= 0 || scale.Y <= 0) scale = Vector2.One;
                var tint = (Color?)aspect.Get("SEA:CO") ?? Color.White;
                float alpha = (float?)aspect.Get("SEA:AO") ?? 1f;
                float brightness = (float)aspect.Get("SEA:B");
                brightness = brightness <= 0 ? 1 : Math.Min(1, brightness);
                var source = model.Source((Point)aspect.Get("SEA:F"));
                var (sx, sy) = Screen(location.X, location.Y, location.Z);
                float x = sx + HalfWidth - (model.Anchor.X + HalfWidth) * scale.X;
                float y = sy + HalfHeight - (model.Anchor.Y + HalfHeight) * scale.Y;
                pieces.Add(new ScenePiece
                {
                    Entity = entity,
                    Aspect = aspect,
                    Model = model,
                    Texture = texture,
                    Source = source,
                    Local = new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(source.Width * scale.X), (int)Math.Round(source.Height * scale.Y)),
                    R = (int)(tint.R * brightness), G = (int)(tint.G * brightness), B = (int)(tint.B * brightness),
                    A = (int)(tint.A * alpha),
                });
            }
            if (pieces.Count == 0)
            {
                var creature = CreaturePiece(entity, location, ref missing);
                if (creature != null) pieces.Add(creature);
            }
            return pieces;
        }

        /// <summary>Animations tried for a standing creature: stand (unarmed), idle, then whatever the model has.</summary>
        private static readonly string[] StandingAnimations = { "st", "id" };

        /// <summary>
        /// A creature (aspect CEA, model CEA:M: a body name, drawn by its sprite complex from <see cref="CharacterBodies"/>:
        /// "rb" by "pl_rb") standing still. Humanoids are model complexes ("Creatures\cmd2" holds
        /// "st", "st_p", "mv", "a1"... : animation, then the weapon kind), others a single model ("Creaturesoar").
        /// Frame = (animation step, facing), the facing being the entity's visual direction (LE2:AVD), as in eg0.
        /// The game picks the animation from the character's state and weapon; the editor shows the unarmed stand.
        /// </summary>
        private ScenePiece CreaturePiece(object entity, Vector3 location, ref int missing)
        {
            var creatureType = _game.TypeForTag("CEA");
            var creature = entity.Prop("Aspects").Items().FirstOrDefault(a => creatureType.IsInstanceOfType(a));
            if (creature == null) return null;
            var name = creature.Get("CEA:M") as string;
            if (string.IsNullOrEmpty(name)) return null;
            var complex = "Creatures\\" + (Bodies?.SpriteComplex(name) ?? name);
            // Standing first (st, id), then those with a weapon suffix (st_xpbls), then the rest. A model whose texture names
            // the animation without the suffix ("...\st" for st_xpbls) is drawn from the file named like the model.
            var all = Sprites.ComplexModels(complex).ToList();
            string Leaf(string n) => n.Substring(n.LastIndexOf('\\') + 1);
            var names = StandingAnimations.Select(a => complex + "\\" + a)
                .Concat(StandingAnimations.SelectMany(a => all.Where(n => Leaf(n).StartsWith(a + "_", StringComparison.OrdinalIgnoreCase))))
                .Concat(new[] { complex }).Concat(all);
            SpriteModel model = null; Texture texture = null;
            foreach (var n in names)
            {
                var m = Sprites.Model(n);
                if (m?.Texture == null) continue;
                var t = Sprites.Texture(m.Texture);
                if (t == null && m.Texture.Contains("\\")) t = Sprites.Texture(m.Texture.Substring(0, m.Texture.LastIndexOf('\\') + 1) + Leaf(n));
                if (t != null) { model = m; texture = t; break; }
            }
            if (texture == null) { missing++; return null; }
            int facing = Convert.ToInt32(entity.Get("LE2:AVD"));
            var source = model.Source(new Point(0, facing));
            if (source.Bottom > texture.Height) source = model.Source(Point.Zero);
            var (sx, sy) = Screen(location.X, location.Y, location.Z);
            return new ScenePiece
            {
                Entity = entity, Aspect = creature, Model = model, Texture = texture, Source = source,
                Local = new Rectangle((int)Math.Round(sx - model.Anchor.X), (int)Math.Round(sy - model.Anchor.Y), source.Width, source.Height),
                R = 255, G = 255, B = 255, A = 255,
            };
        }
    }

    /// <summary>One sprite of an entity.</summary>
    public sealed class ScenePiece
    {
        public object Entity, Aspect;
        public SpriteModel Model;
        public Texture Texture;
        public Rectangle Source;
        /// <summary>Destination relative to tile (0, 0)'s screen position; add the scene offset for canvas coordinates.</summary>
        public Rectangle Local;
        public int R, G, B, A;
    }

    /// <summary>
    /// A retained rendering of one area: entities in draw order with their sprites, and the canvas they are drawn on.
    /// Edits rebuild only the changed entity and redraw only the region it covers.
    /// </summary>
    public sealed class Scene
    {
        private const int Margin = 64;
        private readonly ZoneRenderer _renderer;
        private readonly RenderOptions _options;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly Dictionary<object, Entry> _byEntity = new Dictionary<object, Entry>(ReferenceComparer.Instance);

        internal Scene(ZoneRenderer renderer, object zone, object layer, object area, RenderOptions options)
        {
            _renderer = renderer;
            _options = options;
            Zone = zone;
            Layer = layer;
            Area = area;

            var entities = area.Prop("Entities").Items().ToList();
            if (layer != null && options.LayerEntities)
                entities.AddRange(Zones.LayerEntities(layer, area).Cast<object>());
            int missing = 0;
            foreach (var e in entities)
                AddEntry(e, ref missing);
            MissingModels = missing;
            Sort();

            var size = area.Prop("Size");
            TilesWide = size.Get<int>("W");
            TilesHigh = size.Get<int>("H");
            float minX = ZoneRenderer.Screen(0, TilesHigh, 0).X, maxX = ZoneRenderer.Screen(TilesWide, 0, 0).X + 2 * ZoneRenderer.HalfWidth;
            float minY = ZoneRenderer.Screen(0, 0, 0).Y, maxY = ZoneRenderer.Screen(TilesWide, TilesHigh, 0).Y + 2 * ZoneRenderer.HalfHeight;
            foreach (var p in _entries.SelectMany(e => e.Pieces))
            {
                minX = Math.Min(minX, p.Local.Left); minY = Math.Min(minY, p.Local.Top);
                maxX = Math.Max(maxX, p.Local.Right); maxY = Math.Max(maxY, p.Local.Bottom);
            }
            OffsetX = (int)Math.Ceiling(Margin - minX);
            OffsetY = (int)Math.Ceiling(Margin - minY);
            Canvas = new Canvas((int)Math.Ceiling(maxX - minX) + 2 * Margin, (int)Math.Ceiling(maxY - minY) + 2 * Margin, 0xFF101010);
        }

        public object Zone { get; }
        public object Layer { get; }
        public object Area { get; }
        public Canvas Canvas { get; }
        public int OffsetX { get; }
        public int OffsetY { get; }
        public int TilesWide { get; }
        public int TilesHigh { get; }
        public int MissingModels { get; private set; }
        public int SpriteCount => _entries.Sum(e => e.Pieces.Count);
        public IEnumerable<object> Entities => _entries.Select(e => e.Entity);

        /// <summary>
        /// The view filters: how opaque each entity is drawn (0 hides it, 1 as the game draws it); null draws everything.
        /// Things drawn under half opacity can't be clicked: clicks go through to what lies behind. After changing what it
        /// returns, <see cref="Refresh"/> the entities that changed (or <see cref="Draw"/> everything).
        /// </summary>
        public Func<object, SceneKind, float> Opacity { get; set; }

        public SceneKind KindOf(object entity) => _byEntity.TryGetValue(entity, out var e) ? e.Kind : SceneKind.Object;

        private float OpacityOf(Entry e) => Opacity == null ? 1 : Math.Max(0, Math.Min(1, Opacity(e.Entity, e.Kind)));

        /// <summary>Redraws where the given entities are (their opacity changed); returns the region.</summary>
        public Rectangle Refresh(IEnumerable<object> entities)
        {
            var region = Rectangle.Empty;
            foreach (var b in entities.Select(BoundsOf).Where(b => !b.IsEmpty))
                region = region.IsEmpty ? b : Rectangle.Union(region, b);
            if (!region.IsEmpty) Draw(region);
            return region;
        }

        /// <summary>Entities of a kind (walls, floors...).</summary>
        public IEnumerable<object> EntitiesOf(SceneKind kind) => _entries.Where(e => e.Kind == kind).Select(e => e.Entity);

        /// <summary>Every entity with a visible pixel at a canvas point, the one drawn on top first (the stack to pick through).</summary>
        public List<object> StackAt(int x, int y)
        {
            var list = new List<object>();
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var entry = _entries[i];
                if (OpacityOf(entry) <= 0) continue;
                foreach (var p in entry.Pieces)
                    if (Canvas.Opaque(p.Texture, p.Source, Dest(p), x, y)) { list.Add(entry.Entity); break; }
            }
            return list;
        }

        /// <summary>
        /// How much of an entity the game's view hides behind walls drawn after it (in front): the share of its visible
        /// pixels (sampled every 2) covered by a wall's, and the wall covering most. Walls are drawn at full opacity in the
        /// game, whatever the editor's view filters show.
        /// </summary>
        public double CoveredByWalls(object entity, out object wall, Func<object, bool> counts = null)
        {
            wall = null;
            if (!_byEntity.TryGetValue(entity, out var target) || target.Pieces.Count == 0) return 0;
            int index = _entries.IndexOf(target);
            var bounds = BoundsOf(entity);
            var walls = _entries.Skip(index + 1).Where(e => e.Kind == SceneKind.Wall && (counts == null || counts(e.Entity)) && e.Pieces.Select(Dest).Any(d => d.Intersects(bounds))).ToList();
            if (walls.Count == 0) return 0;
            int seen = 0, covered = 0;
            var hits = new Dictionary<Entry, int>();
            for (int y = bounds.Top; y < bounds.Bottom; y += 2)
                for (int x = bounds.Left; x < bounds.Right; x += 2)
                {
                    if (!target.Pieces.Any(p => Canvas.Opaque(p.Texture, p.Source, Dest(p), x, y))) continue;
                    seen++;
                    var by = walls.FirstOrDefault(w => w.Pieces.Any(p => Canvas.Opaque(p.Texture, p.Source, Dest(p), x, y)));
                    if (by == null) continue;
                    covered++;
                    hits[by] = hits.TryGetValue(by, out var n) ? n + 1 : 1;
                }
            if (hits.Count > 0) wall = hits.OrderByDescending(kv => kv.Value).First().Key.Entity;
            return seen == 0 ? 0 : (double)covered / seen;
        }

        /// <summary>Canvas position of tile (x, y, z): the top-left of its 96×48 bounding box.</summary>
        public (float X, float Y) Project(float x, float y, float z)
        {
            var (sx, sy) = ZoneRenderer.Screen(x, y, z);
            return (sx + OffsetX, sy + OffsetY);
        }

        /// <summary>The tile under a canvas point, at height 0.</summary>
        public (int X, int Y) TileAt(double px, double py)
        {
            double u = (px - OffsetX - ZoneRenderer.HalfWidth) / ZoneRenderer.HalfWidth;   // x − y
            double v = (py - OffsetY) / ZoneRenderer.HalfHeight;                         // x + y
            return ((int)Math.Floor((u + v) / 2), (int)Math.Floor((v - u) / 2));
        }

        /// <summary>Clears and redraws the region.</summary>
        public void Draw(Rectangle clip)
        {
            clip = Rectangle.Intersect(clip, Canvas.Bounds);
            if (clip.Width <= 0 || clip.Height <= 0) return;
            Canvas.Clear(clip);
            foreach (var entry in _entries)
            {
                float opacity = OpacityOf(entry);
                if (opacity <= 0) continue;
                foreach (var p in entry.Pieces)
                {
                    var dest = Dest(p);
                    if (dest.Intersects(clip))
                        Canvas.Draw(p.Texture, p.Source, dest, p.R, p.G, p.B, (int)(p.A * opacity), clip);
                }
            }
        }

        /// <summary>The canvas rectangle covered by an entity's sprites (empty if none).</summary>
        public Rectangle BoundsOf(object entity)
        {
            if (!_byEntity.TryGetValue(entity, out var entry) || entry.Pieces.Count == 0)
                return Rectangle.Empty;
            return entry.Pieces.Select(Dest).Aggregate(Rectangle.Union);
        }

        public IReadOnlyList<ScenePiece> PiecesOf(object entity) => _byEntity.TryGetValue(entity, out var e) ? e.Pieces : (IReadOnlyList<ScenePiece>)new ScenePiece[0];

        /// <summary>Re-reads an entity after it changed (location, frame, model...) and redraws. Returns the redrawn region.</summary>
        public Rectangle Update(object entity)
        {
            var before = BoundsOf(entity);
            if (_byEntity.TryGetValue(entity, out var old))
            {
                _entries.Remove(old);
                _byEntity.Remove(entity);
            }
            int missing = 0;
            AddEntry(entity, ref missing);
            Sort();
            return Redraw(before, BoundsOf(entity));
        }

        /// <summary>Adds a new entity's sprites and redraws.</summary>
        public Rectangle Add(object entity) => Update(entity);

        /// <summary>Removes an entity's sprites and redraws.</summary>
        public Rectangle Remove(object entity)
        {
            var before = BoundsOf(entity);
            if (_byEntity.TryGetValue(entity, out var old))
            {
                _entries.Remove(old);
                _byEntity.Remove(entity);
            }
            return Redraw(before, Rectangle.Empty);
        }

        /// <summary>The topmost entity with a visible pixel at a canvas point, or null.</summary>
        public object HitTest(int x, int y, Func<object, bool> filter = null)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var entry = _entries[i];
                if (filter != null && !filter(entry.Entity)) continue;
                if (OpacityOf(entry) < 0.5f) continue;   // hidden or see-through: click what lies behind
                for (int j = entry.Pieces.Count - 1; j >= 0; j--)
                {
                    var p = entry.Pieces[j];
                    if (Canvas.Opaque(p.Texture, p.Source, Dest(p), x, y))
                        return entry.Entity;
                }
            }
            return null;
        }

        /// <summary>Triggers (green exits, yellow others), waypoints (blue) and creatures (red), drawn into the canvas.</summary>
        public void DrawOverlays()
        {
            var game = _renderer.Game;
            var transition = game.TypeForTag("ZTT");
            foreach (var t in Area.Prop("Triggers").Items())
            {
                var p = (Point)t.Prop("Location");
                var s = t.Prop("Size");
                bool exit = transition.IsInstanceOfType(t);
                Canvas.Diamond(Project, p.X, p.Y, s.Get<int>("W"), s.Get<int>("H"), ZoneRenderer.HalfWidth, exit ? 0x40103010u : 0x30302808u, fill: true);
                Canvas.Diamond(Project, p.X, p.Y, s.Get<int>("W"), s.Get<int>("H"), ZoneRenderer.HalfWidth, exit ? 0xFF40E040u : 0xFFE0C030u, fill: false);
            }
            var areaName = (string)Area.Get("E2:N");
            foreach (var wp in Zone.Prop("Waypoints").Items().Where(x => (string)x.Prop("AreaName") == areaName))
            {
                var l = (Vector3)wp.Prop("Location");
                Canvas.Diamond(Project, l.X + 0.3f, l.Y + 0.3f, 0.4f, 0.4f, ZoneRenderer.HalfWidth, 0xC02060E0u, fill: true);
            }
            var creature = game.TypeForTag("CEA");
            foreach (var e in _entries.Where(e => e.Entity.Prop("Aspects").Items().Any(a => creature.IsInstanceOfType(a))))
                Canvas.Diamond(Project, e.Location.X + 0.15f, e.Location.Y + 0.15f, 0.7f, 0.7f, ZoneRenderer.HalfWidth, 0xC0D02020u, fill: true);
        }

        private Rectangle Redraw(Rectangle a, Rectangle b)
        {
            var region = a.IsEmpty ? b : b.IsEmpty ? a : Rectangle.Union(a, b);
            if (!region.IsEmpty)
                Draw(region);
            return region;
        }

        private Rectangle Dest(ScenePiece p) => new Rectangle(p.Local.X + OffsetX, p.Local.Y + OffsetY, p.Local.Width, p.Local.Height);

        private void AddEntry(object entity, ref int missing)
        {
            var entry = new Entry(entity, _renderer.Game) { Pieces = _renderer.Pieces(entity, _options, ref missing) };
            _entries.Add(entry);
            _byEntity[entity] = entry;
        }

        private void Sort()
        {
            // List.Sort isn't stable; the sequence number keeps equal entities in their original order.
            for (int i = 0; i < _entries.Count; i++) _entries[i].Sequence = i;
            _entries.Sort(Compare);
        }

        /// <summary>The game's entity order (cx0).</summary>
        private static int Compare(Entry x, Entry y)
        {
            int c = x.Class.CompareTo(y.Class);
            if (c != 0) return c;
            c = x.Priority.CompareTo(y.Priority);
            if (c != 0) return c;
            c = x.Depth.CompareTo(y.Depth);
            if (c != 0) return c;
            c = x.Location.X.CompareTo(y.Location.X);
            return c != 0 ? c : x.Sequence.CompareTo(y.Sequence);
        }

        private sealed class Entry
        {
            public Entry(object entity, GameRuntime game)
            {
                Entity = entity;
                Location = (Vector3)entity.Prop("Location");
                var size = (Vector3)entity.Prop("Size");
                Class = (bool)entity.Prop("IsFloor") ? -2 : (bool)entity.Prop("IsGround") ? -1 : 0;
                var aspects = entity.Prop("Aspects").Items().ToList();
                Kind = Class == -2 ? SceneKind.Floor : Class == -1 ? SceneKind.Ground
                    : aspects.Any(game.TypeForTag("WEA").IsInstanceOfType) ? SceneKind.Wall
                    : aspects.Any(game.TypeForTag("CEA").IsInstanceOfType) ? SceneKind.Creature : SceneKind.Object;
                Priority = Convert.ToInt32(entity.Prop("VisualPriority"));
                Depth = Location.X + size.X + Location.Y + size.Y;
            }

            public readonly object Entity;
            public readonly Vector3 Location;
            public readonly int Class, Priority;
            public readonly SceneKind Kind;
            public readonly float Depth;
            public int Sequence;
            public List<ScenePiece> Pieces;
        }

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
