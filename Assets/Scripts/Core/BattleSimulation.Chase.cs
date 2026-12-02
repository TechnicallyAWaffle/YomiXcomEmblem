using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Unravel, and out-of-range orders: melee chases and queued ranged shots.</summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ out-of-range orders

        /// <summary>Melee, target out of reach: walk the shortest path at it (re-pathed as it moves) and strike once in range.</summary>
        /// <summary>Unravel: strain reset and a long stun that pierces stun immunity (a Heavy hit at max strain, or an over-max Praa's Truth).</summary>
        public void UnravelUnit(Unit target, Unit source)
        {
            if (target == null || !target.IsAlive) return;
            if (target.Passives.Contains(DeliveranceParts.SingleMindedPerfection) && CastEquipose(target)) return;   // Revl never Unravels: EQUIPOSE instead
            AddStrain(target, -target.Strain);   // assumption: Unravel resets strain
            Emit(EventType.Unravel, source != null ? source.Id : null, target.Id);
            if (target.SwayedFrom.HasValue) ChangeSides(target, target.SwayedFrom.Value);   // a Makina that went over (the Obliterator) goes back
            if (target.Slam != null) BreakAerialSlam(target, source);   // unravelled in mid-air: it drops what it carries, and falls
            float stun = UnravelStunSeconds * EtchingTraits.UnravelStunScale(target);   // Untethered To Sanity: shorter
            // Desecrate Your Being: health and a damage surge, not a stun.
            if (!EtchingTraits.Desecrate(this, target, stun)) ApplyStun(target, stun, source, true, true);
            BlowStormAway(target, stun);   // its storm (Mnemonic Storm) is gone for the stun
            Triggers.Fire(new TriggerContext { Type = TriggerType.Unraveled, Sim = this, Subject = target, Other = source, Amount = stun });   // Splinters
        }

        /// <summary>
        /// Lengthen the stun 'u' is in by 'seconds' (Splinters on an Unravel): it pierces immunity as the Unravel's does. Nothing
        /// happens to a unit that isn't stunned (Desecrate Your Being took its Unravel's stun away).
        /// </summary>
        public void ExtendStun(Unit u, float seconds, Unit source)
        {
            if (u == null || !u.IsAlive || u.Phase != UnitPhase.Stunned || seconds <= 0f) return;
            ApplyStun(u, Mathf.Max(0f, u.PhaseEndsAt - Now) + seconds, source, true, true);
        }

        private bool StartChase(Unit unit, UnitCommand cmd, Unit target, out string reason)
        {
            reason = null;
            if (unit.IsRooted) { reason = "immobilized"; return false; }
            if (unit.CannotMove) { reason = "out of range"; return false; }   // it can't walk in: the target must be in reach
            if (unit.IsLifted) { reason = "in the air"; return false; }
            ClearQueued(unit, null);   // committing to an ability overrides a queued ranged one
            EtchingTraits.BeginMarch(this, unit);   // a chase is a new walk too (its re-paths aren't)
            if (!RepathChase(unit, target, cmd.Action)) { reason = "no path"; return false; }
            unit.Chase = cmd;
            unit.ChaseUntil = Now + MaxRangeWait;
            Emit(EventType.QueuedActionChanged, unit.Id, target.Id, new QueuedActionInfo { ActionId = cmd.Action.Id, Chase = true });
            return true;
        }

        /// <summary>Up in the air or on the way down: lifted, hovering, in an aerial slam, falling or jumping.</summary>
        public bool Airborne(Unit t) { return t.IsLifted || t.FallLandAt >= 0f || t.IsJumping; }

        /// <summary>Where an airborne unit will come down (its fall's or jump's end, a slam's landing, else the ground under it).</summary>
        public Vector3 LandingPoint(Unit t)
        {
            if (t.FallLandAt >= 0f) return t.GlideTo;
            if (t.IsJumping) return t.JumpTo;
            var carrier = GetUnit(t.SlammedById);
            if (carrier != null && carrier.Slam != null) return carrier.Slam.Path.Landing;
            if (t.Slam != null) return t.Slam.Path.CarrierStart;
            return Terrain.OnGround(t.Position);
        }

        /// <summary>Where a melee unit waits for an airborne target: ChaseStrikeFraction of its reach from the landing point, on its own side.</summary>
        private Vector3 LandingWaitSpot(Unit u, ActionDefinition def, Unit target)
        {
            Vector3 land = LandingPoint(target);
            float dist = Mathf.Max(u.ActionStat(def, ActionStat.Range) * ChaseStrikeFraction, u.BodyRadius + target.BodyRadius + StandingGap);
            Vector3 d = u.Position - land; d.y = 0f;
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
            Vector3 spot = Terrain.OnGround(land + d * dist);
            return FreeSpotNear(u, spot, u.Position, true);
        }

        /// <summary>A chase only strikes once inside this fraction of the ability's range, so a target stepping back doesn't
        /// leave it swinging at the edge (never closer than the two bodies allow). Abilities that close the distance themselves
        /// (ActionBehavior.ClosesDistance: Phantom Strike) go as soon as the target is in range.</summary>
        public float ChaseStrikeFraction = 0.25f;

        private bool ChaseCloseEnough(Unit u, ActionDefinition def, Unit target)
        {
            if (ActionBehaviors.Get(def.BehaviorId).ClosesDistance) return true;   // CanUse already found it in range
            float range = u.ActionStat(def, ActionStat.Range);
            float close = Mathf.Min(range, Mathf.Max(range * ChaseStrikeFraction, u.BodyRadius + target.BodyRadius + 0.15f));
            if (Vector3.Distance(u.Position, target.Position) <= close) return true;
            return u.Move == null || u.Move.NextIndex >= u.Move.Path.Count;   // can't get any closer on this path: strike from here
        }

        /// <summary>
        /// Walk (again) toward the chase's target: straight at it, or, while it is up in the air or coming down (lifted,
        /// hovering, falling, in a slam), to a spot ChaseStrikeFraction of the strike's reach from where it will land, to wait
        /// there and strike once it is down and in reach (TickOutOfRangeOrders keeps checking).
        /// </summary>
        private bool RepathChase(Unit unit, Unit target, ActionDefinition def)
        {
            var path = new List<Vector3>();
            Vector3 to = Airborne(target) ? LandingWaitSpot(unit, def, target) : target.Position;
            if (!PlanPath(unit, unit.Position, to, path)) return false;
            StartMove(unit, path);
            unit.ChaseRepathAt = Now + ChaseRepathSeconds;
            return true;
        }

        /// <summary>Ranged, target out of range: a standing order. The unit stays free to move or wait (moving doesn't drop it,
        /// using another ability replaces it) and fires the moment the target is in range.</summary>
        private void QueueRanged(Unit unit, UnitCommand cmd, Unit target)
        {
            unit.Queued = cmd;
            unit.QueuedUntil = Now + MaxRangeWait;
            Emit(EventType.QueuedActionChanged, unit.Id, target.Id, new QueuedActionInfo { ActionId = cmd.Action.Id });
        }

        private void ClearQueued(Unit u, string reason)
        {
            if (u.Queued == null) return;
            u.Queued = null;
            Emit(EventType.QueuedActionChanged, u.Id, null, new QueuedActionInfo());
            if (reason != null) Emit(EventType.ActionInterrupted, u.Id, null, new InterruptInfo { Reason = reason });
        }

        private void ClearChase(Unit u)
        {
            if (u.Chase == null) return;
            u.Chase = null;
            Emit(EventType.QueuedActionChanged, u.Id, null, new QueuedActionInfo { Chase = true });
        }

        /// <summary>Give up a chase: stop where the unit is and hand it back for orders.</summary>
        private void StopChase(Unit u, string reason)
        {
            ClearChase(u);
            Emit(EventType.ActionInterrupted, u.Id, null, new InterruptInfo { Reason = reason });
            if (u.Phase == UnitPhase.Moving) EndMove(u);
        }

        /// <summary>Stop a walk on the spot without handing the unit back (it is about to start an action).</summary>
        private void HaltWalk(Unit u)
        {
            if (!IsWalking(u)) return;
            if (u.IsJumping) { u.Position = u.JumpTo; u.JumpEnd = -1f; }   // finish the jump rather than stop in mid-air
            u.Move = null;
            if (u.Phase == UnitPhase.Charging) u.ChargeDecisionAt = Now;   // still charging, stopped
            else u.Phase = UnitPhase.Ready;
            Emit(EventType.MoveEnded, u.Id, null, new MoveEndedInfo { Position = u.Position });
            SettleOutOfBodies(u);
        }

        private void TickOutOfRangeOrders()
        {
            foreach (var u in State.Units)
            {
                if (!u.IsAlive || IsGliding(u) || u.IsJumping) continue;   // mid-air: no stopping to strike or re-planning
                string reason;
                if (u.Chase != null)
                {
                    var cmd = u.Chase;
                    var target = GetUnit(cmd.TargetUnitId);
                    if (u.Phase != UnitPhase.Moving) { ClearChase(u); continue; }   // something else stopped the walk
                    if (target == null || !target.IsAlive || !IsTargetableBy(target, u)) { StopChase(u, "target lost"); continue; }
                    if (Airborne(target)) u.ChaseUntil = Mathf.Max(u.ChaseUntil, Now + 1f);   // waiting for it to come down isn't giving up
                    if (Now >= u.ChaseUntil) { StopChase(u, "never came in range"); continue; }
                    if (CanUse(u, cmd.Action, target, out reason))
                    {
                        var behavior = ActionBehaviors.Get(cmd.Action.BehaviorId);
                        if (!ChaseCloseEnough(u, cmd.Action, target)) reason = "out of range";   // in reach, but keep closing in
                        else if (behavior.CanStart(this, u, cmd, out reason))
                        {
                            ClearChase(u);
                            HaltWalk(u);
                            StartAction(u, cmd, behavior);
                            continue;
                        }
                    }
                    if (reason != "out of range") { StopChase(u, reason); continue; }
                    if (Now >= u.ChaseRepathAt && !RepathChase(u, target, cmd.Action)) StopChase(u, "no path");
                    continue;
                }
                if (u.Queued != null)
                {
                    var cmd = u.Queued;
                    var target = GetUnit(cmd.TargetUnitId);
                    if (target == null || !target.IsAlive || !IsTargetableBy(target, u)) { ClearQueued(u, "target lost"); continue; }
                    if (Now >= u.QueuedUntil) { ClearQueued(u, "never came in range"); continue; }
                    bool free = u.Phase == UnitPhase.Ready || u.Phase == UnitPhase.Moving || (u.Phase == UnitPhase.Recovery && u.Waiting);
                    if (!free || !CanUse(u, cmd.Action, target, out reason)) continue;   // busy, or still out of reach: keep it
                    var behavior = ActionBehaviors.Get(cmd.Action.BehaviorId);
                    if (!behavior.CanStart(this, u, cmd, out reason)) continue;
                    u.Queued = null;
                    Emit(EventType.QueuedActionChanged, u.Id, null, new QueuedActionInfo());
                    HaltWalk(u);
                    u.Waiting = false;
                    StartAction(u, cmd, behavior);
                }
            }
        }
    }
}
