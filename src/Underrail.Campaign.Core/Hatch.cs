using System;
using System.Collections;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// A hatch in the floor ("Go Down"): the hatch aspect TDEA (class c2r) takes whoever uses it to a waypoint (TDEA:D), in
    /// another zone (TDEA:L) or, without one, in this zone. Made as the game's own conversion script makes them (bgi, from a
    /// Doors\MetalTrapDoor): the sprite Objects\Utilities\Steeltrapdoor (FOSEA, keyed SEA), the hatch keyed as the usable
    /// aspect (UEA), usable from all four sides; sized and placed like the game's 3 hatches (0.7 × 0.7, 0.15 into the tile).
    /// It can carry a lock (LEA), an owner (PEA) like a door. RESEARCH.md: Hatches.
    /// </summary>
    public sealed class Hatch
    {
        public const string Model = @"Objects\Utilities\Steeltrapdoor", TrapDoorBlueprint = @"doors\metaltrapdoor";

        private readonly object _aspect;

        public Hatch(GameRuntime game, object entity)
        {
            Entity = entity;
            _aspect = entity.Prop("Aspects").Items().FirstOrDefault(game.TypeForTag("TDEA").IsInstanceOfType);
        }

        public object Entity { get; }
        public bool IsHatch => _aspect != null;

        /// <summary>The zone it leads to; null: a waypoint of this zone.</summary>
        public string Zone { get => _aspect.Get("TDEA:L") as string; set => _aspect.Set("TDEA:L", string.IsNullOrWhiteSpace(value) ? null : value.Trim()); }
        public string Waypoint { get => _aspect.Get("TDEA:D") as string; set => _aspect.Set("TDEA:D", string.IsNullOrWhiteSpace(value) ? null : value.Trim()); }
        /// <summary>Open: "Go Down" works at once; closed: the player opens it first.</summary>
        public bool Open { get => (bool)_aspect.Get("TDEA:O"); set => _aspect.Set("TDEA:O", value); }

        /// <summary>Places a hatch at a tile (into the zone's layer) leading to <paramref name="zone"/> / <paramref name="waypoint"/>.</summary>
        public static Hatch Place(GameRuntime game, ZoneDocument doc, object area, Blueprints blueprints, int x, int y, string zone, string waypoint, bool open = false)
        {
            var bp = blueprints.All.FirstOrDefault(b => b.Path == TrapDoorBlueprint) ?? throw new InvalidOperationException($"the palette has no {TrapDoorBlueprint}");
            var entity = doc.Place(area, blueprints, bp, new Vector3(x, y, 0));
            // The trap door's template puts it into the zone itself; hatches live in the layer (all 3 of the game's do).
            if (doc.Layer != null && !doc.IsLayerEntity(area, entity))
            {
                doc.Delete(area, entity);
                doc.Restore(area, entity, toLayer: true);
            }
            var hatchAspect = Activator.CreateInstance(game.TypeForTag("TDEA"), entity);
            var sprite = Activator.CreateInstance(game.TypeForTag("FOSEA"), entity);
            sprite.Set("SEA:M", Model);
            var directions = (IList)Activator.CreateInstance(Data.Field(hatchAspect.GetType(), "UEA:AD").FieldType);
            var direction = directions.GetType().GetGenericArguments()[0];
            foreach (var d in new[] { "East", "West", "North", "South" }) directions.Add(Enum.Parse(direction, d));
            hatchAspect.Set("UEA:AD", directions);
            hatchAspect.Set("UEA:FO", true);
            // The sound aspect (TASEA) the game's hatches carry: the hatch plays its open, close and fail sounds through it,
            // with no check (without it "Go Down" fails).
            var sound = entity.Prop("Aspects").Items().FirstOrDefault(game.TypeForTag("TASEA").IsInstanceOfType) == null
                ? Activator.CreateInstance(game.TypeForTag("TASEA"), entity) : null;
            sound?.Set("TASEA:SN", true);
            foreach (var (tag, aspect) in new[] { ("SEA", sprite), ("UEA", hatchAspect) }.Concat(sound != null ? new[] { ("TASEA", sound) } : new (string, object)[0]))
            {
                var type = game.TypeForTag(tag);
                var remove = entity.GetType().GetMethods().First(m => m.Name == "RemoveAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
                GameRuntime.Invoke(remove.MakeGenericMethod(type), entity);
                var set = entity.GetType().GetMethods().Single(m => m.Name == "SetAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
                GameRuntime.Invoke(set.MakeGenericMethod(type), entity, aspect);
            }
            var north = Enum.Parse(entity.Prop("VisualDirection").GetType(), "North");
            entity.SetProp("VisualDirection", north);
            entity.SetProp("Size", new Vector3(0.7f, 0.7f, 0));
            // Walkable and drawn with the ground, like the game's hatches (the trap door's own tile formation blocks walking).
            entity.SetProp("TileFormationModifiers", Activator.CreateInstance(entity.Prop("TileFormationModifiers").GetType()));
            entity.Set("E4:IG", true);
            doc.Move(area, entity, new Vector3(x + 0.15f, y + 0.15f, 0));
            var h = new Hatch(game, entity) { Zone = zone, Waypoint = waypoint, Open = open };
            return h;
        }
    }
}
