using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// Doors and containers: cc22's own read in words (owner, lock, contents, random loot), then a palette door and container
    /// given an owner, a lock with a key, contents and an opening job, a guarded area added; saved into a scratch campaign and
    /// read back.
    /// </summary>
    internal static class ObjectTest
    {
        public static void Run(GameRuntime game, string campaign)
        {
            void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            if (Directory.Exists(campaign)) Directory.Delete(campaign, true);
            var blueprints = new Blueprints(game);
            var catalog = ZoneDocument.Catalog(game, new[] { campaign });

            // The game's own: cc22's doors and desk (RESEARCH.md: Doors, containers, owners, patrols).
            var cc22 = ZoneDocument.Open(game, catalog.Single(z => z.Name == "cc22"));
            var layer = Zones.LayerEntities(cc22.Layer, cc22.Area(0)).Cast<object>().Select(e => new PlacedObject(game, e)).ToList();
            var door = layer.FirstOrDefault(o => o.IsDoor && (Vector3)o.Entity.Prop("Location") == new Vector3(22, 37, 0));
            Check(door != null && door.Owner != null && door.OwnerList("PEA:PF").Contains("coreCity_praetorianSecurity") && door.OpenSound == "MetalDoorOpen",
                $"cc22's door at 22,37: protectors {(door?.Owner == null ? "none" : string.Join(", ", door.OwnerList("PEA:PF")))}, sound {door?.OpenSound}");
            var desk = layer.FirstOrDefault(o => o.IsContainer && (Vector3)o.Entity.Prop("Location") == new Vector3(21, 38, 0));
            Check(desk != null && desk.Owner != null && desk.OwnerList("PEA:PF").Contains("coreCity"),
                $"cc22's desk at 21,38: owned by coreCity ({PlacedObject.HostilityModes[desk?.HostilityMode ?? 0]})");
            var looted = layer.FirstOrDefault(o => o.IsContainer && o.RandomLoot?.Count > 0);
            Check(looted != null, $"a cc22 container with random loot: {looted?.Entity.Get("E2:N")}: {(looted == null ? "" : string.Join("; ", looted.RandomLoot.Cast<object>().Select(looted.Describe)))}");
            var stocked = layer.FirstOrDefault(o => o.IsContainer && o.Contents.Count > 0);
            Check(stocked != null, $"a cc22 container with contents: {stocked?.Entity.Get("E2:N")}: {(stocked == null ? "" : string.Join(", ", stocked.Contents))}");
            var locked = layer.FirstOrDefault(o => o.Lock != null);
            Check(locked != null, $"a cc22 lock: {locked?.Entity.Get("E2:N")} locked {locked?.Locked}, {(locked?.Electronic == true ? "electronic" : "mechanical")}, skill {locked?.RequiredSkill}, key {locked?.KeyCode ?? "none"}");

            // cc22's usable objects: the "Climb up" crates (a game script job) and the manor's side door (sound, then travel to cc_tm).
            var usables = layer.Where(o => o.UsableObject != null).ToList();
            var climb = usables.FirstOrDefault(o => o.Name == "Climb up");
            var sideDoor = usables.FirstOrDefault(o => o.OnUse.Cast<object>().Any(j => Data.TagOf(game, j.GetType()) == "ZTJ"));
            Check(climb != null && climb.OnUse.Count == 1 && sideDoor != null,
                $"cc22's usable objects: {usables.Count}; 'Climb up' runs {(climb == null ? "?" : new TriggerLogic(game).Describe(climb.OnUse[0]))}; a door runs {(sideDoor == null ? "?" : string.Join("; ", sideDoor.OnUse.Cast<object>().Select(j => new TriggerLogic(game).Describe(j))))} (cursor {sideDoor?.Cursor})");

            // The palette's doors and containers: what they come with.
            var doc = ZoneDocument.Open(game, catalog.Single(z => z.Name == "cc7"));
            var area = doc.Area(0);
            foreach (var template in new[] { "DrT", "CmpObT", "CntT" })
            {
                var kinds = blueprints.All.Where(b => b.Template == template).Take(40).Select(b => new PlacedObject(game, blueprints.Create(b))).ToList();
                Console.WriteLine($"     {template}: {kinds.Count(k => k.IsDoor)} doors, {kinds.Count(k => k.IsContainer)} containers, {kinds.Count(k => k.Owner != null)} owned, " +
                    $"{kinds.Count(k => k.Lock != null)} locked, {kinds.Count(k => k.RandomLoot?.Count > 0)} with random loot (of the first {kinds.Count})");
            }

            // A door and a container from the palette, given everything.
            var doorBp = blueprints.All.First(b => b.Template == "DrT" && new PlacedObject(game, blueprints.Create(b)).IsDoor);
            var chestBp = blueprints.All.First(b => b.Template == "CntT" && new PlacedObject(game, blueprints.Create(b)).IsContainer);
            var newDoor = new PlacedObject(game, doc.Place(area, blueprints, doorBp, new Vector3(6, 9, 0)));
            var chest = new PlacedObject(game, doc.Place(area, blueprints, chestBp, new Vector3(7, 9, 0)));
            Check(newDoor.HasSettings && chest.HasSettings, $"placed {doorBp.Path} and {chestBp.Path}");

            newDoor.AddOwner();
            newDoor.OwnerList("PEA:PF").Add("coreCity");
            newDoor.HostilityMode = 2;
            var items = new Items(game);
            var key = items.All().First(i => i.Name != null && i.Name.EndsWith(" Key") && !i.Name.StartsWith("/"));
            newDoor.AddLock(60);
            newDoor.Electronic = true;
            newDoor.KeyCode = key.Code;
            newDoor.KeyConsumed = true;
            newDoor.OnOpen.Add(new TriggerLogic(game).SetVariable("context.test_doorOpened", true));
            newDoor.OpenSound = "MetalDoorOpen";

            chest.AddOwner();
            chest.OwnerList("PEA:OF").Add("player");
            var medkit = items.All().First(i => i.Path.IndexOf("health", StringComparison.OrdinalIgnoreCase) >= 0);
            chest.AddItem(medkit.Path, 3);
            var before = chest.SnapshotContents();
            chest.AddItem(items.All().First(i => i != medkit).Path, 1);
            chest.AddItem(medkit.Path, 2);
            var after = chest.SnapshotContents();
            chest.RestoreContents(before);
            Check(chest.Contents.Count == 1 && chest.Contents[0].Stacks == 3, "contents: undo puts back the first state: " + string.Join(", ", chest.Contents));
            chest.RestoreContents(after);
            chest.RemoveItem(chest.Contents.First(i => i.Path == medkit.Path));
            chest.AddItem(medkit.Path, 3);
            Check(chest.Contents.Count == 2, $"contents: {string.Join(", ", chest.Contents)}");
            var removed = chest.RemoveAspect("PEA");
            Check(chest.Owner == null && removed != null, "owner removed");
            chest.PutAspect("PEA", removed);
            Check(chest.Owner == removed && chest.OwnerList("PEA:OF").Contains("player"), "owner put back (undo)");

            chest.AddRandomLoot("Medical", 2, 8, 3, 0.5f);
            Check(chest.RandomLoot?.Count == 1, "random loot: " + chest.Describe(chest.RandomLoot[0]));
            // Patrols: cc22's manor guards, then a creature placed here walking between two new waypoints.
            var guards = Zones.LayerEntities(cc22.Layer, cc22.Area(0)).Cast<object>().Where(e => (string)e.Get("E2:N") == "Manor Guard").Select(e => new NpcBehaviour(game, e)).ToList();
            Check(guards.Any(gd => gd.Route.SequenceEqual(new[] { "pb1", "pb2" }) && gd.CanPatrol), "cc22's Manor Guards: " + string.Join("; ", guards.Select(gd => $"{gd.Behaviour} {string.Join(" > ", gd.Route)} wait {gd.WaitSeconds} s")));
            doc.AddWaypoint(area, "test_patrol_a", new Vector3(5, 12, 0), "South");
            doc.AddWaypoint(area, "test_patrol_b", new Vector3(9, 12, 0), "North");
            var walker = doc.Place(area, blueprints, blueprints.All.First(b => b.Template == "ChT" && b.Path.EndsWith("rathound")), new Vector3(6, 12, 0));
            var walkerAi = new NpcBehaviour(game, walker);
            var patrolBefore = walkerAi.Snapshot();
            walkerAi.SetPatrol(new[] { "test_patrol_a", "test_patrol_b" }, 4, false);
            walkerAi.Restore(patrolBefore);
            Check(walkerAi.Route.Count == 0, $"a rathound ({walkerAi.Behaviour}): patrol set, then undone");
            walkerAi.SetPatrol(new[] { "test_patrol_a", "test_patrol_b" }, 4, false);
            // A hatch down to a waypoint of this zone, locked: made as the game converts a trap door.
            var hatch = Hatch.Place(game, doc, area, blueprints, 12, 9, null, "test_patrol_b");
            var hatchObject = new PlacedObject(game, hatch.Entity);
            hatchObject.AddLock(30);
            Check(hatch.Entity.Prop("Aspects").Items().Any(game.TypeForTag("TASEA").IsInstanceOfType), "the hatch has the sound aspect it plays its sounds through (TASEA)");
            Check(hatch.IsHatch && hatchObject.HasSettings && hatchObject.Usable == null && ZoneCheck.FormationCodes(hatch.Entity).Count == 0,
                $"a hatch at 12,9: walkable, takes a lock ({string.Join(", ", hatch.Entity.Prop("Aspects").Items().Select(a => Data.TagOf(game, a.GetType())))})");
            // A crate from the palette (scenery in the zone itself) made usable: into the layer, "Climb up", travel to a waypoint.
            var crate = doc.Place(area, blueprints, blueprints.All.First(b => b.Path == @"objects\containers\metalcrate-h"), new Vector3(5, 10, 0));
            var crateObject = new PlacedObject(game, crate);
            Check(crateObject.CanMakeUsable && !doc.IsLayerEntity(area, crate), "a palette crate (scenery in the zone itself) can be made usable");
            doc.Delete(area, crate);
            doc.Restore(area, crate, toLayer: true);
            crateObject.AddUse();
            crateObject.Name = "Climb up";
            crateObject.Cursor = 4;
            crateObject.Sides = new[] { "East", "South" };
            crateObject.OnUse.Add(new TriggerLogic(game).TravelTo("cc7", "test_patrol_a"));
            var guarded = new TriggerLogic(game).AddGuardedArea(area, "test_guarded", new Point(5, 8), 4, 4, new[] { "coreCity" });
            doc.TouchZone();
            doc.Save(campaign);

            // Read back.
            var back = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new[] { campaign }).Single(z => z.Name == "cc7"));
            var backArea = back.Area(0);
            var objects = Zones.LayerEntities(back.Layer, backArea).Cast<object>().Select(e => new PlacedObject(game, e)).ToList();
            var d = objects.FirstOrDefault(o => (Vector3)o.Entity.Prop("Location") == new Vector3(6, 9, 0) && o.IsDoor);
            var c = objects.FirstOrDefault(o => (Vector3)o.Entity.Prop("Location") == new Vector3(7, 9, 0) && o.IsContainer);
            Check(d?.Owner != null && d.OwnerList("PEA:PF").SequenceEqual(new[] { "coreCity" }) && d.HostilityMode == 2, "read back: the door's owner");
            Check(c?.ProtectionMode == 3 && (bool)c.Owner.Get("PEA:SPE"), "read back: the owned container provokes when items are taken (CEA3:CPM 3) and says so (PEA:SPE)");
            Check(d?.Lock != null && d.Locked && d.Electronic && d.RequiredSkill == 60 && d.KeyCode == key.Code && d.KeyConsumed && d.Pickable,
                $"read back: the door's lock (electronic, skill 60, key {key.Name} {key.Code}, used up)");
            Check(d != null && d.OnOpen.Count == 1 && d.OpenSound == "MetalDoorOpen", "read back: the door's opening job and sound: " + (d == null ? "" : new TriggerLogic(game).Describe(d.OnOpen[0])));
            Check(c != null && c.Contents.Count == 2 && c.Contents.Any(i => i.Path == medkit.Path && i.Stacks == 3) && c.OwnerList("PEA:OF").Contains("player"),
                $"read back: the container's contents ({(c == null ? "" : string.Join(", ", c.Contents))}) and owner");
            Check(c?.RandomLoot?.Count == 1 && c.Describe(c.RandomLoot[0]) == "3 × random Medical item, level 2 to 8, 50% chance", "read back: the random loot: " + (c?.RandomLoot?.Count > 0 ? c.Describe(c.RandomLoot[0]) : "none"));
            var g = backArea.Prop("Triggers").Items().Select(new TriggerLogic(game).Guarded).FirstOrDefault(x => x != null && (string)x.Trigger.Prop("Name") == "test_guarded");
            Check(g != null && g.Guards.SequenceEqual(new[] { "coreCity" }) && g.Targets.SequenceEqual(new[] { "player" }) && g.Repeat, "read back: the guarded area");
            var backHatch = Zones.LayerEntities(back.Layer, backArea).Cast<object>().Select(e => new Hatch(game, e)).FirstOrDefault(x => x.IsHatch);
            Check(backHatch != null && backHatch.Zone == null && backHatch.Waypoint == "test_patrol_b" && !backHatch.Open && new PlacedObject(game, backHatch.Entity).Lock != null,
                "read back: the hatch (to test_patrol_b, closed, locked)");
            var backCrate = Zones.LayerEntities(back.Layer, backArea).Cast<object>().Select(e => new PlacedObject(game, e)).FirstOrDefault(o => o.UsableObject != null && o.Name == "Climb up");
            Check(backCrate != null && backCrate.Cursor == 4 && backCrate.Sides.SequenceEqual(new[] { "East", "South" }) && backCrate.OnUse.Count == 1,
                "read back: the usable crate ('Climb up', zone change cursor, east and south, " + (backCrate == null ? "?" : new TriggerLogic(game).Describe(backCrate.OnUse[0])) + ")");
            var rathound = Zones.LayerEntities(back.Layer, backArea).Cast<object>().Select(e => new NpcBehaviour(game, e)).FirstOrDefault(b => b.Route.Count > 0);
            Check(rathound != null && rathound.Route.SequenceEqual(new[] { "test_patrol_a", "test_patrol_b" }) && rathound.WaitSeconds == 4 && !rathound.FaceWaypoint, "read back: the patrol (2 waypoints, 4 s, not facing)");
            var problems = ZoneCheck.Run(game, back, ZoneDocument.Catalog(game, new[] { campaign }), campaign).Where(p => p.Subject == d?.Entity || p.Subject == c?.Entity || p.Subject == g?.Trigger).ToList();
            Check(problems.Count == 0, "zone check: nothing about them" + string.Concat(problems.Select(p => "\n       " + p)));
            var wall = blueprints.All.First(b => b.Template == "WlT");
            back.Place(backArea, blueprints, wall, new Vector3(13, 11, 0));
            var hidden = ZoneCheck.Run(game, back, ZoneDocument.Catalog(game, new[] { campaign }), campaign).FirstOrDefault(p => p.Subject == backHatch.Entity && p.Message.Contains("hides it"));
            Check(hidden != null, "zone check: a hatch just behind a wall: " + hidden?.Message);
            backCrate.OnUse.Clear();
            backCrate.OnUse.Add(new TriggerLogic(game).TravelTo("cc7", "no_such_waypoint"));
            var crateProblem = ZoneCheck.Run(game, back, ZoneDocument.Catalog(game, new[] { campaign }), campaign).FirstOrDefault(p => p.Subject == backCrate.Entity);
            Check(crateProblem != null && crateProblem.Message.Contains("no_such_waypoint"), "zone check: a usable object to a missing waypoint: " + crateProblem?.Message);
            backHatch.Zone = "no_such_zone";
            var hatchProblem = ZoneCheck.Run(game, back, ZoneDocument.Catalog(game, new[] { campaign }), campaign).FirstOrDefault(p => p.Subject == backHatch.Entity);
            Check(hatchProblem != null && hatchProblem.Severity == Severity.Error && hatchProblem.Message.Contains("no_such_zone"), "zone check: a hatch to a missing zone: " + hatchProblem?.Message);

            // Seeing through: walls in front of the usable crate at 5,10 hide it in the game's view (an info note); the editor's
            // view filters let clicks through see-through walls; walls a trigger hides when the player walks in don't count.
            var renderer = new Underrail.Campaign.Core.Rendering.ZoneRenderer(game, new Underrail.Campaign.Core.Rendering.SpriteLibrary(game));
            var front = new[] { (5, 11), (6, 11), (6, 10), (4, 11), (6, 12), (5, 12) }.Select(t => back.Place(backArea, blueprints, wall, new Vector3(t.Item1, t.Item2, 0))).ToList();
            back.ConnectWalls(backArea, front);
            var scene = renderer.BuildScene(back.Zone, back.Layer, 0);
            double covered = scene.CoveredByWalls(backCrate.Entity, out var coveringWall);
            var note = ZoneCheck.HiddenBehindWalls(game, scene, 0).FirstOrDefault(p => p.Subject == backCrate.Entity);
            Check(covered >= 0.9 && note?.Severity == Severity.Info && front.Contains(coveringWall), $"zone check: a usable crate {covered * 100:0}% behind walls: " + note?.Message);
            var bounds = scene.BoundsOf(backCrate.Entity);
            var spot = Enumerable.Range(bounds.Left, bounds.Width).SelectMany(x => Enumerable.Range(bounds.Top, bounds.Height).Select(y => (x, y)))
                .FirstOrDefault(pt => { var st = scene.StackAt(pt.x, pt.y); return st.Count > 1 && front.Contains(st[0]) && st.Contains(backCrate.Entity); });
            var onTop = scene.HitTest(spot.x, spot.y);
            scene.Opacity = (e, kind) => kind == Underrail.Campaign.Core.Rendering.SceneKind.Wall ? 0.3f : 1f;
            var through = scene.HitTest(spot.x, spot.y);
            scene.Opacity = (e, kind) => kind == Underrail.Campaign.Core.Rendering.SceneKind.Object ? 0f : 1f;
            var objectsHidden = scene.StackAt(spot.x, spot.y);
            scene.Opacity = null;
            Check(front.Contains(onTop) && through == backCrate.Entity && !objectsHidden.Contains(backCrate.Entity),
                $"view filters: at {spot.x},{spot.y} a wall is on top; see-through walls let the click reach the crate; hidden objects aren't in the stack");
            var sgv = Activator.CreateInstance(game.TypeForTag("SGV2"));   // the newer job (SGV has no public constructor)
            var ids = (System.Collections.IList)Activator.CreateInstance(Data.Field(sgv.GetType(), "SGV2:E").FieldType);
            foreach (var w in front) ids.Add(w.Get("E2:I").ToString());
            sgv.Set("SGV2:E", ids);
            new TriggerLogic(game).Add(backArea, "test_interior", new Point(4, 9), 2, 2).OnEnter.Add(sgv);
            Check(!ZoneCheck.HiddenBehindWalls(game, scene, 0).Any(p => p.Subject == backCrate.Entity), "zone check: walls a trigger hides (SGV2, a building's front) don't count");

            var walkerBack = Zones.LayerEntities(back.Layer, backArea).Cast<object>().First(e => new NpcBehaviour(game, e).Route.Count > 0);
            new NpcBehaviour(game, walkerBack).SetPatrol(new[] { "test_patrol_a", "nowhere" });
            var lost = ZoneCheck.Run(game, back, ZoneDocument.Catalog(game, new[] { campaign }), campaign).FirstOrDefault(p => p.Subject == walkerBack);
            Check(lost != null && lost.Message.Contains("nowhere"), "zone check: a patrol to a missing waypoint: " + lost?.Message);
        }
    }
}
