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
        }

        public BattleSimulation Sim { get; private set; }
        /// <summary>The decisions still to give, the current one first.</summary>
        public readonly List<DecisionRequest> Pending = new List<DecisionRequest>();
        /// <summary>The current unit's orders so far (waypoints and what follows them), sent together.</summary>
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
        /// <summary>A rotatable placement's turn (Obstruction's wall), in degrees; NaN: not turned (across the line to the cursor).</summary>
        public float PlaceYaw = float.NaN;

        /// <summary>Is a Queue modifier held (Shift): a move is then a waypoint. Set by the view.</summary>
        public System.Func<bool> WaypointHeld;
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

        /// <summary>A squad unit looked at with Cycle (Tab) in place of the one giving orders: one still walking or holding a
        /// Focus, which can be stopped from here (StopViewed). Null: none, the panel is Current's.</summary>
        public string Viewing { get; private set; }
        public Unit ViewingUnit { get { return Active && Viewing != null ? Sim.GetUnit(Viewing) : null; } }

        /// <summary>Cycle (Tab) moved the view to this unit, or back: the camera goes to it.</summary>
        public event System.Action<Unit> Looked;

        // ------------------------------------------------------------------ flow

        public void Request(BattleSimulation sim, IReadOnlyList<DecisionRequest> requests, System.Action onComplete)
        {
            Sim = sim;
            this.onComplete = onComplete;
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
            onComplete = null;
        }

        private void BeginCurrent()
        {
            Viewing = null;
            Plan.Clear();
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
            Selected = Releasing ? current.ActiveAction.Definition : Redirecting ? current.Channel.Action.Definition : null;
            SelectedTranscend = false; MoveTranscend = false;
            Message = Pending[0].Reason != null ? GameText.Format("orders.notice.order_failed", "Last order failed: {0}", Pending[0].Reason) : null;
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
        /// The next unit in turn, in the battle's own order: every unit asked for orders now, and every squad unit whose walk
        /// or held Focus can be stopped. One asked for orders becomes the one giving them (what was being planned for the
        /// last is dropped); one on its way is looked at (Viewing). Not while a dodge is being picked. Returns who, or null.
        /// </summary>
        public Unit CycleNext()
        {
            if (!Active || Pending[0].Kind == DecisionKind.DodgeDash) return null;
            var ids = new List<string>();
            foreach (var u in Sim.State.Units)
            {
                if (u == null || !u.IsAlive) continue;
                if (Pending.Exists(r => r.UnitId == u.Id) || (u.Team == Team.Player && Sim.CanStopOrder(u.Id))) ids.Add(u.Id);
            }
            if (ids.Count < 2) return null;
            string at = Viewing ?? Pending[0].UnitId;
            string next = ids[(ids.IndexOf(at) + 1) % ids.Count];
            int pending = Pending.FindIndex(r => r.UnitId == next);
            if (pending >= 0)
            {
                var request = Pending[pending];
                Pending.RemoveAt(pending);
                Pending.Insert(0, request);
                BeginCurrent();
            }
            else
            {
                Viewing = next;
                Plan.Clear();
                Mode = OrderMode.ChooseAction; Selected = null; SelectedTranscend = false; DestinationFor = null; PickingSecond = false;
                Message = null;
            }
            var unit = Sim.GetUnit(next);
            if (Looked != null) Looked(unit);
            return unit;
        }

        /// <summary>Stop the walk (or held Focus) of the unit looked at, and go back to the one giving orders. It asks for
        /// orders of its own next.</summary>
        public void StopViewed()
        {
            var u = ViewingUnit;
            Viewing = null;
            if (u != null && Sim.StopOrder(u.Id)) Message = GameText.Format("orders.notice.stopped_other", "{0} stopped; it will ask for orders next.", u.DisplayName);
            if (Looked != null) Looked(Current);
        }

        /// <summary>The current unit is done: on to the next one (or finish).</summary>
        public void Next()
        {
            if (Pending.Count > 0) Pending.RemoveAt(0);
            BeginCurrent();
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
            return true;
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

        /// <summary>The abilities on the number keys, in order: the basic attack always first (key 1), then the rest as the unit has them. Dash and Vault have their own keys.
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

        /// <summary>Is 'a' a way of getting about (Dash, Vault): aimed at open ground, with a key of its own?</summary>
        public static bool IsMove(ActionDefinition a) { return ActionBehaviors.Get(a.BehaviorId).CountsAsMove; }

        /// <summary>The notice for why 'unit' can't be told to Move now: it is on a vault, or immobilized. Null: it can.</summary>
        public string CantMove(Unit unit)
        {
            if (unit.Vault != null) return GameText.Get("orders.notice.vaulting", "Can't move while vaulting");
            return Plan.Count == 0 && unit.IsRooted ? GameText.Get("orders.notice.immobilized", "Can't move: immobilized") : null;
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

        public void Transcend(Unit unit, ActionDefinition def)
        {
            string why;
            if (Plan.Count == 0 && !Sim.CanAfford(unit, def, out why, null, true)) { Message = GameText.Format("orders.notice.cant_transcend", "Can't Transcend {0}: {1}", def.DisplayName, why); return; }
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
            if (Redirecting) { StopRedirect(); return; }
            if (Releasing && Mode == OrderMode.PickMove) { Mode = OrderMode.PickTarget; Message = null; return; }   // back to releasing it
            if (Releasing || Mode == OrderMode.Mesmer || Mode == OrderMode.Grapple) return;   // charges can't be cancelled; a counter or a hold has its own buttons
            if (Mode == OrderMode.PickMove && Current != null && Current.Grapple != null) { Mode = OrderMode.Grapple; Message = null; return; }
            if (Mode == OrderMode.PickDestination) { Mode = OrderMode.PickTarget; DestinationFor = null; PickingSecond = false; Message = null; return; }
            if (Mode == OrderMode.PickTarget || Mode == OrderMode.PickMove) { Mode = OrderMode.ChooseAction; Selected = null; SelectedTranscend = false; MoveTranscend = false; Message = null; }
        }

        /// <summary>
        /// Adds an order to the plan. A move with Shift held is a waypoint: the plan waits for more (still picking a move). Anything
        /// else sends the plan right away (the waypoints first).
        /// </summary>
        public void AddOrder(UnitCommand cmd, string label, Vector3 endPosition, List<Vector3> path = null)
        {
            if (cmd.Transcend) label = GameText.Format("orders.plan.transcended", "Transcended {0}", label);
            Plan.Add(new PlannedOrder { Command = cmd, Label = label, EndPosition = endPosition, Path = path });
            Selected = null;
            SelectedTranscend = false;
            Message = null;
            bool shift = WaypointHeld != null && WaypointHeld();   // Shift: a waypoint
            bool waypoint = shift && cmd.Type == CommandType.Move && (Current == null || Current.Grapple == null);   // holding someone: one order at a time
            Mode = waypoint ? OrderMode.PickMove : OrderMode.ChooseAction;
            if (!waypoint) MoveTranscend = false;
            if (!waypoint) ConfirmPlan();
        }

        /// <summary>Send the plan: back-to-back moves go as one walk through their points (UnitCommand.MoveVia).</summary>
        public void ConfirmPlan()
        {
            var points = new List<Vector3>();
            for (int i = 0; i < Plan.Count; i++)
            {
                var cmd = Plan[i].Command;
                if (cmd.Type == CommandType.Move && i + 1 < Plan.Count && Plan[i + 1].Command.Type == CommandType.Move) { points.Add(cmd.TargetPos); continue; }
                if (cmd.Type == CommandType.Move && points.Count > 0) { Sim.SubmitCommand(UnitCommand.MoveVia(cmd.UnitId, points, cmd.TargetPos)); points.Clear(); continue; }
                Sim.SubmitCommand(cmd);
            }
            Next();
        }

        public Vector3 PlannedPosition(Unit unit) { return Plan.Count > 0 ? Plan[Plan.Count - 1].EndPosition : unit.Position; }

        /// <summary>The unit as it will stand once the current plan has played out (position only), for range/LOS checks.</summary>
        public Unit PlannedUnit(Unit unit)
        {
            if (Plan.Count == 0) return unit;
            var u = unit.Snapshot();   // same Id, so visibility still ignores the real unit's own body
            u.Position = PlannedPosition(unit);
            u.Statuses = unit.Statuses;
            u.CooldownReadyAt = unit.CooldownReadyAt;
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
                        bool move = IsMove(Selected), vault = Selected.BehaviorId == "vault";
                        Vector3 point = move ? pick.Floor : pick.Aim;
                        string blocked;
                        bool warp = vault && SelectedTranscend && unit.GrantOf(Selected) == TranscendGrant.Warp;   // Transcend Vault: a blink, straight there
                        if (vault && !ActionBehaviors.Get(Selected.BehaviorId).CanStart(Sim, PlannedUnit(unit), UnitCommand.UseActionAt(unit.Id, Selected, point).Transcended(SelectedTranscend), out blocked)) { Message = GameText.Format("orders.notice.cant", "Can't: {0}", blocked); return; }
                        if (Selected.Shape != AreaShape.Line && Selected.Shape != AreaShape.Cone && Vector3.Distance(from, point) > Sim.ReachNow(unit, Selected)) { Message = GameText.Get("orders.notice.out_of_range", "Out of range."); return; }
                        var at = UnitCommand.UseActionAt(unit.Id, Selected, point).Transcended(SelectedTranscend);
                        if (ActionBehaviors.Get(Selected.BehaviorId).Rotatable(Selected)) at.Facing = PlaceFacing(from, point);   // Obstruction: as the preview showed it
                        AddOrder(at, (move ? Selected.DisplayName : GameText.Format("orders.plan.point", "{0} (point)", Selected.DisplayName)),
                            warp ? Sim.WalkablePointNear(point, from) : vault ? Sim.Vaults.Plan(PlannedUnit(unit), from, point).To : move ? Sim.DashDestination(PlannedUnit(unit), point, SelectedTranscend) : from);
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
                        if (!ActionBehaviors.Get(Selected.BehaviorId).CanStart(Sim, PlannedUnit(unit), two, out why)) { Message = GameText.Format("orders.notice.cant", "Can't: {0}", why); return; }
                        DestinationFor = null; PickingSecond = false;
                        AddOrder(two, GameText.Format("orders.plan.pair", "{0} > {1} and {2}", Selected.DisplayName, who.DisplayName, clickedUnit.DisplayName), from);
                        break;
                    }
                    Vector3 point = pick.Destination;
                    if (FlatDistance(who.Position, point) > Selected.DestinationRange) { Message = GameText.Format("orders.notice.too_far", "Too far: pick a point within {0:0}m of {1}.", Selected.DestinationRange, who.DisplayName); return; }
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
                    if (!Sim.PlanPath(unit, from, Sim.FreeSpotNear(unit, to, from, true), path)) { Message = GameText.Get("orders.notice.cant_get_there", "Can't get there."); return; }
                    if (Releasing) { Sim.SubmitCommand(UnitCommand.MoveTo(unit.Id, to)); Next(); return; }   // walking on charging: one walk, sent now
                    AddOrder(UnitCommand.MoveTo(unit.Id, to).Transcended(MoveTranscend), GameText.Get("orders.plan.move", "Move"), path[path.Count - 1], path);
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
            return Plan.Count > 0 ? GameText.Format("orders.notice.cant_from_there", "Can't from there: {0}", reason) : GameText.Format("orders.notice.cant", "Can't: {0}", reason);
        }
    }
}
