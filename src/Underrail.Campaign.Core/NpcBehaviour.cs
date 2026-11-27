using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// A placed NPC's behaviour settings: the AI aspect's (IEA) property collection (IEA:C, the game's PropertyCollection),
    /// read by its behaviour (IEA:B, e.g. humanSoldier). Patrols (RESEARCH.md: Patrols): PatrolRoute is the list of waypoint
    /// names it walks between, PatrolWaypointDelayTime the pause at each (milliseconds), FacePatrolWaypointDirectionOnDelay
    /// whether it turns to the waypoint's facing while it waits. In the game's zones 540 NPCs patrol, nearly all with the
    /// humanSoldier or soldierPatrol behaviour; property names from the game's own list (ddq).
    /// </summary>
    public sealed class NpcBehaviour
    {
        public const string RouteProperty = "PatrolRoute", DelayProperty = "PatrolWaypointDelayTime", FaceProperty = "FacePatrolWaypointDirectionOnDelay";

        /// <summary>Behaviours the game's patrolling NPCs have (most common first).</summary>
        public static readonly string[] PatrollingBehaviours = { "humanSoldier", "soldierPatrol", "plasmaSentry", "coilSpider", "giantWeaver", "rigGuard" };

        private readonly object _ai;

        public NpcBehaviour(GameRuntime game, object entity)
        {
            _ai = entity.Prop("Aspects").Items().FirstOrDefault(game.TypeForTag("IEA").IsInstanceOfType);
        }

        /// <summary>Whether the entity has an AI at all (creatures do; a few scripted characters don't).</summary>
        public bool Exists => _ai != null;

        /// <summary>The behaviour (IEA:B), e.g. humanSoldier.</summary>
        public string Behaviour => _ai?.Get("IEA:B") as string;

        public bool CanPatrol => PatrollingBehaviours.Contains(Behaviour);

        private object Properties
        {
            get
            {
                var pc = _ai.Get("IEA:C");
                if (pc == null)
                {
                    pc = Activator.CreateInstance(Data.Field(_ai.GetType(), "IEA:C").FieldType);
                    _ai.Set("IEA:C", pc);
                }
                return pc;
            }
        }

        private object Get(string name) => _ai == null ? null : GameRuntime.Invoke(Properties.GetType().GetMethod("GetPropertyValue"), Properties, name);
        private void Set(string name, object value) => GameRuntime.Invoke(Properties.GetType().GetMethod("SetPropertyValue"), Properties, name, value);
        private void Remove(string name) => GameRuntime.Invoke(Properties.GetType().GetMethod("RemoveProperty"), Properties, name);

        /// <summary>The waypoints it patrols between, in order (a copy; empty: it doesn't patrol).</summary>
        public List<string> Route => (Get(RouteProperty) as IEnumerable)?.Cast<object>().Select(x => x as string).Where(x => x != null).ToList() ?? new List<string>();

        /// <summary>Seconds it waits at each waypoint.</summary>
        public double WaitSeconds => Get(DelayProperty) is int ms ? ms / 1000.0 : 0;

        /// <summary>Whether it turns to the waypoint's facing while it waits.</summary>
        public bool FaceWaypoint => Get(FaceProperty) is bool b && b;

        /// <summary>
        /// Sets the patrol: the route (an empty route ends the patrol and removes the three settings), the wait at each waypoint,
        /// whether it faces the waypoint's direction meanwhile (the game's usual: 10 s, facing).
        /// </summary>
        public void SetPatrol(IList<string> route, double waitSeconds = 10, bool face = true)
        {
            if (_ai == null) throw new InvalidOperationException("this entity has no AI (IEA)");
            if (route == null || route.Count == 0)
            {
                foreach (var p in new[] { RouteProperty, DelayProperty, FaceProperty }) Remove(p);
                return;
            }
            Set(RouteProperty, route.ToList());
            Set(DelayProperty, (int)Math.Round(Math.Max(0, waitSeconds) * 1000));
            Set(FaceProperty, face);
        }

        /// <summary>The three patrol settings exactly as they are (null: not set), to put back on undo.</summary>
        public object[] Snapshot()
            => new[] { RouteProperty, DelayProperty, FaceProperty }.Select(n => Get(n) is IEnumerable list && !(list is string) ? (object)list.Cast<object>().Select(x => x as string).ToList() : Get(n)).ToArray();

        public void Restore(object[] snapshot)
        {
            var names = new[] { RouteProperty, DelayProperty, FaceProperty };
            for (int i = 0; i < names.Length; i++)
                if (snapshot[i] == null) Remove(names[i]);
                else Set(names[i], snapshot[i] is List<string> l ? l.ToList() : snapshot[i]);
        }
    }
}
