using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>What the order panel is doing: choosing an action, aiming one, picking a move, a dodge, a destination...
    /// Mesmer: strike again or stop a Mesmerize counter. Grapple: holding someone with Subjugate (keep headbutting, throw, or
    /// move carrying them). PickDestination: the point an ability with a DestinationRange sends its target to, after the unit.</summary>
    public enum OrderMode { ChooseAction, PickTarget, PickMove, PickDash, Mesmer, Grapple, PickDestination }

    /// <summary>What a click in the world hit, as the view's raycast found it (PlayerOrdersUI.PickWorld).</summary>
    public struct WorldPick
    {
        public Unit Unit;            // the unit clicked (null: ground)
        public Vector3 Point;        // the raw hit point
        public Vector3 Floor;        // the floor at the hit (a move's, a dash's point)
        public Vector3 Aim;          // where a point-aimed ability would aim (an enemy's feet, a line's snap)
        public Vector3 Destination;  // the walkable point for an ability's destination
    }

    /// <summary>
    /// The player's orders as state and rules, with no input or drawing: the decisions waiting (one unit at a time), the plan
    /// being built for the current one, the mode it is in and what is being aimed. The view (PlayerOrdersUI) reads the keys,
    /// the cursor and the world, and calls in here; it draws from here. Orders go to the battle through sim.SubmitCommand.
    ///
    /// Planning Mode (TogglePlanning): orders queue up behind each other instead of going at once, each given from where the
    /// ones before it leave the unit (the ghost: Preview, the plan played out in a fork). Leaving it, or Confirm, sends the
    /// plan; each order of it is checked again as the unit comes to it, and one that can no longer be carried out drops the
    /// rest and frees the unit at once.
    ///
    /// Cycle (Tab) goes through every squad unit, whatever it is doing: one asked for orders becomes the one giving them (a
    /// plan half made for the last is kept for when it comes back); any other is looked at (Viewing), and one with a plan
    /// under way, or walking or focusing, can be stopped from there (StopViewed: PlanSystem.Stop).
    /// </summary>
    public class OrderInputState
    {
        /// <summary>One order in the plan being built, plus where it leaves the unit (for planning the next one).</summary>
        public class PlannedOrder
        {
            public UnitCommand Command;
            public string Label;
            public Vector3 EndPosition;
            public List<Vector3> Path;   // moves only
            public TranscendedRoute Transcended;   // Transcended Moves only
        }

        public BattleSimulation Sim { get; private set; }
        /// <summary>The decisions still to give, the current one first.</summary>
        public readonly List<DecisionRequest> Pending = new List<DecisionRequest>();
        /// <summary>The current unit's orders so far (Planning Mode), sent together.</summary>
        public readonly List<PlannedOrder> Plan = new List<PlannedOrder>();
        public OrderMode Mode;
        /// <summary>The ability being aimed (PickTarget, PickDestination), and whether Transcended.</summary>
        public ActionDefinition Selected;
        public bool SelectedTranscend;
        /// <summary>The walk being picked is Transcended (held Move: Transcend Move, Void Move).</summary>
        public bool MoveTranscend;
        /// <summary>PickDestination: the unit picked first; for an ability used on two units (Supersede), the next click picks
        /// the other unit (PickingSecond), not a point.</summary>
        public Unit DestinationFor;
        public bool PickingSecond;
        /// <summary>PickTarget for a charging ability's release: Space keeps charging, no going back.</summary>
        public bool Releasing;
        /// <summary>PickTarget for a channel's next target (Soulseeker: DecisionKind.Redirect); Stop or Esc ends it.</summary>
        public bool Redirecting;
        /// <summary>The notice shown under the panel (why an order can't be given...); null for none.</summary>
        public string Message;
        /// <summary>An order given earlier couldn't go ahead: why, to be told once.</summary>
        public event System.Action<string> OrderFailed;
        private DecisionRequest toldOf;
        /// <summary>A rotatable placement's turn (Obstruction's wall), in degrees; NaN: not turned (across the line to the cursor).</summary>
        public float PlaceYaw = float.NaN;

        /// <summary>Planning Mode: orders queue up in the Plan (a ghost acting them out) until it is sent. Off: each order goes at once.</summary>
        public bool Planning { get; private set; }
        /// <summary>The plan so far played out in a fork (BattleSimulation.PredictPlan): what the ghost shows, and where the next
        /// order is given from. Null with no plan.</summary>
        public PlanPreview Preview { get; private set; }
        /// <summary>A unit came up for orders (the view centres the camera on it).</summary>
        public event System.Action Began;
        /// <summary>An ability was picked Transcended (the view flashes).</summary>
        public event System.Action Transcended;
        /// <summary>
        /// An order given for the player as a unit comes up for one (a tutorial waiting out the squad's turns until the moment
        /// its lesson is about): it is sent at once and the unit's turn skipped. Null, or null back: the player gives it.
        /// Its string is why the unit's last order was refused (DecisionRequest.Reason; null: it wasn't). Never asked for a
        /// dodge's dash.
        /// </summary>
        public System.Func<Unit, string, UnitCommand> AutoOrder;

        private System.Action onComplete;

        /// <summary>Is someone giving orders?</summary>
        public bool Active { get { return onComplete != null && Pending.Count > 0; } }
        /// <summary>The unit giving orders now (null when nobody is).</summary>
        public Unit Current { get { return Active ? Sim.GetUnit(Pending[0].UnitId) : null; } }

        /// <summary>A squad unit looked at with Cycle (Tab) in place of the one giving orders (any not asked for orders now):
        /// one with a plan under way, walking or focusing can be stopped from here (StopViewed). Null: none, the panel is Current's.</summary>
        public string Viewing { get; private set; }
        public Unit ViewingUnit { get { return Active && Viewing != null ? Sim.GetUnit(Viewing) : null; } }

        /// <summary>Cycle (Tab) moved the view to this unit, or back: the camera goes to it.</summary>
        public event System.Action<Unit> Looked;

        // ------------------------------------------------------------------ flow

        /// <summary>Plans half made for units asked for orders that Tab moved away from, by unit, kept until they come back.</summary>
        private class Stash { public List<PlannedOrder> Plan; public bool Planning; }
        private readonly Dictionary<string, Stash> stashed = new Dictionary<string, Stash>();

        public void Request(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests, System.Action onComplete)
        {
            Sim = sim;
            this.onComplete = onComplete;
            stashed.Clear();
            Pending.Clear();
            // Dashes are reactions to an attack that just happened: answer those first.
            Pending.AddRange(requests.OrderBy(r => r.Kind == DecisionKind.DodgeDash ? 0 : 1));
            BeginCurrent();
        }

        public void Cancel()
        {
            Viewing = null;
            Pending.Clear();
            Plan.Clear();
            Preview = null;
            Planning = false;
            stashed.Clear();
            onComplete = null;
        }

        private void BeginCurrent()
        {
            Viewing = null;
            Plan.Clear();
            Preview = null;
            Planning = false;
            while (Pending.Count > 0)
            {
                var u = Sim.GetUnit(Pending[0].UnitId);
                if (u != null && u.IsAlive && !TookAutoOrder(u, Pending[0])) break;
                Pending.RemoveAt(0);
            }
            if (Pending.Count == 0) { Finish(); return; }

            var current = Sim.GetUnit(Pending[0].UnitId);
            Releasing = Pending[0].Kind == DecisionKind.Charge && current.ActiveAction != null;
            Redirecting = Pending[0].Kind == DecisionKind.Redirect && current.Channel != null;
            Mode = Pending[0].Kind == DecisionKind.DodgeDash ? OrderMode.PickDash : Releasing || Redirecting ? OrderMode.PickTarget : current.Grapple != null ? OrderMode.Grapple
                 : current.MesmerStrikesLeft > 0 ? OrderMode.Mesmer : OrderMode.ChooseAction;
            DestinationFor = null; PickingSecond = false;
            UnstashPlan(current.Id);
            Selected = Releasing ? current.ActiveAction.Definition : Redirecting ? current.Channel.Action.Definition : null;
            SelectedTranscend = false; MoveTranscend = false;
            var failed = Pending[0].Failed;
            Message = null;
            string failure = Pending[0].Reason == null || Pending[0] == toldOf ? null
                    : failed != null ? GameText.Format("orders.notice.queued_failed", "Queued {0} couldn't go ahead ({1}): the rest of the plan was dropped.", OrderName(failed), ReasonText.Titled(Pending[0].Reason))
                    : GameText.Format("orders.notice.order_failed", "Last order failed: {0}", ReasonText.Titled(Pending[0].Reason));
            toldOf = Pending[0];
            if (failure != null && OrderFailed != null) OrderFailed(failure);
            if (Began != null) Began();
        }

        /// <summary>
        /// Can AutoOrder give every unit in 'requests' its order (each an Action decision)? Then they are sent now and true;
        /// otherwise nothing is sent (the player is asked as usual, AutoOrder still taking whom it can).
        /// </summary>
        public bool TryAnswerAll(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests)
        {
            if (AutoOrder == null || sim == null || requests == null || requests.Count == 0) return false;
            var orders = new List<UnitCommand>();
            foreach (var r in requests)
            {
                var u = sim.GetUnit(r.UnitId);
                if (u == null || !u.IsAlive) continue;
                if (r.Kind != DecisionKind.Action) return false;
                var cmd = AutoOrder(u, r.Reason);
                if (cmd == null) return false;
                orders.Add(cmd);
            }
            foreach (var cmd in orders) sim.SubmitCommand(cmd);
            return true;
        }

        /// <summary>Did AutoOrder give 'u' its order (sent now)?</summary>
        private bool TookAutoOrder(Unit u, DecisionRequest request)
        {
            if (AutoOrder == null || request.Kind != DecisionKind.Action) return false;
            var cmd = AutoOrder(u, request.Reason);
            if (cmd == null) return false;
            Sim.SubmitCommand(cmd);
            return true;
        }

        /// <summary>Ask again for the unit giving orders now (AutoOrder may take it now: a tutorial step just started).</summary>
        public void Reconsider()
        {
            if (Active) BeginCurrent();
        }

        // ------------------------------------------------------------------ Cycle (Tab): the units that can act or are on their way

        /// <summary>
        /// The next squad unit in turn, in the battle's own order, whatever it is doing (and any other unit asked for orders).
        /// One asked for orders becomes the one giving them (the plan half made for the last is kept for when it comes back);
        /// the one giving orders is gone back to; any other is looked at (Viewing). While a dodge is being picked, the others
        /// are only looked at. Returns who, or null.
        /// </summary>
        public Unit CycleNext()
        {
            if (!Active) return null;
            var ids = new List<string>();
            foreach (var u in Sim.State.Units)
            {
                if (u == null || !u.IsAlive) continue;
                if (u.PlayerOrdered || Pending.Exists(r => r.UnitId == u.Id)) ids.Add(u.Id);
            }
            if (ids.Count < 2) return null;
            string at = Viewing ?? Pending[0].UnitId;
            string next = ids[(ids.IndexOf(at) + 1) % ids.Count];
            int pending = Pending.FindIndex(r => r.UnitId == next);
            bool dodging = Pending[0].Kind == DecisionKind.DodgeDash;   // a dodge is answered first: nobody else takes its place
            if (pending == 0) { Viewing = null; Message = null; }   // back to the one giving orders, its plan as it was
            else if (pending > 0 && !dodging)
            {
                StashPlan();
                var request = Pending[pending];
                Pending.RemoveAt(pending);
                Pending.Insert(0, request);
                BeginCurrent();
            }
            else
            {
                Viewing = next;
                Mode = OrderMode.ChooseAction; Selected = null; SelectedTranscend = false; DestinationFor = null; PickingSecond = false;
                Message = null;
            }
            var unit = Sim.GetUnit(next);
            if (Looked != null) Looked(unit);
            return unit;
        }

        /// <summary>The plan being made for the one giving orders, put aside for when it comes back (Tab to another).</summary>
        private void StashPlan()
        {
            if (Current == null || (Plan.Count == 0 && !Planning)) return;
            stashed[Current.Id] = new Stash { Plan = new List<PlannedOrder>(Plan), Planning = Planning };
        }

        /// <summary>The plan put aside for 'unitId', back in hand (and its ghost played again). False: none.</summary>
        private bool UnstashPlan(string unitId)
        {
            Stash s;
            if (unitId == null || !stashed.TryGetValue(unitId, out s)) return false;
            stashed.Remove(unitId);
            Plan.AddRange(s.Plan);
            Planning = s.Planning;
            RefreshPreview();
            return true;
        }

        /// <summary>Can the unit looked at (Tab) be stopped now: a plan under way, a walk or a Focus (PlanSystem.CanStop)?</summary>
        public bool CanStopViewed()
        {
            var u = ViewingUnit;
            string why;
            return u != null && Sim.Plans.CanStop(u.Id, out why);
        }

        /// <summary>Stop the unit looked at (PlanSystem.Stop): its queued orders go, and a walk or Focus ends now; then back to
        /// the one giving orders. It asks for orders of its own once what it is doing is over.</summary>
        public void StopViewed()
        {
            var u = ViewingUnit;
            Viewing = null;
            if (u != null)
            {
                var busy = u.ActiveAction != null ? u.ActiveAction.Definition : null;
                if (Sim.Plans.Stop(u.Id))
                    Message = u.Phase == UnitPhase.Ready ? GameText.Format("orders.notice.stopped_other", "{0} stopped; it will ask for orders next.", u.DisplayName)
                            : GameText.Format("orders.notice.plan_stopped", "{0}'s plan cancelled; it will ask for orders once {1} is over.", u.DisplayName,
                                              busy != null ? busy.DisplayName : GameText.Get("orders.notice.current_action", "what it is doing"));
            }
            if (Looked != null) Looked(Current);
        }

        /// <summary>The current unit is done: its order starts now, then on to the next one (or finish).</summary>
        public void Next()
        {
            if (Pending.Count > 0) Pending.RemoveAt(0);
            if (Pending.Count > 0) StartGiven();
            BeginCurrent();
        }

        /// <summary>
        /// The orders given so far start at this instant (RunUntilDecision(0) never moves time on) while others are still being
        /// asked for, so their windups, walks and dodges show at once instead of once everyone has answered. The rest keep their
        /// turn; a unit whose order was refused, or that came up just now, is asked in turn after them, but a dodge first.
        /// </summary>
        private void StartGiven()
        {
            var seg = Sim.RunUntilDecision(0f);
            var open = seg.End == SegmentEnd.DecisionNeeded && seg.Decisions != null ? seg.Decisions : new List<DecisionRequest>();
            var asked = new List<DecisionRequest>();
            foreach (var p in Pending)
            {
                var still = open.Find(d => d.UnitId == p.UnitId && d.Kind == p.Kind);
                if (still == null) continue;
                asked.Add(p);   // as first asked: it may carry why its last order failed
                open.Remove(still);
            }
            asked.AddRange(open);
            Pending.Clear();
            Pending.AddRange(asked.OrderBy(r => r.Kind == DecisionKind.DodgeDash ? 0 : 1));
        }

        /// <summary>Every decision given: hand the battle back.</summary>
        public void Finish()
        {
            var cb = onComplete;
            onComplete = null;
            if (cb != null) cb();
        }

        /// <summary>Drop the last planned order. False if there is none.</summary>
        public bool Undo()
        {
            if (Plan.Count == 0) return false;
            Plan.RemoveAt(Plan.Count - 1);
            Message = null;
            RefreshPreview();
            return true;
        }

        /// <summary>Drop every planned order (Planning Mode stays on).</summary>
        public void ClearPlan()
        {
            Plan.Clear();
            Preview = null;
            Message = null;
        }

        // ------------------------------------------------------------------ Planning Mode

        /// <summary>Planning Mode on, or off: turning it off sends the plan (if there is one).</summary>
        public void TogglePlanning()
        {
            if (Planning)
            {
                if (Plan.Count > 0) ConfirmPlan();
                else { Planning = false; Message = null; }
                return;
            }
            string why = CantPlan();
            if (why != null) { Message = why; return; }
            Planning = true;
            Message = null;
        }

        /// <summary>Why Planning Mode can't start now (null: it can): only for a unit's own order, not a dodge, a charge's
        /// release, a channel's next target, a hold or a counter, nor while another unit is looked at.</summary>
        public string CantPlan()
        {
            var u = Current;
            if (u == null || Viewing != null) return GameText.Get("orders.notice.cant_plan_viewing", "Can't plan for a unit on its way.");
            if (Pending[0].Kind != DecisionKind.Action || Releasing || Redirecting || u.Grapple != null || u.MesmerStrikesLeft > 0)
                return GameText.Get("orders.notice.cant_plan", "Can't plan now: give this order first.");
            return null;
        }

        /// <summary>Leave Planning Mode without sending: the plan is dropped.</summary>
        public void LeavePlanning()
        {
            Planning = false;
            bool had = Plan.Count > 0;
            ClearPlan();
            if (had) Message = GameText.Get("orders.notice.plan_cleared", "Plan cleared.");
        }

        /// <summary>Does 'cmd' end a plan (sent with it at once)? A charge (released later, by its own decision), a redirectable
        /// channel (its next target is picked while it runs), or anything while holding someone: nothing can queue behind them.</summary>
        public bool EndsPlan(UnitCommand cmd)
        {
            if (Current != null && Current.Grapple != null) return true;
            var def = cmd != null ? cmd.Action : null;
            return def != null && (def.IsCharge || ActionBehaviors.Get(def.BehaviorId) is IRedirectable);
        }

        /// <summary>The plan as it is sent: back-to-back moves as one walk through their points (UnitCommand.MoveVia). Each
        /// Transcended Move is an order of its own.</summary>
        public List<UnitCommand> PlanCommands()
        {
            var cmds = new List<UnitCommand>();
            var points = new List<Vector3>();
            for (int i = 0; i < Plan.Count; i++)
            {
                var cmd = Plan[i].Command;
                if (Walks(cmd) && i + 1 < Plan.Count && Walks(Plan[i + 1].Command)) { points.Add(cmd.TargetPos); continue; }
                var c = Walks(cmd) && points.Count > 0 ? UnitCommand.MoveVia(cmd.UnitId, points, cmd.TargetPos) : cmd.Clone();
                points.Clear();
                cmds.Add(c);
            }
            return cmds;
        }

        private static bool Walks(UnitCommand cmd) { return cmd.Type == CommandType.Move && !cmd.Transcend; }

        /// <summary>Play the plan out again in a fork (the ghost, and where the next order goes from). An order it would fail as
        /// things stand is warned of; it stays in the plan (it is checked again when the unit comes to it).</summary>
        private void RefreshPreview()
        {
            Preview = Plan.Count > 0 && Sim != null ? Sim.PredictPlan(PlanCommands(), Pending) : null;
            if (Preview != null && Preview.Failed != null)
                Message = GameText.Format("orders.notice.plan_would_fail", "As things stand, {0} would fail there: {1}.", OrderName(Preview.Failed), Preview.FailedReason);
        }

        /// <summary>An order's name in a notice: its ability's, or what it is (a walk).</summary>
        public static string OrderName(UnitCommand c)
        {
            if (c == null) return "";
            if (c.Action != null) return c.Action.DisplayName;
            return c.Type == CommandType.Move ? GameText.Get("orders.plan.move", "Move") : c.Type.ToString();
        }

        /// <summary>The facing a rotatable placement from 'from' at 'at' gets: as turned, else across the line.</summary>
        public float PlaceFacing(Vector3 from, Vector3 at) { return float.IsNaN(PlaceYaw) ? WallBehavior.DefaultFacing(from, at) : PlaceYaw; }

        // ------------------------------------------------------------------ orders

        /// <summary>A quick press of an ability: a highlighted follow-up's own key repeats it on the same target; otherwise
        /// pick a target as usual (switching abilities mid-targeting is fine).</summary>
        public void PressAbility(Unit unit, ActionDefinition def)
        {
            if (def == Followup(unit) && (Mode == OrderMode.ChooseAction || Mode == OrderMode.PickTarget)) { CastFollowup(unit, def); return; }
            Mode = OrderMode.ChooseAction;
            ChooseAction(unit, def);
        }

        /// <summary>The abilities on the number keys, in order: the basic attack always first (key 1), then the rest as the unit has them. Dash has its own key.
        /// Chain follow-ups (another of its abilities' FollowUps: Fate Encumbers Its Prey, Witness To The End) have no slot of
        /// their own: while one is open it takes its opener's slot (and key), and the slot is framed as a follow-up.
        public static List<ActionDefinition> Slots(Unit unit)
        {
            // A status that swaps in its own ability set (Peer Across The Cosmos's PEERING): its abilities are the whole bar
            // while it lasts, each in a slot of its own (Focus stays, as its own button).
            var set = AbilitySetStatus(unit);
            if (set != null) return unit.Actions.Where(a => a != null && !IsMove(a) && !a.InnatePassive && InAbilitySet(a, set)).ToList();
            // Always-on abilities (a Makina's passives) are no buttons: they show when the unit is hovered (BattleHUD).
            var owners = unit.Actions.Where(a => !IsMove(a) && !a.InnatePassive && !IsChainStage(unit, a)).ToList();
            // The basic attack's slot goes first, found by the ability that owns the slot: while one of its stages is open
            // (Scepter of Neglect, of Insanity) the slot shows that stage, which has an id of its own.
            int basic = owners.FindIndex(a => a.Id == unit.BasicAttackId);
            if (basic > 0) { var b = owners[basic]; owners.RemoveAt(basic); owners.Insert(0, b); }
            return owners.Select(a => OpenStage(unit, a, 0)).ToList();
        }
        /// <summary>The status replacing the unit's abilities with a set of its own (StatusFlags.OwnAbilitiesOnly: PEERING), or null.</summary>
        public static StatusEffect AbilitySetStatus(Unit unit)
        {
            return unit.Statuses.FirstOrDefault(s => s != null && s.Has(StatusFlags.OwnAbilitiesOnly));
        }

        /// <summary>Is 'a' one of the set 'set' swaps in: an ability that needs that status.</summary>
        public static bool InAbilitySet(ActionDefinition a, StatusEffect set)
        {
            return System.Array.IndexOf(a.RequiredStatuses(), set.Id) >= 0;
        }

        /// <summary>Is 'a' a stage another of the unit's abilities opens: its follow-up (ActionDefinition.FollowUps), or a linked
        /// ability usable only that way (LinkedAbilities, RequiresLink)? It shows in its opener's slot, not one of its own.</summary>
        public static bool IsChainStage(Unit unit, ActionDefinition a)
        {
            return unit.Actions.Exists(o => o != null && o != a && ((o.FollowUps != null && o.FollowUps.Contains(a))
                                                                    || (a.RequiresLink && o.LinkedAbilities != null && o.LinkedAbilities.Contains(a))));
        }

        /// <summary>The stages 'a' opens: its follow-ups, and the linked abilities that are usable only through it.</summary>
        public static IEnumerable<ActionDefinition> StagesOf(ActionDefinition a)
        {
            if (a.FollowUps != null) foreach (var f in a.FollowUps) if (f != null) yield return f;
            if (a.LinkedAbilities != null) foreach (var f in a.LinkedAbilities) if (f != null && f != a && f.RequiresLink) yield return f;
        }

        /// <summary>What 'a's slot shows: the furthest stage of its follow-up chain that is open now, else 'a' itself.</summary>
        public static ActionDefinition OpenStage(Unit unit, ActionDefinition a, int depth)
        {
            if (depth > 8) return a;
            foreach (var f in StagesOf(a))
            {
                if (!unit.Actions.Contains(f)) continue;
                var deeper = OpenStage(unit, f, depth + 1);
                if (deeper != f) return deeper;   // a later stage is open
                var req = f.RequiredStatuses();
                if (req.Length > 0 && System.Array.Exists(req, unit.HasStatus)) return f;
                if (f.RequiresLink && unit.LinkedOpen.Contains(f.Id)) return f;   // a linked stage, open now
            }
            return a;
        }

        /// <summary>Is 'a' a way of getting about (Dash): aimed at open ground, with a key of its own?</summary>
        public static bool IsMove(ActionDefinition a) { return ActionBehaviors.Get(a.BehaviorId).CountsAsMove; }

        /// <summary>The notice for why 'unit' can't be told to Move now: it is flying on a Transcended Move, or immobilized. Null: it can.</summary>
        public string CantMove(Unit unit)
        {
            if (unit.TranscendedFlight != null) return GameText.Get("orders.notice.flying", "Can't move while flying");
            return Plan.Count == 0 && unit.IsRooted ? GameText.Get("orders.notice.immobilized", "Can't move: immobilized") : null;
        }

        /// <summary>Start picking where to walk to or, 'transcend', where a Transcended Move goes (not if it can't be used: OrderFailed says why).</summary>
        public void ChooseMove(Unit unit, bool transcend = false)
        {
            Message = null;
            string why;
            if (transcend && Plan.Count == 0 && !Sim.TranscendedMoves.CanUse(unit, out why))
            {
                TranscendFailed(GameText.Get("orders.plan.move", "Move"), why);
                return;
            }
            if (transcend && Transcended != null) Transcended();
            Mode = OrderMode.PickMove;
            Selected = null;
            MoveTranscend = transcend;
        }

        public static ActionDefinition DashOf(Unit unit) { return unit.Actions.FirstOrDefault(a => a.BehaviorId == "dash"); }

        /// <summary>The unit's guard: what stands in its Block slot (Block, or a class's own: the Duelist's Unsigned Rebuttal). The Block key uses it.</summary>
        public static ActionDefinition GuardOf(Unit unit)
        {
            return unit.Actions.FirstOrDefault(a => a != null && a.Id != unit.BasicAttackId && ActionBehaviors.Get(a.BehaviorId).TakesBlockSlot);
        }

        /// <summary>Can the unit giving orders Transcend 'def' (its own Transcend, or an Etching's), and for how much?</summary>
        public bool CanTranscendNow(ActionDefinition def) { var u = Current; return u != null ? u.CanTranscend(def) : def.CanTranscend; }
        public float TranscendStrainNow(ActionDefinition def) { var u = Current; return u != null ? u.TranscendStrainOf(def) : def.TranscendStrain; }

        private void TranscendFailed(string what, string why)
        {
            if (OrderFailed != null) OrderFailed(GameText.Format("orders.notice.cant_transcend", "Can't Transcend {0}: {1}", what, ReasonText.Titled(why)));
        }

        public void Transcend(Unit unit, ActionDefinition def)
        {
            string why;
            if (Plan.Count == 0 && !Sim.CanAfford(unit, def, out why, null, true)) { TranscendFailed(def.DisplayName, why); return; }
            if (Transcended != null) Transcended();
            Mode = OrderMode.ChooseAction;
            ChooseAction(unit, def, true);
        }

        /// <summary>
        /// The follow-up Space would re-cast: the unit's last ability, if it is flagged IsFollowup and could be ordered again
        /// right now (affordable, and its last target still valid). Null otherwise. Its button is highlighted meanwhile.
        /// </summary>
        public ActionDefinition Followup(Unit unit)
        {
            if (Plan.Count > 0) return null;
            bool usable; string why;
            var recast = Sim.RecastOrder(unit);   // Incessant: the ability just used, again on the same target
            if (recast != null) { ActionDetail(unit, recast.Action, out usable, out why); if (usable) return recast.Action; }
            var def = string.IsNullOrEmpty(unit.LastActionId) ? null : unit.Actions.FirstOrDefault(a => a.Id == unit.LastActionId && a.IsFollowup);
            if (def != null) { ActionDetail(unit, def, out usable, out why); if (!usable) def = null; }
            if (def == null)
            {
                // Nothing to re-cast: a follow-up that is open by itself (Baneful Domain, its zone up).
                foreach (var a in unit.Actions)
                {
                    if (a == null || !FollowupOpen(unit, a)) continue;
                    ActionDetail(unit, a, out usable, out why);
                    if (usable) return a;
                }
                return null;
            }
            if (TargetsUnit(def) && !ActionBehaviors.Get(def.BehaviorId).FollowupRetargets(def))
            {
                var t = Sim.GetUnit(unit.LastActionTargetId);
                if (t == null || !t.IsAlive || !Sim.IsTargetableBy(t, unit) || !Sim.HasSightOf(unit, def, t)) return null;
            }
            // A chain's window has run out: the ability is fresh again (aimed anew), not a follow-up.
            if (!ActionBehaviors.Get(def.BehaviorId).FollowupStillOpen(Sim, unit, def, unit.LastActionTargetId)) return null;
            return def;
        }

        /// <summary>Is this point-aimed ability's follow-up open right now (ActionBehavior.FollowupOpen): no aiming needed?</summary>
        public bool FollowupOpen(Unit unit, ActionDefinition def)
        {
            return def != null && def.Targeting == TargetType.Position && ActionBehaviors.Get(def.BehaviorId).FollowupOpen(Sim, unit, def);
        }

        /// <summary>Aimed at a unit (an enemy, an ally, or either), rather than a point or the user.</summary>
        public static bool TargetsUnit(ActionDefinition def)
        {
            return def.Targeting == TargetType.Enemy || def.Targeting == TargetType.Ally || def.Targeting == TargetType.AnyUnit;
        }

        public void CastFollowup(Unit unit, ActionDefinition def)
        {
            Mode = OrderMode.ChooseAction;
            Selected = null;
            var recast = Sim.RecastOrder(unit);
            if (recast != null && recast.Action == def) { AddOrder(recast, GameText.Format("orders.plan.recast", "{0} (recast)", def.DisplayName), PlannedPosition(unit)); return; }   // Incessant: no aiming
            if (FollowupOpen(unit, def) || ActionBehaviors.Get(def.BehaviorId).FollowupRetargets(def)) ChooseAction(unit, def);   // a fresh target each time (Scepter)
            else if (TargetsUnit(def) && !ActionBehaviors.Get(def.BehaviorId).PicksDestination(Sim, PlannedUnit(unit), def) && !ActionBehaviors.Get(def.BehaviorId).PicksSecondUnit(def))
                TryAddAction(unit, def, Sim.GetUnit(unit.LastActionTargetId));
            else if (def.Targeting == TargetType.Position) AddOrder(UnitCommand.UseActionAt(unit.Id, def, unit.LastActionPos), GameText.Format("orders.plan.point", "{0} (point)", def.DisplayName), PlannedPosition(unit));
            else ChooseAction(unit, def);
        }

        public void Back()
        {
            if (Viewing != null) { Viewing = null; Message = null; if (Looked != null) Looked(Current); return; }   // from a unit looked at with Tab
            if (Planning && Mode == OrderMode.ChooseAction) { LeavePlanning(); return; }   // out of Planning Mode, the plan dropped
            if (Redirecting) { StopRedirect(); return; }
            if (Releasing && Mode == OrderMode.PickMove) { Mode = OrderMode.PickTarget; Message = null; return; }   // back to releasing it
            if (Releasing || Mode == OrderMode.Mesmer || Mode == OrderMode.Grapple) return;   // charges can't be cancelled; a counter or a hold has its own buttons
            if (Mode == OrderMode.PickMove && Current != null && Current.Grapple != null) { Mode = OrderMode.Grapple; Message = null; return; }
            if (Mode == OrderMode.PickDestination) { Mode = OrderMode.PickTarget; DestinationFor = null; PickingSecond = false; Message = null; return; }
            if (Mode == OrderMode.PickTarget || Mode == OrderMode.PickMove) { Mode = OrderMode.ChooseAction; Selected = null; SelectedTranscend = false; MoveTranscend = false; Message = null; }
        }

        /// <summary>
        /// Adds an order to the plan. Out of Planning Mode it goes at once. In it, the order queues behind the others and the
        /// ghost plays the longer plan out (after a move, the next click is another stop on the walk); an order nothing can
        /// queue behind (EndsPlan) sends the plan with it.
        /// </summary>
        public void AddOrder(UnitCommand cmd, string label, Vector3 endPosition, List<Vector3> path = null, TranscendedRoute transcended = null)
        {
            if (cmd.Transcend) label = GameText.Format("orders.plan.transcended", "Transcended {0}", label);
            Plan.Add(new PlannedOrder { Command = cmd, Label = label, EndPosition = endPosition, Path = path, Transcended = transcended });
            Selected = null;
            SelectedTranscend = false;
            Message = null;
            if (Planning && !EndsPlan(cmd))
            {
                bool walk = cmd.Type == CommandType.Move;
                Mode = walk ? OrderMode.PickMove : OrderMode.ChooseAction;
                MoveTranscend = false;   // each Transcended Move is asked for
                RefreshPreview();
                return;
            }
            Mode = OrderMode.ChooseAction;
            MoveTranscend = false;
            ConfirmPlan();
        }

        /// <summary>Send the plan (PlanCommands) and leave Planning Mode; on to the next unit.</summary>
        public void ConfirmPlan()
        {
            foreach (var c in PlanCommands()) Sim.SubmitCommand(c);
            Plan.Clear();
            Preview = null;
            Planning = false;
            Next();
        }

        /// <summary>Where the plan so far leaves the unit: the ghost's end (Preview), else the last order's own guess.</summary>
        public Vector3 PlannedPosition(Unit unit)
        {
            if (Plan.Count == 0) return unit.Position;
            if (Preview != null && Preview.Finished && Preview.Failed == null && Preview.Ghost != null) return Preview.Ghost.Position;
            return Plan[Plan.Count - 1].EndPosition;
        }

        /// <summary>The unit as it will stand once the current plan has played out (position only), for range/LOS checks.</summary>
        public Unit PlannedUnit(Unit unit)
        {
            if (Plan.Count == 0) return unit;
            var u = unit.Snapshot();   // same Id, so visibility still ignores the real unit's own body
            u.Position = PlannedPosition(unit);
            u.Statuses = unit.Statuses;
            u.CooldownReadyAt = unit.CooldownReadyAt;
            Sim.Schemas.CopyTo(u, Preview != null && Preview.Finished && Preview.Ghost != null ? Preview.Ghost : unit);   // those the plan gains and uses up
            return u;
        }

        /// <summary>CanUse for the aimed ability, Transcended if that is how it is being aimed.</summary>
        public bool CanTarget(Unit planned, ActionDefinition def, Unit target, out string reason)
        {
            reason = null;
            if (target == null || !target.IsAlive) { reason = "no target"; return false; }
            if (def.Targeting == TargetType.Enemy && target.Team == planned.Team) { reason = "not an enemy"; return false; }
            if (def.Targeting == TargetType.Ally && !BattleSimulation.AllyTargetable(planned, target)) { reason = "not an ally"; return false; }
            // Cost/cooldown of a later queued order are only known when it starts; the sim re-checks then.
            bool ok = Sim.CanUse(planned, def, target, out reason, Plan.Count == 0, def == Selected && SelectedTranscend);
            // Ranged abilities only hit what the unit can see (from where the plan leaves it).
            if (def.IsRanged && ok && !Sim.HasSightOf(planned, def, target)) { reason = "no line of sight"; return false; }
            return ok;
        }

        /// <summary>Order 'def' now (self/untargeted) or start aiming it; 'transcend' picks its Transcended version.</summary>
        public void ChooseAction(Unit unit, ActionDefinition def, bool transcend = false)
        {
            Message = null;
            transcend &= CanTranscendNow(def);
            var planned = PlannedUnit(unit);
            if (def.IsCharge)
            {
                // Charges start at once; the target is picked when it is released.
                AddOrder(UnitCommand.UseAction(unit.Id, def).Transcended(transcend), GameText.Format("orders.plan.charge", "{0} (charge)", def.DisplayName), planned.Position);
                return;
            }
            if (FollowupOpen(unit, def))
            {
                // Its follow-up is open (Baneful Domain, its zone up): no aiming, it goes straight in.
                AddOrder(UnitCommand.UseActionAt(unit.Id, def, ActionBehaviors.Get(def.BehaviorId).FollowupPoint(Sim, unit, def, planned.Position)).Transcended(transcend), GameText.Format("orders.plan.followup", "{0} (follow-up)", def.DisplayName), planned.Position);
                return;
            }
            if (!ActionBehaviors.Get(def.BehaviorId).NeedsAim(def, transcend))   // a Transcended Block: all round, so it goes at once
            {
                Selected = def; SelectedTranscend = transcend;
                TryAddAction(unit, def, unit, transcend);
                if (Mode == OrderMode.ChooseAction) { Selected = null; SelectedTranscend = false; }
                return;
            }
            // Lent for one unit alone (Follow: the enemy Lead marked): nothing to aim, it goes at that one.
            var only = def.Targeting == TargetType.Enemy ? Sim.Grants.TargetFor(unit, def) : null;
            if (only != null)
            {
                Selected = def; SelectedTranscend = transcend;
                TryAddAction(unit, def, only, transcend);
                if (Mode == OrderMode.ChooseAction) { Selected = null; SelectedTranscend = false; }
                return;
            }
            switch (def.Targeting)
            {
                case TargetType.Self:
                    Selected = def; SelectedTranscend = transcend;   // so CanTarget prices the Transcend in
                    TryAddAction(unit, def, unit, transcend);
                    if (Mode == OrderMode.ChooseAction) { Selected = null; SelectedTranscend = false; }
                    break;
                case TargetType.None:
                    AddOrder(UnitCommand.UseAction(unit.Id, def).Transcended(transcend), def.DisplayName, planned.Position);
                    break;
                default:
                    Selected = def;
                    SelectedTranscend = transcend;
                    Mode = OrderMode.PickTarget;
                    PlaceYaw = float.NaN;   // a wall starts across the line to the cursor (hold R to turn it)
                    if (ActionBehaviors.Get(def.BehaviorId).Rotatable(def)) Message = GameText.Get("orders.notice.rotate", "Hold R to turn it.");
                    break;
            }
        }

        public void TryAddAction(Unit unit, ActionDefinition def, Unit target, bool transcend = false)
        {
            var planned = PlannedUnit(unit);
            string reason;
            string label = target.Id == unit.Id ? def.DisplayName : def.DisplayName + " > " + target.DisplayName;
            if (!CanTarget(planned, def, target, out reason))
            {
                // Out of reach is fine: the unit chases the target and uses it once in range.
                if (!BattleSimulation.ChaseMends(reason)) { Message = CantMessage(reason); return; }
                AddOrder(UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id).Transcended(transcend), GameText.Format("orders.plan.chase", "{0} (chase)", label), target.Position);
                return;
            }
            AddOrder(UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id).Transcended(transcend), label, planned.Position);
        }

        /// <summary>End a redirectable channel (Soulseeker) where it is.</summary>
        public void StopRedirect()
        {
            if (Current == null) return;
            Sim.SubmitCommand(UnitCommand.Redirect(Current.Id, null));
            Next();
        }

        /// <summary>A click in the world (the view's raycast, WorldPick), in the current mode: aim, move, dodge, throw.</summary>
        public void Click(Unit unit, WorldPick pick)
        {
            Unit clickedUnit = pick.Unit;
            Vector3 from = PlannedPosition(unit);

            switch (Mode)
            {
                case OrderMode.PickTarget:
                    if (Redirecting)
                    {
                        if (clickedUnit == null) return;
                        string cant;
                        if (!Sim.CanRedirect(unit, clickedUnit, out cant)) { Message = GameText.Format("orders.notice.cant", "Can't: {0}", cant); return; }
                        Sim.SubmitCommand(UnitCommand.Redirect(unit.Id, clickedUnit.Id));
                        Next();
                        return;
                    }
                    if (Releasing)
                    {
                        if (Selected.Targeting == TargetType.Position) Sim.SubmitCommand(UnitCommand.ReleaseCharge(unit.Id, null, pick.Aim));
                        else if (clickedUnit != null)
                        {
                            if (!Sim.HasSightOf(unit, Selected, clickedUnit)) { Message = GameText.Get("orders.notice.no_sight", "Can't: no line of sight"); return; }
                            Sim.SubmitCommand(UnitCommand.ReleaseCharge(unit.Id, clickedUnit.Id, clickedUnit.Position));
                        }
                        else return;
                        Next();
                        return;
                    }
                    if (Selected.Targeting == TargetType.Position)
                    {
                        bool move = IsMove(Selected);
                        Vector3 point = move ? pick.Floor : pick.Aim;
                        point = Sim.ClampAim(unit, Selected, from, point);   // past its range: as far that way as it reaches
                        var at = UnitCommand.UseActionAt(unit.Id, Selected, point).Transcended(SelectedTranscend);
                        if (ActionBehaviors.Get(Selected.BehaviorId).Rotatable(Selected)) at.Facing = PlaceFacing(from, point);   // Obstruction: as the preview showed it
                        AddOrder(at, (move ? Selected.DisplayName : GameText.Format("orders.plan.point", "{0} (point)", Selected.DisplayName)),
                            move ? Sim.DashDestination(PlannedUnit(unit), point, SelectedTranscend) : from);
                    }
                    else if (clickedUnit != null && ActionBehaviors.Get(Selected.BehaviorId).PicksSecondUnit(Selected)) { BeginDestination(unit, clickedUnit); PickingSecond = Mode == OrderMode.PickDestination; }
                    else if (clickedUnit != null && ActionBehaviors.Get(Selected.BehaviorId).PicksDestination(Sim, PlannedUnit(unit), Selected)) { PickingSecond = false; BeginDestination(unit, clickedUnit); }
                    else if (clickedUnit != null) TryAddAction(unit, Selected, clickedUnit, SelectedTranscend);
                    break;

                case OrderMode.PickDestination:
                {
                    var who = DestinationFor;
                    if (who == null || !who.IsAlive) { Mode = OrderMode.PickTarget; DestinationFor = null; PickingSecond = false; return; }
                    if (PickingSecond)
                    {
                        // The other unit of the pair (Supersede).
                        if (clickedUnit == null || clickedUnit.Id == who.Id) { Message = GameText.Get("orders.notice.click_second", "Click the second unit."); return; }
                        var two = UnitCommand.UseActionOnTwo(unit.Id, Selected, who.Id, clickedUnit.Id).Transcended(SelectedTranscend);
                        string why;
                        if (!ActionBehaviors.Get(Selected.BehaviorId).CanStart(Sim, PlannedUnit(unit), two, out why)) { Message = GameText.Format("orders.notice.cant", "Can't: {0}", ReasonText.Of(why)); return; }
                        DestinationFor = null; PickingSecond = false;
                        AddOrder(two, GameText.Format("orders.plan.pair", "{0} > {1} and {2}", Selected.DisplayName, who.DisplayName, clickedUnit.DisplayName), from);
                        break;
                    }
                    Vector3 point = Sim.ClampDestination(Selected, who, pick.Destination);
                    string label = GameText.Format("orders.plan.on", "{0} > {1}", Selected.DisplayName, who.Id == unit.Id ? GameText.Get("orders.plan.self", "self") : who.DisplayName);
                    DestinationFor = null;
                    AddOrder(UnitCommand.UseActionOn(unit.Id, Selected, who.Id, point).Transcended(SelectedTranscend), label, who.Id == unit.Id ? point : from);
                    break;
                }

                case OrderMode.PickMove:
                {
                    if (clickedUnit != null) { Message = GameText.Get("orders.notice.click_ground", "Click open ground."); return; }
                    var path = new List<Vector3>();
                    from = PlannedPosition(unit);
                    Vector3 to = pick.Floor;   // the exact point: under a floating platform, that ground; on it, its top
                    if (MoveTranscend && !Releasing)
                    {
                        string blocked;
                        var route = Sim.TranscendedMoves.Plan(PlannedUnit(unit), from, to, out blocked);
                        if (route == null) { Message = CantMessage(blocked); return; }
                        AddOrder(UnitCommand.MoveTo(unit.Id, to).Transcended(), GameText.Get("orders.plan.move", "Move"), route.End, route.Plain, route);
                        break;
                    }
                    if (!Sim.PlanPath(unit, from, Sim.FreeSpotNear(unit, to, from, true), path)) { Message = GameText.Get("orders.notice.cant_get_there", "Can't get there."); return; }
                    if (Releasing) { Sim.SubmitCommand(UnitCommand.MoveTo(unit.Id, to)); Next(); return; }   // walking on charging: one walk, sent now
                    AddOrder(UnitCommand.MoveTo(unit.Id, to), GameText.Get("orders.plan.move", "Move"), path[path.Count - 1], path);
                    break;
                }

                case OrderMode.PickDash:
                    // A dodge is a dash out of the attack's way: it has to go somewhere (no dodging in place).
                    if (clickedUnit != null && clickedUnit.Id == unit.Id) { Message = GameText.Get("orders.notice.dodge_somewhere", "Pick a spot to dash to: a dodge has to get out of the way."); return; }
                    Sim.SubmitDodgeDashTo(unit.Id, pick.Floor);
                    Next();
                    break;

                case OrderMode.Grapple:
                    // Holding someone: a click throws them that way.
                    if (unit.Grapple == null) return;
                    Sim.SubmitCommand(UnitCommand.ReleaseGrapple(unit.Id, clickedUnit != null ? clickedUnit.Position : pick.Point));
                    Next();
                    break;
            }
        }

        /// <summary>An ability that sends its target somewhere (DestinationRange): the unit is picked, now the point.</summary>
        public void BeginDestination(Unit unit, Unit target)
        {
            string reason;
            if (!CanTarget(PlannedUnit(unit), Selected, target, out reason) && !BattleSimulation.ChaseMends(reason))
            {
                Message = CantMessage(reason);
                return;
            }
            DestinationFor = target;
            Mode = OrderMode.PickDestination;
            Message = null;
        }

        public static float FlatDistance(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        public void GrappleHold(Unit unit) { Sim.SubmitCommand(UnitCommand.HoldGrapple(unit.Id)); Next(); }
        /// <summary>Throw now: toward 'at' (the point under the cursor) if there is one, else the way the unit faces.</summary>
        public void GrappleThrow(Unit unit, Vector3? at)
        {
            Sim.SubmitCommand(at.HasValue ? UnitCommand.ReleaseGrapple(unit.Id, at.Value) : UnitCommand.ReleaseGrapple(unit.Id));
            Next();
        }

        public void MesmerStrike(Unit unit)
        {
            Sim.SubmitCommand(UnitCommand.UseAction(unit.Id, unit.MesmerStrike, unit.MesmerTargetId));
            Next();
        }

        public void MesmerStop(Unit unit)
        {
            Sim.CancelMesmer(unit.Id);
            Mode = OrderMode.ChooseAction;
            Message = GameText.Get("orders.notice.counter_stopped", "Counter stopped. Orders?");
        }

        /// <summary>A tile's small line: its strain cost, or the time left on cooldown.</summary>
        public string ActionDetail(Unit unit, ActionDefinition def, out bool usable, out string why)
        {
            usable = true; why = null;
            var parts = new List<string>();
            float strain = Sim.StrainCostOf(unit, def, unit.LastActionTargetId);   // follow-up discounts are against the last target
            if (Mathf.Abs(strain) > 0.5f) parts.Add(GameText.Format("orders.button.strain", "{0:+0;-0} {1}", strain, StrainWord(unit)));
            string detail = string.Join(" · ", parts.ToArray());
            if (Plan.Count > 0) return detail;   // a later order's resources are only known when it starts
            usable = Sim.CanAfford(unit, def, out why);
            float readyAt;
            if (!usable && why == "cooldown" && unit.CooldownReadyAt.TryGetValue(def.Id, out readyAt))
                detail = GameText.Format("orders.button.cooldown", "cooldown {0:0.00}s", readyAt - Sim.Now);
            return detail;
        }

        /// <summary>What 'u''s strain is called in a cost, lower case: "strain", or its own name for it (the Forsaken: "entropy").</summary>
        public static string StrainWord(Unit u)
        {
            return u != null && !string.IsNullOrEmpty(u.StrainName) ? u.StrainName.ToLowerInvariant() : GameText.Get("orders.word.strain", "strain");
        }

        /// <summary>The notice for an order that can't be given: "Can't from there: ..." with a plan queued, else "Can't: ...".</summary>
        public string CantMessage(string reason)
        {
            return Plan.Count > 0 ? GameText.Format("orders.notice.cant_from_there", "Can't from there: {0}", ReasonText.Of(reason)) : GameText.Format("orders.notice.cant", "Can't: {0}", ReasonText.Of(reason));
        }
    }
}
