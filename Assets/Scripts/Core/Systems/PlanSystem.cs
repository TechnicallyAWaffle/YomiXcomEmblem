using System.Collections.Generic;

namespace TacticsGame.Core
{
    /// <summary>
    /// The orders each unit has waiting, owned by the battle (BattleSimulation.Plans). SubmitCommand appends to a unit's
    /// queue; once the unit is ready, the next one starts (ProcessReadyUnits). An order that turns out invalid as it comes up
    /// drops the rest, and the unit is asked for orders at once (DecisionRequest.Failed names it). The player may stop a
    /// squad unit's plan (Stop): what is queued goes, and a walk or a Focus under way ends at once.
    /// </summary>
    public sealed class PlanSystem
    {
        private readonly BattleSimulation sim;
        private readonly Dictionary<string, Queue<UnitCommand>> queues = new Dictionary<string, Queue<UnitCommand>>();

        internal PlanSystem(BattleSimulation sim) { this.sim = sim; }

        // ------------------------------------------------------------------ the queues

        /// <summary>Append 'cmd' to its unit's queue (BattleSimulation.SubmitCommand, which journals it).</summary>
        internal void Enqueue(UnitCommand cmd)
        {
            Queue<UnitCommand> q;
            if (!queues.TryGetValue(cmd.UnitId, out q)) queues[cmd.UnitId] = q = new Queue<UnitCommand>();
            q.Enqueue(cmd);
        }

        /// <summary>The unit's next order, taken off its queue; null when nothing is waiting.</summary>
        internal UnitCommand Next(Unit u)
        {
            Queue<UnitCommand> q;
            return u != null && queues.TryGetValue(u.Id, out q) && q.Count > 0 ? q.Dequeue() : null;
        }

        /// <summary>The unit's next order, left on its queue; null when nothing is waiting.</summary>
        internal UnitCommand Peek(Unit u)
        {
            Queue<UnitCommand> q;
            return u != null && queues.TryGetValue(u.Id, out q) && q.Count > 0 ? q.Peek() : null;
        }

        /// <summary>Put 'cmd' at the front of its unit's queue: the next thing it does once ready (an automatic follow-up).</summary>
        internal void PushFront(UnitCommand cmd)
        {
            Queue<UnitCommand> q;
            var rest = queues.TryGetValue(cmd.UnitId, out q) ? q.ToArray() : new UnitCommand[0];
            q = new Queue<UnitCommand>();
            q.Enqueue(cmd);
            foreach (var c in rest) q.Enqueue(c);
            queues[cmd.UnitId] = q;
        }

        /// <summary>Every order the unit has waiting is dropped (a stun, a stale plan, madness, a forced action...).</summary>
        internal void Drop(string unitId) { if (unitId != null) queues.Remove(unitId); }
        internal void Drop(Unit u) { if (u != null) queues.Remove(u.Id); }

        /// <summary>How many orders the unit has waiting.</summary>
        public int Count(string unitId)
        {
            Queue<UnitCommand> q;
            return unitId != null && queues.TryGetValue(unitId, out q) ? q.Count : 0;
        }

        /// <summary>The abilities in the unit's queue, not counting walks and moves like a dash (a plan's length: Commitment).</summary>
        public int Abilities(Unit u)
        {
            Queue<UnitCommand> q;
            if (u == null || !queues.TryGetValue(u.Id, out q)) return 0;
            int n = 0;
            foreach (var c in q) if (IsAbility(c)) n++;
            return n;
        }

        /// <summary>Is 'c' an ability (not a walk, a wait, or a move like a dash)?</summary>
        public static bool IsAbility(UnitCommand c)
        {
            return c != null && c.Type == CommandType.Action && c.Action != null && !ActionBehaviors.Get(c.Action.BehaviorId).CountsAsMove;
        }

        /// <summary>The orders the unit has waiting, in order (read only: for the order panel to show).</summary>
        public IEnumerable<UnitCommand> Queued(string unitId)
        {
            Queue<UnitCommand> q;
            if (unitId != null && queues.TryGetValue(unitId, out q)) foreach (var c in q) yield return c;
        }

        // ------------------------------------------------------------------ the player stopping a plan

        /// <summary>
        /// Can the player stop 'unitId' now? A squad unit with orders queued (they go; the action under way still plays out),
        /// or one walking or holding a Focus that can be cut short (BattleSimulation.CanCancelMove, CanStopWait). Only while the
        /// battle is held on a friendly unit's turn.
        /// </summary>
        public bool CanStop(string unitId, out string reason)
        {
            reason = null;
            var u = sim.GetUnit(unitId);
            if (u == null || !u.IsAlive || !u.PlayerOrdered) { reason = "invalid unit"; return false; }
            if (Count(unitId) > 0)
            {
                if (!sim.PlayerTurnOpen) { reason = "only on a friendly unit's turn"; return false; }
                return true;
            }
            return sim.CanCancelMove(unitId, out reason) || sim.CanStopWait(unitId, out reason);
        }

        /// <summary>
        /// Stop 'unitId' (CanStop): its queued orders are dropped, so it asks for orders once the action under way ends; a walk
        /// is cut short where it is and a Focus ends, at once (a Focus of a plan too, held or not). False if it can't be stopped.
        /// </summary>
        public bool Stop(string unitId)
        {
            sim.Recording(BattleCall.Unit(BattleCallKind.StopPlan, unitId));
            try
            {
                string why;
                if (!CanStop(unitId, out why)) return false;
                var u = sim.GetUnit(unitId);
                bool planned = Count(unitId) > 0;
                Drop(u);
                if (sim.CanCancelMove(unitId, out why)) sim.CancelMove(unitId, false);
                else if (u.Phase == UnitPhase.Recovery && u.Waiting && (u.StoppableWait || planned)) sim.StopFocusNow(u);
                return true;
            }
            finally { sim.EndRecording(); }
        }
    }
}
