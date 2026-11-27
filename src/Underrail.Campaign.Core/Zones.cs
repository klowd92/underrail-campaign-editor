using System;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Zone (.uz, tag Z) and zone layer (_L1.uzl, tag ZL) operations. A zone holds areas (tile grid, static entities,
    /// triggers) and waypoints; layer 1 holds the interactive entities (NPCs, doors, containers) per area, matched by area id.
    /// </summary>
    public sealed class Zones
    {
        private readonly GameRuntime _game;

        public Zones(GameRuntime game) => _game = game;

        public object ReadZone(string path) => _game.Read(path, "Z");
        public object ReadLayer(string path) => _game.Read(path, "ZL");
        public void WriteZone(string path, object zone) => _game.Write(path, "Z", zone, compressed: true);
        public void WriteLayer(string path, object layer) => _game.Write(path, "ZL", layer, compressed: true);

        /// <summary>The zone's name (E2:N). The game finds zone files by this name: Maps\Locale\Static\&lt;name&gt;.uz.</summary>
        public static string Name(object zone) => (string)zone.Get("E2:N");
        public static void Rename(object zone, string name) => zone.Set("E2:N", name);

        public static object Area(object zone, int index = 0) => zone.Prop("Areas").Items().ElementAt(index);

        /// <summary>The layer's entity list for an area (layer area entries are matched to areas by the area's id).</summary>
        public static System.Collections.IList LayerEntities(object layer, object area)
        {
            var areaId = area.Get("E2:I");
            var areaLayer = layer.Get("ZL:AL").Items().Single(al => Equals(al.Prop("AreaId"), areaId));
            return (System.Collections.IList)areaLayer.Prop("Entities");
        }

        /// <summary>The first entity in a layer with the given name (E2:N), e.g. an NPC.</summary>
        public static object FindEntity(object layer, object area, string name)
            => LayerEntities(layer, area).Cast<object>().FirstOrDefault(e => (string)e.Get("E2:N") == name)
               ?? throw new InvalidOperationException($"No entity named '{name}' in the layer.");

        /// <summary>Removes the triggers whose names match; returns how many were removed.</summary>
        public static int RemoveTriggers(object area, Func<string, bool> nameMatches)
        {
            var triggers = (System.Collections.IList)area.Prop("Triggers");
            var doomed = triggers.Cast<object>().Where(t => nameMatches((string)t.Prop("Name"))).ToList();
            foreach (var t in doomed)
                triggers.Remove(t);
            return doomed.Count;
        }

        public static object FindTrigger(object area, string name)
            => area.Prop("Triggers").Items().FirstOrDefault(t => (string)t.Prop("Name") == name)
               ?? throw new InvalidOperationException($"No trigger named '{name}' in area '{area.Get("E2:N")}'.");

        /// <summary>A zone transition's destination (ZTT:D, tag LR): zone name and the waypoint the player arrives at.</summary>
        public object Destination(string zoneName, string waypoint)
            => Activator.CreateInstance(_game.TypeForTag("LR"), zoneName, waypoint);

        /// <summary>Points an existing zone transition trigger somewhere else.</summary>
        public void Retarget(object transition, string zoneName, string waypoint) => transition.Set("ZTT:D", Destination(zoneName, waypoint));

        /// <summary>Adds a zone transition trigger (ZTT): stepping into the rectangle moves the player to <paramref name="waypoint"/> in <paramref name="zoneName"/>.</summary>
        public object AddTransition(object area, string name, Point location, int width, int height, string zoneName, string waypoint)
        {
            var trigger = Activator.CreateInstance(_game.TypeForTag("ZTT"));
            trigger.SetProp("Name", name);
            trigger.SetProp("Location", location);
            trigger.SetProp("Size", Activator.CreateInstance(_game.TypeForTag("S"), width, height));
            trigger.SetProp("Layer", 0);
            trigger.SetProp("Area", area);
            trigger.Set("ZTT:D", Destination(zoneName, waypoint));
            ((System.Collections.IList)area.Prop("Triggers")).Add(trigger);
            return trigger;
        }

        /// <summary>Removes a trigger from its area.</summary>
        public static void RemoveTrigger(object area, object trigger) => ((System.Collections.IList)area.Prop("Triggers")).Remove(trigger);

        /// <summary>Puts a removed trigger back (undo).</summary>
        public static void RestoreTrigger(object area, object trigger)
        {
            trigger.SetProp("Area", area);
            ((System.Collections.IList)area.Prop("Triggers")).Add(trigger);
        }

        /// <summary>Removes a waypoint: the zone's public bool (waypoint) method.</summary>
        public void RemoveWaypoint(object zone, object waypoint)
        {
            var type = _game.TypeForTag("W");
            var remove = zone.GetType().GetMethods().Single(m => m.ReturnType == typeof(bool) && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == type);
            GameRuntime.Invoke(remove, zone, waypoint);
        }

        /// <summary>Adds an existing waypoint object to the zone (undo of a removal).</summary>
        public void RestoreWaypoint(object zone, object waypoint)
        {
            var type = _game.TypeForTag("W");
            var add = zone.GetType().GetMethods().Single(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == type);
            GameRuntime.Invoke(add, zone, waypoint);
        }

        public object ParseDirection(string direction) => Enum.Parse(_game.Assembly.GetType("Ouroboros.Playfield.Space.HorizontalDirection", true), direction);

        public string[] Directions => Enum.GetNames(_game.Assembly.GetType("Ouroboros.Playfield.Space.HorizontalDirection", true));

        /// <summary>
        /// A new zone with one area of <paramref name="width"/> × <paramref name="height"/> tiles, every tile filled by
        /// <paramref name="fill"/> (a floor entity factory, called once per tile), lighting copied from <paramref name="lightingFrom"/>
        /// (an area of another zone; a new area's lighting is black), a waypoint "Start" in the middle, and an empty layer 1.
        /// </summary>
        public (object Zone, object Layer) NewZone(string name, int width, int height, Func<object> fill, object lightingFrom, Entities entities)
        {
            var zoneType = _game.TypeForTag("Z");
            var areaType = _game.TypeForTag("A6");
            var zone = Activator.CreateInstance(zoneType, name);
            var size = Activator.CreateInstance(_game.TypeForTag("S"), width, height);
            // (id, name, size, initialize = false): initializing would deploy the area into a running playfield.
            var area = Activator.CreateInstance(areaType, Guid.NewGuid(), name, size, false);
            GameRuntime.Invoke(areaType.GetMethod("FillTiles").MakeGenericMethod(_game.TypeForTag("T1")), area);
            var addArea = zoneType.GetMethods().Single(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == areaType);
            GameRuntime.Invoke(addArea, zone, area);
            if (lightingFrom != null)
                foreach (var p in new[] { "MinimalLightning", "MaximalLightning", "StartingLightning" })
                    area.SetProp(p, lightingFrom.Prop(p));
            if (fill != null)
                for (int x = 0; x < width; x++)
                    for (int y = 0; y < height; y++)
                    {
                        var floor = fill();
                        floor.SetProp("Location", new Vector3(x, y, 0));
                        entities.Add(area, floor);
                    }
            AddWaypoint(zone, area, "Start", new Vector3(width / 2, height / 2, 0), "South");
            // The game's own layer split (the original editor's): moves layer-1 content out of the zone into a new layer,
            // with an entry for every area.
            var layerType = _game.TypeForTag("ZL");
            var split = layerType.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Single(m => m.ReturnType == layerType && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { zoneType, typeof(int), typeof(bool) }));
            var layer = GameRuntime.Invoke(split, null, zone, 1, false);
            return (zone, layer);
        }

        /// <summary>Adds a waypoint (arrival point for transitions, or a named spot for scripts). Direction: North, Northeast, East, ... (HorizontalDirection).</summary>
        public object AddWaypoint(object zone, object area, string name, Vector3 location, string direction)
        {
            var waypointType = _game.TypeForTag("W");
            var waypoint = Activator.CreateInstance(waypointType, name);
            waypoint.SetProp("AreaName", (string)area.Get("E2:N"));
            waypoint.SetProp("Location", location);
            waypoint.SetProp("Direction", Enum.Parse(_game.Assembly.GetType("Ouroboros.Playfield.Space.HorizontalDirection", true), direction));
            waypoint.SetProp("Layer", 0);
            // The zone's own "add waypoint" method: public, void, one waypoint parameter. It also sets the waypoint's zone.
            var add = zone.GetType().GetMethods().Single(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType == waypointType);
            GameRuntime.Invoke(add, zone, waypoint);
            return waypoint;
        }
    }
}
