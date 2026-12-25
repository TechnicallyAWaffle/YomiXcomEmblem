using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>What a prediction (BattleSimulation.Predict) came to: the branch battle it ran, from when, its impact, who it involved.</summary>
    public class Prediction
    {
        public BattleSimulation Branch;      // the forked battle, run on past the impact (its Timeline is what to show)
        public UnitCommand Order;
        public float StartsAt;               // the present it was forked at
        public float ImpactAt = -1f;         // the order's first hit landing (its ability resolving, if it has no hits); -1: none
        public float EndsAt;                 // how far the branch was run
        public int FirstEvent;               // the branch's first event after the present (Timeline.Events index)
        public readonly HashSet<string> Involved = new HashSet<string>();   // the ordering unit, and every unit its ability touched
    }

    /// <summary>
    /// What a plan played out in a fork came to (BattleSimulation.PredictPlan): the order panel's ghost in Planning Mode,
    /// and where the next order would be given from.
    /// </summary>
    public class PlanPreview
    {
        public BattleSimulation Branch;   // the forked battle the plan was played out in (its Timeline is what the ghost shows)
        public string UnitId;
        public float StartsAt;            // the present it was forked at
        public float EndsAt;              // when the plan was over (the unit free to act again), or how far it was run
        public int FirstEvent;            // the branch's first event after the present (Timeline.Events index)
        public Unit Ghost;                // the unit as the plan leaves it (the branch's own, at EndsAt)
        public UnitCommand Failed;        // the order of the plan it could not carry out (null: none)
        public string FailedReason;       // why
        public bool Finished;             // played out to the end within the time allowed
    }

    /// <summary>What an order would do to one unit if it connects (BattleSimulation.Forecast).</summary>
    public class HitForecast
    {
        public float Damage, Blocked, Shielded, Healed, Strain;   // Blocked: stopped by its Block. Strain below 0: relieved
        public readonly List<Vector3> Weakpoints = new List<Vector3>();   // the ones it would break (directions, as WeakpointsInfo)
    }

    /// <summary>
    /// BattleSimulation: predicting how an order would play out (the order panel's hold-right-click preview). The battle is
    /// forked (Fork: the same battle, nothing shared with this one), the order given in the fork, and the fork run on with
    /// every other unit doing nothing whenever it could act and no dodge rolls at all (NoDodges), until TailSeconds past
    /// the order's first hit. Nothing in this battle changes.
    /// </summary>
    public partial class BattleSimulation
    {

        /// <summary>
        /// Fork the battle and run 'order' in it: the other decisions open now ('pending': the order panel's, the ordering
        /// unit's own among them) and every later one are answered with doing nothing; it stops 'tailSeconds' after the
        /// order's impact, or 'maxSeconds' after now if there is none by then. Null if 'order' can't be given.
        /// </summary>
        public Prediction Predict(UnitCommand order, IList<DecisionRequest> pending, float tailSeconds = 3f, float maxSeconds = 15f)
        {
            if (order == null || order.Action == null) return null;
            var b = Fork();
            if (b == null) return null;
            b.NoDodges = true;
            b.NoExecutions = true;
            var nothing = new IdleAI { Seconds = 0.25f };
            b.EnemyAI = nothing; b.AllyAI = nothing; b.MaddenedAI = nothing;
            var p = new Prediction { Branch = b, Order = order.Clone(), StartsAt = b.Now, FirstEvent = b.Timeline.Events.Count };
            p.Involved.Add(order.UnitId);
            b.SubmitCommand(order.Clone());
            if (pending != null) foreach (var d in pending) if (d != null && d.UnitId != order.UnitId) DoNothing(b, d);
            float until = b.Now + maxSeconds;
            int guard = 0;
            while (b.Outcome == BattleOutcome.InProgress && guard++ < 2000)
            {
                float stopAt = p.ImpactAt >= 0f ? p.ImpactAt + tailSeconds : until;
                if (b.Now >= stopAt - 1e-4f) break;
                var seg = b.RunUntilDecision(stopAt - b.Now);
                FindImpact(p);
                if (seg.End == SegmentEnd.DecisionNeeded && seg.Decisions != null) foreach (var d in seg.Decisions) DoNothing(b, d);
            }
            FindImpact(p);
            p.EndsAt = b.Now;
            return p;
        }

        /// <summary>
        /// Fork the battle and play 'orders' (one unit's plan, sent as they will be) out in it, every other unit doing nothing
        /// whenever it could act and no dodges: until the unit is free to act again (the plan played out, or an order of it
        /// refused), or 'maxSeconds' from now. Nothing in this battle changes. Null if there is nothing to play.
        /// </summary>
        public PlanPreview PredictPlan(IList<UnitCommand> orders, IList<DecisionRequest> pending, float maxSeconds = 30f)
        {
            return PredictPlan(orders, pending, maxSeconds, false);
        }

        private PlanPreview PredictPlan(IList<UnitCommand> orders, IList<DecisionRequest> pending, float maxSeconds, bool hitsLand)
        {
            if (orders == null || orders.Count == 0 || orders[0] == null) return null;
            string id = orders[0].UnitId;
            var b = Fork();
            if (b == null) return null;
            b.NoDodges = true;
            b.NoExecutions = true;
            var nothing = new IdleAI { Seconds = 0.25f };
            b.EnemyAI = nothing; b.AllyAI = nothing; b.MaddenedAI = nothing;
            if (hitsLand) b.HitsLand = true;
            var p = new PlanPreview { Branch = b, UnitId = id, StartsAt = b.Now, FirstEvent = b.Timeline.Events.Count };
            foreach (var o in orders) if (o != null) b.SubmitCommand(o.Clone());
            if (pending != null) foreach (var d in pending) if (d != null && d.UnitId != id) DoNothing(b, d);
            float until = b.Now + maxSeconds;
            int guard = 0;
            while (b.Outcome == BattleOutcome.InProgress && b.Now < until - 1e-4f && guard++ < 2000)
            {
                var seg = b.RunUntilDecision(until - b.Now);
                if (seg.End != SegmentEnd.DecisionNeeded || seg.Decisions == null) break;
                DecisionRequest own = null;
                foreach (var d in seg.Decisions) if (d != null && d.UnitId == id) { own = d; break; }
                if (own != null)
                {
                    p.Finished = true;
                    if (own.Reason != null) { p.Failed = own.Failed; p.FailedReason = own.Reason; }
                    break;
                }
                foreach (var d in seg.Decisions) DoNothing(b, d);
            }
            p.EndsAt = b.Now;
            p.Ghost = b.GetUnit(id);
            return p;
        }

        /// <summary>
        /// What the last of 'orders' would do to each unit it touches, if it connects: the orders played out in a fork
        /// (PredictPlan) with every hit landing, and 'tailSeconds' more for what is still on its way (a projectile, a burn).
        /// By unit id; empty if it does nothing to anyone or can't be given. Nothing in this battle changes.
        /// </summary>
        public Dictionary<string, HitForecast> Forecast(IList<UnitCommand> orders, IList<DecisionRequest> pending, float tailSeconds = 1.5f)
        {
            var found = new Dictionary<string, HitForecast>();
            var p = PredictPlan(orders, pending, 30f, true);
            if (p == null || p.FailedReason != null) return found;
            var b = p.Branch;
            float until = b.Now + tailSeconds;
            for (int i = 0; i < 2000 && b.Outcome == BattleOutcome.InProgress && b.Now < until - 1e-4f; i++)
            {
                var seg = b.RunUntilDecision(until - b.Now);
                if (seg.Decisions != null) foreach (var d in seg.Decisions) if (d != null) DoNothing(b, d);
            }
            ReadForecast(b.Timeline.Events, p.FirstEvent, orders[orders.Count - 1], found);
            return found;
        }

        private void ReadForecast(List<TimelineEvent> events, int first, UnitCommand order, Dictionary<string, HitForecast> found)
        {
            string actor = order.UnitId, ability = order.Action != null ? order.Action.Id : null;
            int from = first;
            for (int i = first; i < events.Count; i++)   // a plan: only what its last order does
                if (events[i].Type == EventType.ActionStarted && events[i].ActorId == actor && events[i].Payload is ActionStartedInfo && ((ActionStartedInfo)events[i].Payload).ActionId == ability) from = i;
            var open = new Dictionary<string, Vector3[]>();   // the weakpoints each unit had
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e.Type == EventType.Weakpoints)
                {
                    var w = (WeakpointsInfo)e.Payload;
                    Vector3[] had;
                    if (i >= from && w.Broken > 0 && open.TryGetValue(e.ActorId, out had) && had != null)
                        foreach (var d in had)
                            if (w.Directions == null || !w.Directions.Any(x => (x - d).sqrMagnitude < 1e-4f)) Of(found, e.ActorId).Weakpoints.Add(d);
                    open[e.ActorId] = w.Directions;
                }
                if (i < from) continue;
                bool own = e.ActorId == actor && e.TargetId != null;
                if (own && e.TargetId != actor && e.Type == EventType.Damage)
                {
                    var d = (DamageInfo)e.Payload;
                    var f = Of(found, e.TargetId);
                    f.Damage += d.Amount; f.Blocked += d.BlockedAmount; f.Shielded += d.ShieldedAmount;
                }
                else if (own && e.Type == EventType.Heal && e.Payload is float) Of(found, e.TargetId).Healed += (float)e.Payload;
                else if (e.Type == EventType.StrainChanged && e.ActorId != actor)
                {
                    // Its own recovery and drift go on meanwhile: only a gain, or a change as the order touches it, is the order's.
                    var u = GetUnit(e.ActorId);
                    float amount = ((StrainInfo)e.Payload).Amount;
                    if ((amount > 0f && u != null && u.StrainDrift <= 0f) || TouchedNow(events, i, actor)) Of(found, e.ActorId).Strain += amount;
                }
            }
        }

        /// <summary>Does 'actor' do something to the unit whose strain changed (event 'i') at that very moment?</summary>
        private static bool TouchedNow(List<TimelineEvent> events, int i, string actor)
        {
            var e = events[i];
            for (int step = -1; step <= 1; step += 2)
                for (int j = i + step; j >= 0 && j < events.Count && Mathf.Abs(events[j].SimTime - e.SimTime) < 1e-4f; j += step)
                    if (events[j].ActorId == actor && events[j].TargetId == e.ActorId) return true;
            return false;
        }

        private static HitForecast Of(Dictionary<string, HitForecast> found, string id)
        {
            HitForecast f;
            if (!found.TryGetValue(id, out f)) found[id] = f = new HitForecast();
            return f;
        }

        /// <summary>Answer a decision in a prediction by doing nothing: stand idle, keep charging, let a redirect choose itself.</summary>
        private static void DoNothing(BattleSimulation b, DecisionRequest d)
        {
            var u = b.GetUnit(d.UnitId);
            if (u == null || !u.IsAlive) return;
            switch (d.Kind)
            {
                case DecisionKind.Charge: b.SubmitCommand(UnitCommand.ContinueCharge(u.Id, 0.25f)); break;
                case DecisionKind.Redirect: b.SubmitCommand(b.AutoRedirect(u)); break;
                case DecisionKind.DodgeDash: b.SubmitDodgeDash(u.Id, 0); break;   // none roll (NoDodges): only if one was already on its way
                default: b.SubmitCommand(UnitCommand.Idle(u.Id, 0.25f)); break;
            }
        }

        /// <summary>The order's impact (its ability's first Damage or Miss, else its ActionResolved) and who it involved so far.</summary>
        private static void FindImpact(Prediction p)
        {
            var events = p.Branch.Timeline.Events;
            string actor = p.Order.UnitId;
            var def = p.Order.Action;
            for (int i = p.FirstEvent; i < events.Count; i++)
            {
                var e = events[i];
                if (e.ActorId != actor) continue;
                if (e.TargetId != null && e.TargetId != actor && (p.ImpactAt < 0f || e.SimTime <= p.ImpactAt + 3f)) p.Involved.Add(e.TargetId);
                if (p.ImpactAt >= 0f) continue;
                string id = e.Type == EventType.Damage && e.Payload is DamageInfo ? ((DamageInfo)e.Payload).ActionId
                          : e.Type == EventType.Miss && e.Payload is MissInfo ? ((MissInfo)e.Payload).ActionId : null;
                if (id != null && (id == def.Id || (def.LinkedAction != null && id == def.LinkedAction.Id))) p.ImpactAt = e.SimTime;
            }
            if (p.ImpactAt >= 0f) return;
            // An ability with no hits: its landing.
            for (int i = p.FirstEvent; i < events.Count; i++)
            {
                var e = events[i];
                if (e.ActorId == actor && e.Type == EventType.ActionResolved && e.Payload is ActionResolvedInfo && ((ActionResolvedInfo)e.Payload).ActionId == def.Id
                    && !HasHits(def)) { p.ImpactAt = e.SimTime; return; }
            }
        }

        /// <summary>Does 'def' land hits (rolls to hit, or deals damage), so its impact is its first hit rather than its landing?</summary>
        private static bool HasHits(ActionDefinition def)
        {
            return def.Damage > 0f || ActionBehaviors.Get(def.BehaviorId).RollsToHit(def);
        }
    }
}
