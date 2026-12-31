using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: The run loop, decisions, and starting orders (waits, idles, focus).</summary>
    public partial class BattleSimulation
    {
        /// <summary>
        /// Advance until a player unit needs a command, a dodge-dash needs a direction,
        /// the battle ends, or maxSimSeconds elapse.
        /// </summary>
        public SimSegmentResult RunUntilDecision(float maxSimSeconds = 300f)
        {
            Recording(BattleCall.Run(maxSimSeconds));
            try
            {
            long deadline = tick + (long)(maxSimSeconds / TickLength);
            while (true)
            {
                if (Outcome != BattleOutcome.InProgress) return Segment(SegmentEnd.BattleOver, null);
                playerTurnOpen = false;
                var decisions = ProcessReadyUnits();
                if (decisions.Count > 0)
                {
                    playerTurnOpen = decisions.Any(d => d.Kind == DecisionKind.Action);
                    return Segment(SegmentEnd.DecisionNeeded, decisions);
                }
                if (tick >= deadline) return Segment(SegmentEnd.TimedOut, null);
                Step();
            }
            }
            finally { EndRecording(); }
        }

        // ------------------------------------------------------------------ decisions

        private SimSegmentResult Segment(SegmentEnd end, List<DecisionRequest> decisions)
        {
            var r = new SimSegmentResult { End = end, Time = Now, Outcome = Outcome };
            if (decisions != null) r.Decisions = decisions;
            return r;
        }

        /// <param name="creeping">Time creeping on while the player's orders are given (CreepWhileDeciding): the squad's units
        /// waiting for orders keep waiting, and a dodge one of them makes is dashed for it. Nothing is asked.</param>
        private List<DecisionRequest> ProcessReadyUnits(bool creeping = false)
        {
            if (creeping)
            {
                foreach (var d in pendingDashes.ToArray())
                {
                    var du = GetUnit(d.UnitId);
                    if (du != null && du.IsAlive) ExecuteDash(du, DodgeDirection(du, d));
                }
                pendingDashes.Clear();
            }
            if (Executions.Running) return new List<DecisionRequest>();   // nobody decides anything until it is over
            var decisions = new List<DecisionRequest>(pendingDashes);
            foreach (var unit in State.Units.ToArray())
            {
                if (creeping && unit.PlayerOrdered) continue;   // waiting on the player
                if (unit.IsGhost && unit.Phase == UnitPhase.Ready && !IsGliding(unit)) { Vanish(unit); continue; }   // Alio's ghost: its one cast is done
                if (!unit.IsAlive || IsGliding(unit)) continue;   // nothing new mid-dash
                var heldBy = unit.GetState<HeldState>();
                if (heldBy != null && heldBy.Locked) continue;   // held by Grasp: it acts again once thrown or let go
                // A redirectable channel (Soulseeker) waiting on its next target: the player picks it (a Redirect decision).
                // Only a Redirect order answers it: anything else queued is a plan that can't go on mid-channel (dropped).
                if (unit.Phase == UnitPhase.Channeling && unit.RedirectPending)
                {
                    var head = unit.Team == Team.Player ? Plans.Peek(unit) : null;
                    UnitCommand given = null;
                    string why = null;
                    if (head != null && head.Type == CommandType.Redirect) given = Plans.Next(unit);
                    else if (head != null) { Plans.Drop(unit); why = "still channeling"; }
                    if (given == null || !Redirect(unit, given, out why))
                        decisions.Add(new DecisionRequest { Kind = DecisionKind.Redirect, UnitId = unit.Id, Reason = why, Failed = head });
                    continue;
                }
                // A charging unit comes up for a decision every ChargeDecisionAt: keep charging or release.
                bool charging = unit.Phase == UnitPhase.Charging;
                if (charging ? Now + 1e-4f < unit.ChargeDecisionAt : unit.Phase != UnitPhase.Ready) continue;
                var kind = charging ? DecisionKind.Charge : DecisionKind.Action;

                // A Mesmerize counter whose target is gone just ends.
                if (unit.MesmerStrikesLeft > 0)
                {
                    var mt = GetUnit(unit.MesmerTargetId);
                    if (mt == null || !mt.IsAlive) EndMesmer(unit);
                }

                UnitCommand cmd = null;
                if (!charging && TranscendedMoves.Holds(unit, out cmd)) continue;   // in the air on a Transcended Move: no orders until it lands
                if (!charging && TryCompel(unit)) continue;   // Beckoned: it walks where it was called, not where it would go
                if (!charging && TryRepeat(unit)) continue;   // an ability that keeps firing (Banish): its orders wait

                bool isPlayer = unit.PlayerOrdered;   // an AI-played summon on the squad's side decides for itself, and so does a Maddened unit
                if (isPlayer)
                {
                    if (cmd == null) cmd = Plans.Next(unit);
                }
                else if (unit.IsMaddened)
                {
                    Plans.Drop(unit);   // orders given meanwhile are void: MADNESS decides
                    cmd = MaddenedAI.Decide(this, unit) ?? (charging ? UnitCommand.ReleaseCharge(unit.Id, null, unit.Position) : UnitCommand.Idle(unit.Id, 0.25f));
                }
                else if (unit.MesmerStrikesLeft > 0 && !charging)
                {
                    cmd = UnitCommand.UseAction(unit.Id, unit.MesmerStrike, unit.MesmerTargetId);   // the AI always keeps striking
                }
                else if (cmd == null && !charging && TakeScripted(unit, out cmd)) { }   // an order a scripted battle gave it (the tutorial's)
                else if (cmd == null)
                {
                    var ai = unit.AIControlled && unit.Team == Team.Player ? AllyAI : HoldEnemies ? heldAI : EnemyAI;
                    cmd = (charging ? null : EvadeHazards(unit, ai))   // out of an area or a projectile's way first (BattleSimulation.Evasion)
                          ?? ai.Decide(this, unit) ?? (charging ? UnitCommand.ContinueCharge(unit.Id, 0.25f) : UnitCommand.Idle(unit.Id, 0.5f));
                    cmd = Weakpoints.Flank(unit, cmd) ?? cmd;   // a weakpoint on its target, on another side: dash round to it first
                    if (TranscendedMoves.Takes(unit, cmd)) continue;   // somewhere it does better to Transcend its way to
                }

                if (cmd == null)
                {
                    decisions.Add(new DecisionRequest { Kind = kind, UnitId = unit.Id });
                    continue;
                }

                string reason;
                if (!TryStartCommand(unit, cmd, out reason))
                {
                    if (isPlayer)
                    {
                        // A queued order it can no longer carry out (re-checked now, as it comes up): the rest of the plan is
                        // dropped and the unit is free to act at once.
                        Plans.Drop(unit);
                        decisions.Add(new DecisionRequest { Kind = kind, UnitId = unit.Id, Reason = reason, Failed = cmd });
                    }
                    else if (charging) TryStartCommand(unit, UnitCommand.ContinueCharge(unit.Id, 0.25f), out reason);
                    else StartIdle(unit, 0.5f);   // never let an AI stall the sim on a bad command
                }
            }
            return decisions;
        }

        /// <summary>
        /// A held enemy's next scripted order (HoldEnemies): one SubmitCommand gave it (a scripted battle directing an
        /// enemy, the tutorial's), taken ahead of its idling. No other AI-played unit takes queued orders.
        /// </summary>
        private bool TakeScripted(Unit unit, out UnitCommand cmd)
        {
            cmd = HoldEnemies && unit.Team == Team.Enemy ? Plans.Next(unit) : null;
            return cmd != null;
        }

        /// <summary>'u's ability under way fires again on the same order once it is ready, for as long as its behavior says
        /// (ActionBehavior.Repeats). What it was ordered to do next waits.</summary>
        public void RepeatAction(Unit u, UnitCommand order)
        {
            u.RemoveState<RepeatState>();
            u.AddState(new RepeatState { Order = order });
        }

        private bool TryRepeat(Unit u)
        {
            var again = u.GetState<RepeatState>();
            if (again == null) return false;
            var behavior = ActionBehaviors.Get(again.Order.Action.BehaviorId);
            bool goes = behavior.Repeats(this, u, again.Order);
            if (goes) StartAction(u, again.Order, behavior);   // still on it, so its Schemas are the first one's (SchemaSystem)
            u.RemoveState(again);
            return goes;
        }

        /// <summary>Gone without anyone killing it (a ghost whose cast is over): a death credited to itself.</summary>
        private void Vanish(Unit u)
        {
            u.Health = 0f;
            u.LastAttackerId = u.Id; u.LastHitAction = null; u.LastHitTag = "vanish";
        }

        /// <summary>Is 'u' free to start something of its own: standing ready or walking (not winding up, recovering,
        /// stunned, held, in the air or channeling)?</summary>
        public bool FreeToAct(Unit u)
        {
            return (u.Phase == UnitPhase.Ready || u.Phase == UnitPhase.Moving) && u.HeldById == null && !u.IsLifted && u.Grapple == null
                   && u.GlideEnd < 0f && u.FallLandAt < 0f;
        }

        /// <summary>Start 'cmd' for 'u' at once, as its own rules cast it (a walk is cut short; queued orders dropped).</summary>
        internal void ForceStart(Unit u, UnitCommand cmd)
        {
            if (u.Phase == UnitPhase.Moving) EndMove(u, false);
            ClearChase(u);
            DropOrders(u);
            StartAction(u, cmd, ActionBehaviors.Get(cmd.Action.BehaviorId));
        }

        /// <summary>Every order 'u' had waiting is dropped (PlanSystem.Drop).</summary>
        internal void DropOrders(Unit u) { Plans.Drop(u); }

        /// <summary>
        /// Start 'def' on 'u' now, whatever it was doing (a windup, a charge, a channel, a walk, a recovery, a stun; up in the
        /// air it is set down), paying nothing: a scripted move (Split The Minds).
        /// </summary>
        public void ForceAction(Unit u, ActionDefinition def, string targetId)
        {
            if (def != null) ForceAction(u, UnitCommand.UseAction(u != null ? u.Id : null, def, targetId));
        }

        /// <summary>ForceAction, as 'cmd' orders it: aimed toward a point (UnitCommand.UseActionToward: Predestination's Closure
        /// at an attacker out of reach) as well as at a unit.</summary>
        public void ForceAction(Unit u, UnitCommand cmd)
        {
            var def = cmd != null ? cmd.Action : null;
            if (u == null || !u.IsAlive || def == null) return;
            Halt(u, "overtaken");
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            StartAction(u, cmd, behavior, WindupOf(u, def));   // a "resumed" start: no costs
            if (def.SelfStatusesOnWindup) ApplySelfStatuses(u, def);   // which come with the costs otherwise
        }

        /// <summary>'u' stops whatever it was doing (a windup, a charge, a channel, a walk, a recovery, a stun, a grip) and stands
        /// ready; up in the air it is set down. The views aren't told where that leaves it.</summary>
        internal void Halt(Unit u, string reason)
        {
            if (u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Charging) Interrupt(u, reason, false);
            if (u.Phase == UnitPhase.Channeling) EndChannel(u, reason, false);
            if (u.Phase == UnitPhase.Moving) HaltWalk(u);
            ClearChase(u);
            if (u.Grapple != null) Grapples.End(u);
            if (u.HeldById != null) Grapples.ReleaseHeld(u);
            ClearHover(u);
            if (u.Flight != null) u.Position = Terrain.OnGround(u.Position);
            u.RemoveState<LiftState>();
            if (u.IsJumping) { u.Position = u.JumpTo; u.JumpEnd = -1f; }
            if (u.FallLandAt >= 0f || u.GlideEnd >= 0f) { u.Position = Terrain.OnGround(u.GlideEnd >= 0f ? u.GlideTo : u.Position); u.FallLandAt = -1f; u.GlideEnd = -1f; }
            DropDodgeDecision(u);
            u.Phase = UnitPhase.Ready;
        }

        private float creepCarry;

        /// <summary>
        /// Run the world on for 'simSeconds' while the player's orders are still being given: everyone else carries on (the
        /// AI decides as usual), the squad's units waiting for orders stand where they are, and a dodge one of them makes is
        /// dashed for them (away from the attacker). Their orders, once given, start where the world is then.
        /// </summary>
        public void CreepWhileDeciding(float simSeconds)
        {
            Recording(BattleCall.Number(BattleCallKind.CreepWhileDeciding, simSeconds));
            try
            {
            if (Outcome != BattleOutcome.InProgress || simSeconds <= 0f) return;
            creepCarry += simSeconds;
            while (creepCarry >= TickLength && Outcome == BattleOutcome.InProgress)
            {
                creepCarry -= TickLength;
                ProcessReadyUnits(true);
                Step();
            }
            }
            finally { EndRecording(); }
        }

        /// <summary>
        /// Feint: 'u' Blocks toward 'against' right now if it can act (standing, walking, or waiting out a recovery) and its Block can be used
        /// (the shared Block, or what takes its slot: Unsigned Rebuttal). What it was doing (a walk, a chase, a queued order)
        /// is dropped. False: it couldn't.
        /// </summary>
        public bool ForceBlock(Unit u, Unit against)
        {
            if (u == null || !u.IsAlive || u.Grapple != null || u.IsLifted) return false;
            bool free = u.Phase == UnitPhase.Ready || u.Phase == UnitPhase.Moving || (u.Phase == UnitPhase.Recovery && u.Waiting);
            if (!free) return false;
            ActionDefinition block = null;
            foreach (var a in u.Actions)
                if (a != null && (a.BehaviorId == "block" || ActionBehaviors.Get(a.BehaviorId).TakesBlockSlot)) { block = a; break; }
            string why;
            if (block == null || !CanAfford(u, block, out why)) return false;
            if (u.Phase == UnitPhase.Moving) EndMove(u, false);
            if (u.Phase == UnitPhase.Recovery) EndRecoveryNow(u);
            ClearChase(u);
            Plans.Drop(u);
            return TryStartCommand(u, UnitCommand.Guard(u, block, against), out why);
        }

        internal bool TryStartCommand(Unit unit, UnitCommand cmd, out string reason)
        {
            reason = null;
            // Charging can't be cancelled: the only orders are keep charging, walk on charging (slowed) and release.
            bool chargeOrder = cmd.Type == CommandType.ContinueCharge || cmd.Type == CommandType.ReleaseCharge;
            if (unit.Phase == UnitPhase.Charging && !chargeOrder && cmd.Type != CommandType.Move) { reason = "charging: keep charging, move or release it"; return false; }
            if (unit.Phase != UnitPhase.Charging && chargeOrder) { reason = "not charging"; return false; }
            // Any order other than the next rapid strike ends a Mesmerize counter.
            if (unit.MesmerStrikesLeft > 0 && (cmd.Action == null || cmd.Action != unit.MesmerStrike)) EndMesmer(unit);
            // Holding someone (Subjugate): only moving, headbutting on (a Wait counts as that) or the throw.
            if (unit.Grapple != null)
            {
                Vector3? aim = cmd.Type == CommandType.ReleaseGrapple && cmd.Aimed ? cmd.TargetPos : (Vector3?)null;
                // The grab ran out on a player's unit and it was asked which way to throw: whatever the order, it throws now.
                if (unit.Grapple.AwaitingThrow) { Grapples.StartThrow(unit, aim); return true; }
                if (cmd.Type == CommandType.HoldGrapple || cmd.Type == CommandType.Wait) { Grapples.Hold(unit); return true; }
                if (cmd.Type == CommandType.ReleaseGrapple) { Grapples.StartThrow(unit, aim); return true; }
                if (cmd.Type != CommandType.Move) { reason = "grappling: move, keep headbutting or throw"; return false; }
            }
            else if (cmd.Type == CommandType.HoldGrapple || cmd.Type == CommandType.ReleaseGrapple) { reason = "not grappling"; return false; }
            // Up in the air (Skyward Demise's hover, or lifted): no walking, dashing or other moves.
            // A hover that flies (the Monarch's Ascension) moves about up there, but doesn't dash either.
            if (unit.IsLifted && ((cmd.Type == CommandType.Move && !unit.CanFly) || (cmd.Action != null && ActionBehaviors.Get(cmd.Action.BehaviorId).MovesUser))) { reason = "in the air"; return false; }
            // CRIPPLED (NoDash): no dashes.
            if (cmd.Action != null && unit.HasFlag(StatusFlags.NoDash) && ActionBehaviors.Get(cmd.Action.BehaviorId).Dashes) { reason = "crippled: can't dash"; return false; }

            switch (cmd.Type)
            {
                case CommandType.ContinueCharge:
                    unit.ChargeDecisionAt = Now + Mathf.Max(TickLength, cmd.WaitSeconds);
                    return true;

                case CommandType.ReleaseCharge:
                    return ReleaseCharge(unit, cmd, out reason);

                case CommandType.Redirect:
                    reason = "nothing to redirect";
                    return false;

                case CommandType.Wait:
                    unit.LastActionId = null;   // a wait breaks a follow-up chain (a move or a dash doesn't)
                    if (!cmd.NoFocus) BreakFollowups(unit, null);   // a Focus (an AI's idle pause isn't one)
                    if (cmd.NoFocus) StartIdle(unit, cmd.WaitSeconds);
                    else StartWait(unit, cmd.WaitSeconds, cmd.Stoppable, cmd.UntilRested);
                    return true;

                case CommandType.Move:
                {
                    if (unit.IsRooted) { reason = "immobilized"; return false; }
                    if (unit.CannotMove) { reason = unit.IsMakina ? "a Makina can't move" : "it can't move"; return false; }
                    if (unit.CanFly) { StartFlight(unit, cmd.TargetPos, FollowOnRamp(unit, cmd.TargetPos - unit.Position)); return true; }
                    if (cmd.Transcend)
                    {
                        if (!TranscendedMoves.CanUse(unit, out reason)) return false;
                        var route = TranscendedMoves.Plan(unit, unit.Position, cmd.TargetPos, out reason, cmd.Waypoints);
                        if (route == null) return false;
                        TranscendedMoves.Start(unit, route);
                        return true;
                    }
                    var path = new List<Vector3>();
                    if (!PlanMove(unit, cmd, path)) { reason = "no path"; return false; }
                    Hooks.WalkStarting.Run(this, unit);   // a new walk (before it starts, so a burst of speed from it counts: Avidous March)
                    StartMove(unit, path, MoveRamp, FollowOnRamp(unit, path[path.Count > 1 ? 1 : 0] - path[0]));   // an AI's next leg the same way keeps its build-up
                    return true;
                }

                case CommandType.Action:
                {
                    if (cmd.Action == null) { reason = "no action"; return false; }
                    cmd = AsRecast(unit, cmd);   // Incessant's recast: checked at the first cast's target
                    if (cmd.FreeAim)
                    {
                        // Aimed toward a point: no target to check now; it finds one as it lands (BattleSimulation.FreeAim.cs).
                        if (!CanFreeAim(cmd.Action)) { reason = "can't be aimed freely"; return false; }
                        if (!CanAfford(unit, cmd.Action, out reason, null, cmd.Transcend)) return false;
                        var aimed = ActionBehaviors.Get(cmd.Action.BehaviorId);
                        if (!aimed.CanStart(this, unit, cmd, out reason)) return false;
                        StartAction(unit, cmd, aimed);
                        return true;
                    }
                    if (cmd.Action.IsCharge)
                    {
                        // Targeting happens at release, so only resources and the behavior's own rules are checked now.
                        if (!CanAfford(unit, cmd.Action, out reason, null, cmd.Transcend)) return false;
                        var chargeBehavior = ActionBehaviors.Get(cmd.Action.BehaviorId);
                        if (!chargeBehavior.CanStart(this, unit, cmd, out reason)) return false;
                        StartCharge(unit, cmd, chargeBehavior);
                        return true;
                    }
                    var target = GetUnit(cmd.TargetUnitId);
                    if (!CanUse(unit, cmd.Action, target, out reason, true, cmd.Transcend))
                    {
                        return cmd.WaitForRange && ChaseMends(reason) && StartChase(unit, cmd, target, out reason);
                    }
                    // Point-targeted actions must land in range; a line only takes its direction from the point.
                    var behavior = ActionBehaviors.Get(cmd.Action.BehaviorId);
                    using (Schemas.Judge(unit, cmd.Action, cmd.Transcend)) if (!InAimRange(unit, cmd.Action, unit.Position, cmd.TargetPos))
                    {
                        if (cmd.WaitForRange && target != null) { reason = "out of range"; return StartChase(unit, cmd, target, out reason); }   // aimed at a unit's feet (an automatic follow-up): it walks in
                        cmd = cmd.Clone();
                        cmd.TargetPos = ClampAim(unit, cmd.Action, unit.Position, cmd.TargetPos);   // as far that way as it reaches
                    }
                    // A unit and a point (when this use of it takes one): the point must be within DestinationRange of the unit.
                    if (behavior.PicksDestination(this, unit, cmd.Action) && FlatDistance(target.Position, cmd.TargetPos) > cmd.Action.DestinationRange + 1e-3f)
                    {
                        cmd = cmd.Clone();
                        cmd.TargetPos = ClampDestination(cmd.Action, target, cmd.TargetPos);
                    }
                    if (!behavior.CanStart(this, unit, cmd, out reason)) return false;
                    StartAction(unit, cmd, behavior);
                    return true;
                }
            }
            reason = "unknown command";
            return false;
        }

        // ------------------------------------------------------------------ aiming at a point

        /// <summary>Does 'def' go to the very point it is aimed at (so within its range)? A line, a cone, or one that only takes a
        /// direction from the point (Block) goes as far as it goes, wherever the point is.</summary>
        public static bool AimsAtPoint(ActionDefinition def)
        {
            return def != null && def.Targeting == TargetType.Position && def.Shape != AreaShape.Line && def.Shape != AreaShape.Cone
                   && !ActionBehaviors.Get(def.BehaviorId).AimsDirection;
        }

        private bool InAimRange(Unit unit, ActionDefinition def, Vector3 from, Vector3 point)
        {
            return !AimsAtPoint(def) || Vector3.Distance(from, point) <= ReachNow(unit, def);
        }

        /// <summary>
        /// Where 'def' goes when 'unit', standing at 'from', aims it at 'point': there, or as far that way as it reaches (on the
        /// ground, its range measured in 3D). Nothing aimed at a point is refused for being too far: the previews, the orders and
        /// the simulation all bring the point in with this.
        /// </summary>
        public Vector3 ClampAim(Unit unit, ActionDefinition def, Vector3 from, Vector3 point)
        {
            if (InAimRange(unit, def, from, point)) return point;
            float range = ReachNow(unit, def);
            Vector3 dir = point - from; dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f) return Terrain.OnGround(from);   // straight above or below it
            float height = Mathf.Max(from.y, point.y), far = Mathf.Min(range - 0.01f, dir.magnitude);
            dir.Normalize();
            for (float d = far; d > 0f; d -= 0.25f)
            {
                Vector3 p = Terrain.OnGround(TerrainMap.Level(from + dir * d, height));
                if (Vector3.Distance(from, p) <= range) return p;
            }
            return Terrain.OnGround(from);
        }

        /// <summary>Where 'def' sends 'target' when aimed at 'point' (ActionDefinition.DestinationRange): there, or as far that way
        /// as it can.</summary>
        public Vector3 ClampDestination(ActionDefinition def, Unit target, Vector3 point)
        {
            float range = def.DestinationRange;
            if (FlatDistance(target.Position, point) <= range) return point;
            Vector3 dir = point - target.Position; dir.y = 0f; dir.Normalize();
            float height = Mathf.Max(target.Position.y, point.y);
            for (float d = range - 0.01f; d > 0f; d -= 0.25f)
            {
                Vector3 p = WalkablePointNear(Terrain.OnGround(TerrainMap.Level(target.Position + dir * d, height)));
                if (FlatDistance(target.Position, p) <= range) return p;
            }
            return target.Position;
        }

        /// <summary>A Move order's whole walk: through each of its waypoints, then to a free spot at its target, as one path.</summary>
        private bool PlanMove(Unit unit, UnitCommand cmd, List<Vector3> path)
        {
            path.Clear();
            Vector3 from = unit.Position;
            var leg = new List<Vector3>();
            if (cmd.Waypoints != null)
                foreach (var w in cmd.Waypoints)
                {
                    if (!PlanPath(unit, from, w, leg)) return false;
                    for (int i = path.Count == 0 ? 0 : 1; i < leg.Count; i++) path.Add(leg[i]);
                    from = leg[leg.Count - 1];
                }
            if (!PlanPath(unit, from, FreeSpotNear(unit, cmd.TargetPos, from, true), leg)) return false;
            for (int i = path.Count == 0 ? 0 : 1; i < leg.Count; i++) path.Add(leg[i]);
            return path.Count >= 2;
        }

        // ------------------------------------------------------------------ starting things

        /// <summary>A Wait order, shown to the player as Focus: back-to-back ones add up toward FocusDelay (see TickFocus).
        /// 'untilRested': with strain to shed it lasts until there is none (RestState), else for 'seconds'.</summary>
        private void StartWait(Unit unit, float seconds, bool stoppable = false, bool untilRested = false)
        {
            if (unit.Grapple != null) { Grapples.Hold(unit); return; }   // no focusing with someone in your grip
            for (int i = unit.Statuses.Count - 1; i >= 0; i--)
                if (i < unit.Statuses.Count && unit.Statuses[i].Has(StatusFlags.EndsOnFocus)) RemoveStatus(unit, unit.Statuses[i]);   // Focusing starts a staged follow-up over
            if (unit.FocusSince < 0f && CanFocus(unit))   // a Makina (or a unit that can't Focus) only waits: no Clear Mind
            {
                unit.FocusSince = Now;
                ApplyStatus(unit, new StatusEffect { Id = StatusIds.Focusing, SourceId = unit.Id, ExpiresAt = Now + FocusDelayOf(unit) }, unit);
            }
            unit.Waiting = true;
            unit.Idling = false;
            unit.StoppableWait = stoppable;
            unit.RemoveState<RestState>();
            float rest = untilRested ? RestSeconds(unit) : 0f;
            if (rest > 0f)
            {
                seconds = rest;
                unit.AddState(new RestState { By = Now + rest * 2f + FocusDelayOf(unit) });
            }
            unit.Phase = UnitPhase.Recovery;
            unit.PhaseEndsAt = Now + seconds;
            Emit(EventType.ActionStarted, unit.Id, null, new ActionStartedInfo { ActionId = "wait", Windup = 0f, Recovery = seconds });
        }

        /// <summary>
        /// An Idle order: stand still for 'seconds' without Focusing (it ends a run of Focus). Otherwise like a Wait: a hit
        /// hands the unit back at once.
        /// </summary>
        private void StartIdle(Unit unit, float seconds)
        {
            if (unit.Grapple != null) { Grapples.Hold(unit); return; }
            if (unit.FocusSince >= 0f) BreakFocus(unit, false);
            unit.Waiting = true;
            unit.Idling = true;
            unit.StoppableWait = false;
            unit.Phase = UnitPhase.Recovery;
            unit.PhaseEndsAt = Now + seconds;
            Emit(EventType.ActionStarted, unit.Id, null, new ActionStartedInfo { ActionId = "idle", Windup = 0f, Recovery = seconds });
        }

        /// <summary>Cut a recovery short: the unit is ready (and asked for orders) right now. Block uses it when the guard is hit.</summary>
        public void EndRecoveryNow(Unit u)
        {
            if (u.Phase != UnitPhase.Recovery) return;
            u.Waiting = false;
            u.Phase = UnitPhase.Ready;
            u.PhaseEndsAt = Now;
            Emit(EventType.UnitReady, u.Id, null);
            Triggers.Fire(new TriggerContext { Type = TriggerType.UnitReady, Sim = this, Subject = u });
        }
    }
}
