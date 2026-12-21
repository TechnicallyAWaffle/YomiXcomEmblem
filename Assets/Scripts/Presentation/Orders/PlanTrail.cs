using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Planning Mode's order trail: the route the plan's ghost takes (OrderInputState.Preview, played out in a fork), read
    /// from the fork's own events, and where each ability of the plan is used along it. The order panel draws the route on
    /// the ground and numbers each order there (PlayerOrdersUI.DrawPlanTrail).
    ///
    /// A walk is followed by time: from its MoveStarted, at its speed along its path, so a walk cut short (a new path from
    /// where it got to, or an ability started) ends where the unit got to, not where it was headed. Anything else that moves
    /// the unit (a dash, a knockback) shows as a straight line to where it was next seen. A Transcended Move shows without its
    /// deviations, as it did while it was aimed (TranscendedRoute.Plain).
    /// </summary>
    public class PlanTrail
    {
        /// <summary>The route, from where the unit stands now to where the plan leaves it.</summary>
        public readonly List<Vector3> Route = new List<Vector3>();
        /// <summary>The stretches of Route through the air: each the index of the point it starts at.</summary>
        public readonly HashSet<int> Flown = new HashSet<int>();
        /// <summary>Where each ability of the plan was started, in order (moves aren't in it). Only the ones the fork got to.</summary>
        public readonly List<Vector3> AbilitiesAt = new List<Vector3>();

        /// <summary>The trail of 'preview' for the unit as it stands now ('start'). 'transcended': the plan's Transcended Moves.</summary>
        public static PlanTrail From(PlanPreview preview, Unit start, IEnumerable<TranscendedRoute> transcended = null)
        {
            var t = new PlanTrail();
            if (preview == null || preview.Branch == null || start == null) return t;
            t.Route.Add(start.Position);
            var unit = preview.Branch.GetUnit(preview.UnitId);
            var events = preview.Branch.Timeline.Events;

            // The walk under way: where its path begins in Route, when it began, and how it goes (speed, build-up).
            int walkAt = -1; float walkFrom = 0f, shown = 1f; var walk = default(MoveInfo);   // shown: metres of Route per metre moved
            for (int i = preview.FirstEvent; i < events.Count; i++)
            {
                var e = events[i];
                if (e.ActorId != preview.UnitId) continue;
                if ((e.Type == EventType.MoveStarted || e.Type == EventType.TranscendedFlight) && e.Payload is MoveInfo)
                {
                    var move = (MoveInfo)e.Payload;
                    if (walkAt >= 0) t.Settle(walkAt, walkFrom, walk, shown, e.SimTime);
                    if (move.Path == null || move.Path.Count == 0) { walkAt = -1; continue; }
                    var path = Plain(move, transcended) ?? move.Path;
                    shown = path == move.Path ? 1f : FlightSystem.Length(path) / Mathf.Max(0.01f, FlightSystem.Length(move.Path));
                    t.Add(path[0]);
                    walkAt = t.Route.Count - 1;
                    for (int k = 1; k < path.Count; k++)
                    {
                        if (e.Type == EventType.TranscendedFlight) t.Flown.Add(t.Route.Count - 1);
                        t.Route.Add(path[k]);
                    }
                    walkFrom = e.SimTime; walk = move;
                }
                else if (e.Type == EventType.ActionStarted && e.Payload is ActionStartedInfo)
                {
                    var info = (ActionStartedInfo)e.Payload;
                    if (info.Free || Moves(unit, info.ActionId)) continue;
                    if (walkAt >= 0) { t.Settle(walkAt, walkFrom, walk, shown, e.SimTime); walkAt = -1; }
                    t.AbilitiesAt.Add(t.Route[t.Route.Count - 1]);
                }
            }
            if (walkAt >= 0) t.Settle(walkAt, walkFrom, walk, shown, preview.EndsAt);
            if (preview.Ghost != null) t.Add(preview.Ghost.Position);   // moved some other way at the end (a dash)
            return t;
        }

        /// <summary>'move' without its deviations: the way of the Transcended Move among 'transcended' that ends where it does. Null: none.</summary>
        private static List<Vector3> Plain(MoveInfo move, IEnumerable<TranscendedRoute> transcended)
        {
            if (transcended == null || move.Ramp.Boost <= 1f) return null;
            Vector3 end = move.Path[move.Path.Count - 1];
            var way = transcended.FirstOrDefault(w => w != null && (w.End - end).sqrMagnitude < 0.25f && (w.Plain[0] - move.Path[0]).sqrMagnitude < 0.25f);
            return way != null ? way.Plain : null;
        }

        /// <summary>A point on, unless it is where the route already is.</summary>
        private void Add(Vector3 p)
        {
            if ((Route[Route.Count - 1] - p).sqrMagnitude > 0.01f) Route.Add(p);
        }

        /// <summary>The walk whose path starts at Route[from] (sent at 'began') is over at 'at': cut it where it got to.</summary>
        private void Settle(int from, float began, MoveInfo walk, float shown, float at)
        {
            if (walk.Speed <= 0f) return;
            float left = walk.DistanceAt(at - began) * shown;
            for (int i = from; i < Route.Count - 1; i++)
            {
                float leg = Vector3.Distance(Route[i], Route[i + 1]);
                if (left < leg)
                {
                    var end = Vector3.Lerp(Route[i], Route[i + 1], leg > 1e-4f ? left / leg : 0f);
                    Route.RemoveRange(i + 1, Route.Count - i - 1);
                    Add(end);
                    Flown.RemoveWhere(k => k >= Route.Count - 1);
                    return;
                }
                left -= leg;
            }
        }

        /// <summary>Is the action of this id a move (a walk, a Dash), so not one of the plan's numbered abilities?</summary>
        private static bool Moves(Unit unit, string actionId)
        {
            var def = unit != null ? unit.KnownActions().FirstOrDefault(a => a != null && a.Id == actionId) : null;
            return def != null && ActionBehaviors.Get(def.BehaviorId).CountsAsMove;
        }
    }
}
