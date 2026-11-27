using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>Where a zone can be opened from.</summary>
    public sealed class ZoneEntry
    {
        public string Name;          // zone name = file name
        public string DisplayName;   // from the locale definition, if any
        public string ZonePath;
        public string LayerPath;     // null if the zone has no _L1 layer
        public string Source;        // "game" or the campaign folder name
        public override string ToString() => (DisplayName == null ? Name : $"{Name} — {DisplayName}") + (Source == "game" ? "" : $"   [{Source}]");
    }

    /// <summary>
    /// An open zone: its static part (.uz) and layer 1 (_L1.uzl), with the editing rules.
    /// Interactive entities (creatures, containers, doors, usable objects) go into the layer, the rest into the zone,
    /// as in the game's own zones. Saving always writes into a campaign folder, never into the game's data folder.
    /// </summary>
    public sealed class ZoneDocument
    {
        /// <summary>Templates whose entities the game keeps in layer 1 (NPCs, containers, doors, remains, usable objects).</summary>
        public static readonly HashSet<string> LayerTemplates = new HashSet<string> { "ChT", "ChPlT", "CntT", "DrT", "CmpObT", "RmT", "OCUsT" };

        private readonly GameRuntime _game;
        /// <summary>The game runtime the document was opened with.</summary>
        public GameRuntime Game => _game;
        private readonly Zones _zones;
        private readonly Entities _entities;

        private ZoneDocument(GameRuntime game, ZoneEntry entry)
        {
            _game = game;
            _zones = new Zones(game);
            _entities = new Entities(game);
            Entry = entry;
            Zone = _zones.ReadZone(entry.ZonePath);
            Layer = entry.LayerPath != null && File.Exists(entry.LayerPath) ? _zones.ReadLayer(entry.LayerPath) : null;
        }

        public static ZoneDocument Open(GameRuntime game, ZoneEntry entry) => new ZoneDocument(game, entry);

        public ZoneEntry Entry { get; private set; }
        public object Zone { get; private set; }
        public object Layer { get; private set; }
        public string Name => Zones.Name(Zone);
        public bool Dirty => ZoneDirty || LayerDirty;
        public bool ZoneDirty { get; private set; }
        public bool LayerDirty { get; private set; }
        public int AreaCount => Zone.Prop("Areas").Items().Count();

        public object Area(int index) => Zones.Area(Zone, index);

        public bool IsLayerEntity(object area, object entity)
            => Layer != null && Zones.LayerEntities(Layer, area).Contains(entity);

        /// <summary>Creates an entity from a blueprint at a tile and adds it to the zone or the layer.</summary>
        public object Place(object area, Blueprints blueprints, Blueprint blueprint, Vector3 location)
        {
            var entity = blueprints.Create(blueprint);
            entity.SetProp("Location", location);
            if (blueprint.Dialog != null) new Characters(_game).SetDialog(entity, blueprint.Dialog);
            if (blueprint.Store != null) Merchants.SetStore(_game, entity, blueprint.Store);
            if (Layer != null && LayerTemplates.Contains(blueprint.Template))
            {
                Zones.LayerEntities(Layer, area).Add(entity);
                LayerDirty = true;
            }
            else
            {
                _entities.Add(area, entity);
                ZoneDirty = true;
            }
            return entity;
        }

        public void Delete(object area, object entity)
        {
            if (IsLayerEntity(area, entity))
            {
                Zones.LayerEntities(Layer, area).Remove(entity);
                LayerDirty = true;
            }
            else
            {
                _entities.Remove(entity);
                ZoneDirty = true;
            }
        }

        public void Move(object area, object entity, Vector3 location)
        {
            if (IsLayerEntity(area, entity))
            {
                entity.SetProp("Location", location);
                LayerDirty = true;
            }
            else
            {
                _entities.Move(entity, location);
                ZoneDirty = true;
            }
        }

        /// <summary>Puts a deleted entity back where it was (undo of <see cref="Delete"/>).</summary>
        public void Restore(object area, object entity, bool toLayer)
        {
            if (toLayer)
            {
                Zones.LayerEntities(Layer, area).Add(entity);
                LayerDirty = true;
            }
            else
            {
                _entities.Add(area, entity);
                ZoneDirty = true;
            }
        }

        /// <summary>Re-picks the frames of walls at and next to the given entities; returns the walls that changed.</summary>
        public List<object> ConnectWalls(object area, IEnumerable<object> changed)
        {
            var result = _entities.ConnectWalls(_game, area, changed);
            if (result.Count > 0) ZoneDirty = true;
            return result;
        }

        // ----- Triggers and waypoints (all in the zone's static part) -----

        public object AddExit(object area, string name, Point location, int width, int height, string zone, string waypoint)
        {
            ZoneDirty = true;
            return _zones.AddTransition(area, name, location, width, height, zone, waypoint);
        }

        public void SetTriggerBounds(object trigger, Point location, int width, int height)
        {
            // A trigger ignores Location/Size while it belongs to an area ("deployed"), so detach it for the change.
            var area = trigger.Prop("Area");
            trigger.SetProp("Area", null);
            trigger.SetProp("Location", location);
            trigger.SetProp("Size", Activator.CreateInstance(_game.TypeForTag("S"), Math.Max(1, width), Math.Max(1, height)));
            trigger.SetProp("Area", area);
            ZoneDirty = true;
        }

        /// <summary>A new script trigger (see <see cref="ScriptTrigger"/>): player only, once, no jobs yet.</summary>
        public ScriptTrigger AddScriptTrigger(object area, string name, Point location, int width, int height)
        {
            ZoneDirty = true;
            return new TriggerLogic(_game).Add(area, name, location, width, height);
        }

        /// <summary>Marks the zone changed after a direct edit of a trigger (its condition, jobs, flags).</summary>
        public void TouchZone() => ZoneDirty = true;

        public void SetTriggerName(object trigger, string name) { trigger.SetProp("Name", name); ZoneDirty = true; }

        public bool IsExit(object trigger) => _game.TypeForTag("ZTT").IsInstanceOfType(trigger);

        public (string Zone, string Waypoint) ExitDestination(object trigger)
        {
            var d = trigger.Get("ZTT:D");
            return d == null ? (null, null) : ((string)d.Get("LR:LI"), (string)d.Get("LR:EI"));
        }

        public void SetExitDestination(object trigger, string zone, string waypoint) { _zones.Retarget(trigger, zone, waypoint); ZoneDirty = true; }

        public void DeleteTrigger(object area, object trigger) { Zones.RemoveTrigger(area, trigger); ZoneDirty = true; }

        public void RestoreTrigger(object area, object trigger) { Zones.RestoreTrigger(area, trigger); ZoneDirty = true; }

        public IEnumerable<object> Waypoints(object area)
        {
            var name = (string)area.Get("E2:N");
            return Zone.Prop("Waypoints").Items().Where(w => (string)w.Prop("AreaName") == name).ToList();
        }

        public object AddWaypoint(object area, string name, Vector3 location, string direction)
        {
            ZoneDirty = true;
            return _zones.AddWaypoint(Zone, area, name, location, direction);
        }

        public void SetWaypoint(object waypoint, string name, Vector3 location, string direction)
        {
            waypoint.SetProp("Name", name);
            waypoint.SetProp("Location", location);
            waypoint.SetProp("Direction", _zones.ParseDirection(direction));
            ZoneDirty = true;
        }

        public void DeleteWaypoint(object waypoint) { _zones.RemoveWaypoint(Zone, waypoint); ZoneDirty = true; }

        public void RestoreWaypoint(object waypoint) { _zones.RestoreWaypoint(Zone, waypoint); ZoneDirty = true; }

        public string[] Directions => _zones.Directions;

        /// <summary>Names of the waypoints of another zone (to pick an exit's arrival point). Reads the zone file.</summary>
        public static List<string> WaypointNames(GameRuntime game, ZoneEntry entry)
            => new Zones(game).ReadZone(entry.ZonePath).Prop("Waypoints").Items().Select(w => (string)w.Prop("Name"))
                .Where(n => !Guid.TryParse(n, out _)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// A new, unsaved zone of one area filled with a floor blueprint, lit like <paramref name="lightingFrom"/>.
        /// Save it with <see cref="Save"/>; it also needs a locale definition (<see cref="World"/>).
        /// </summary>
        public static ZoneDocument New(GameRuntime game, string name, int width, int height, Blueprints blueprints, Blueprint floor, object lightingFrom)
        {
            var zones = new Zones(game);
            var (zone, layer) = zones.NewZone(name, width, height, floor == null ? null : (Func<object>)(() => blueprints.Create(floor)), lightingFrom, new Entities(game));
            return new ZoneDocument(game, new ZoneEntry { Name = name, Source = "new" }, zone, layer);
        }

        private ZoneDocument(GameRuntime game, ZoneEntry entry, object zone, object layer)
        {
            _game = game;
            _zones = new Zones(game);
            _entities = new Entities(game);
            Entry = entry;
            Zone = zone;
            Layer = layer;
            ZoneDirty = LayerDirty = true;
        }

        /// <summary>Marks the document changed after a direct edit of an entity's data (frame, name...).</summary>
        public void Touch(object area, object entity)
        {
            if (IsLayerEntity(area, entity)) LayerDirty = true;
            else ZoneDirty = true;
        }

        /// <summary>
        /// Writes the changed parts into &lt;campaign&gt;\data\Maps\Locale\Static under the zone's name: the zone if its static
        /// part changed, the layer if it changed (an unchanged layer of a game zone stays the game's).
        /// </summary>
        public void Save(string campaignFolder, bool everything = false)
        {
            var folder = Path.Combine(campaignFolder, @"data\Maps\Locale\Static");
            var zonePath = Path.Combine(folder, Name + ".uz");
            var layerPath = Path.Combine(folder, Name + "_L1.uzl");
            if (ZoneDirty || everything || !File.Exists(zonePath))
            {
                foreach (var area in Zone.Prop("Areas").Items()) Light.Bake(area, false);
                WriteSafely(zonePath, p => _zones.WriteZone(p, Zone), "Z");
            }
            if (Layer != null && (LayerDirty || everything))
                WriteSafely(layerPath, p => _zones.WriteLayer(p, Layer), "ZL");
            Entry = new ZoneEntry
            {
                Name = Name, DisplayName = Entry.DisplayName, ZonePath = zonePath,
                LayerPath = File.Exists(layerPath) ? layerPath : Entry.LayerPath, Source = Path.GetFileName(campaignFolder),
            };
            ZoneDirty = LayerDirty = false;
        }

        /// <summary>
        /// Saves a copy under a new zone name with new ids for everything in it, then continues editing the copy.
        /// A new zone also needs a locale definition (see <see cref="World"/>) before transitions can lead to it.
        /// </summary>
        public void SaveAsNew(string campaignFolder, string newName)
        {
            if (string.IsNullOrWhiteSpace(newName) || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("Invalid zone name.", nameof(newName));
            Zones.Rename(Zone, newName);
            var ids = Ids.NewIds(Ids.Collect(Zone, Layer));
            Save(campaignFolder, everything: true);
            Ids.RemapFile(Entry.ZonePath, ids);
            if (Entry.LayerPath != null)
                Ids.RemapFile(Entry.LayerPath, ids);
            // Continue with the files as written (with their new ids).
            Zone = _zones.ReadZone(Entry.ZonePath);
            Layer = Entry.LayerPath != null ? _zones.ReadLayer(Entry.LayerPath) : null;
            var stale = Ids.Collect(Zone, Layer).Count(ids.ContainsKey);
            if (stale > 0)
                throw new InvalidOperationException($"{stale} original ids remain in the copy.");
            Entry.DisplayName = null;
        }

        /// <summary>Writes to a temporary file, reads it back with the game's serializer, then replaces the target.</summary>
        private void WriteSafely(string path, Action<string> write, string rootTag)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            write(temp);
            _game.Read(temp, rootTag);
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }

        /// <summary>
        /// Every zone that can be opened: the game's (data\Maps\Locale\Static) and each campaign's, campaigns first
        /// (a campaign's copy of a game zone replaces it). Display names come from the game's locale definitions.
        /// </summary>
        public static List<ZoneEntry> Catalog(GameRuntime game, IEnumerable<string> campaignFolders)
        {
            var gameFolder = Path.Combine(game.DataDirectory, @"Maps\Locale\Static");
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in new World(game).ReadOfficialLocales())
                names[(string)l.Prop("Id")] = (string)l.Prop("Name");

            var result = new Dictionary<string, ZoneEntry>(StringComparer.OrdinalIgnoreCase);
            void Scan(string folder, string source)
            {
                if (!Directory.Exists(folder)) return;
                foreach (var file in Directory.GetFiles(folder, "*.uz"))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (result.ContainsKey(name)) continue;
                    var layer = Path.Combine(folder, name + "_L1.uzl");
                    if (!File.Exists(layer))
                        layer = Path.Combine(gameFolder, name + "_L1.uzl"); // a campaign's copy of a game zone keeps the game's layer
                    result[name] = new ZoneEntry
                    {
                        Name = name,
                        DisplayName = names.TryGetValue(name, out var n) ? n : null,
                        ZonePath = file,
                        LayerPath = File.Exists(layer) ? layer : null,
                        Source = source,
                    };
                }
            }
            foreach (var campaign in campaignFolders)
                Scan(Path.Combine(campaign, @"data\Maps\Locale\Static"), Path.GetFileName(campaign));
            Scan(gameFolder, "game");
            return result.Values.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
