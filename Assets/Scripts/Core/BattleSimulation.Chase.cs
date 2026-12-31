using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Unravel, and out-of-range orders: chases.</summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ out-of-range orders

        /// <summary>Unravel: strain reset and a long stun that pierces stun immunity (a Heavy hit at max strain, or an over-max Praa's Truth).</summary>
        public void UnravelUnit(Unit target, Unit source)
        {
            if (target == null || !target.IsAlive) return;
            var unravel = new Unravelling { Target = target, Source = source };
            if (Hooks.UnravelPrevent.Run(this, unravel).Prevented) return;   // a rule stops it (Revl: EQUIPOSE instead)
            AddStrain(target, -target.Strain);   // assumption: Unravel resets strain
            Emit(EventType.Unravel, source != null ? source.Id : null, target.Id);
            if (target.SwayedFrom.HasValue) ChangeSides(target, target.SwayedFrom.Value);   // a Makina that went over (the Obliterator) goes back
            if (target.Slam != null) BreakAerialSlam(target, source);   // unravelled in mid-air: it drops what it carries, and falls
            float stun = UnravelStunSeconds * Hooks.UnravelScale.Run(this, unravel).Scale;   // rules make it shorter (Untethered To Sanity, unravel_resistance)
            unravel.Stun = stun;
            if (!Hooks.UnravelStun.Run(this, unravel).StunHandled) ApplyStun(target, stun, source, true, true);   // or take its place (Desecrate Your Being)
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

        /// <summary>Everything the other side has put on 'u' lasts 'seconds' longer: its timed statuses, a Guard Break, its stun.</summary>
        public void ExtendDebuffs(Unit u, float seconds, Unit source)
        {
            if (u == null || !u.IsAlive || seconds <= 0f) return;
            foreach (var s in u.Statuses.ToArray())
            {
                if (s.ExpiresAt >= UntimedStatus) continue;
                if (s.Id == StatusIds.GuardBroken) { BlockDownFor(u, s.ExpiresAt - Now + seconds); continue; }   // its Block's cooldown shown: it is its own
                var by = GetUnit(s.SourceId);
                if (by == null || by.Team == u.Team) continue;
                s.ExpiresAt += seconds;
                RefreshStatusTimer(u, s, by);
            }
            ExtendStun(u, seconds, source);
        }

        /// <summary>Does walking at the target put this right? What an order can't start for, and chases instead.</summary>
        public static bool ChaseMends(string reason) { return reason == "out of range" || reason == "no line of sight"; }

        /// <summary>
        /// Target out of reach (or out of a ranged ability's sight): walk the shortest path at it (re-pathed as it moves) and
        /// use the ability once it can be, or give up after Rules.MaxRangeWait. A melee unit that can't get there on foot goes at it on a Transcended Move.
        /// </summary>
        private bool StartChase(Unit unit, UnitCommand cmd, Unit target, out string reason)
        {
            reason = null;
            if (unit.IsRooted) { reason = "immobilized"; return false; }
            if (unit.CannotMove) { reason = "out of range"; return false; }   // it can't walk in: the target must be in reach
            if (unit.IsLifted) { reason = "in the air"; return false; }
            Hooks.WalkStarting.Run(this, unit);   // a chase is a new walk too (its re-paths aren't)
            if (!RepathChase(unit, target, cmd)) { reason = "no path"; return false; }
            if (unit.GetState<TranscendedMoveState>() != null) return true;   // on a Transcended Move at it
            unit.Chase = cmd;
            unit.ChaseUntil = Now + Rules.MaxRangeWait;
            Emit(EventType.QueuedActionChanged, unit.Id, target.Id, new QueuedActionInfo { ActionId = cmd.Action.Id });
            return true;
        }

        /// <summary>Up in the air or on the way down: lifted, hovering, in an aerial slam, falling or jumping.</summary>
        public bool Airborne(Unit t) { return t.IsLifted || t.FallLandAt >= 0f || t.IsJumping; }

        /// <summary>Flying (UnitDefinition.Flies) and up there now: it isn't about to come down.</summary>
        public bool HangsInAir(Unit t) { return t.IsFlyer && t.Position.y - Terrain.HeightAt(t.Position) > TerrainMap.LowLedge; }

        /// <summary>Where an airborne unit will come down (its fall's or jump's end, a slam's landing, else the ground under it).</summary>
        public Vector3 LandingPoint(Unit t)
        {
            if (t.FallLandAt >= 0f) return t.GlideTo;
            if (t.IsJumping) return t.JumpTo;
            if (t.Flight != null) return t.Flight.To;
            var carrier = GetUnit(t.SlammedById);
            if (carrier != null && carrier.Slam != null) return carrier.Slam.Path.Landing;
            if (t.Slam != null) return t.Slam.Path.CarrierStart;
            return Terrain.OnGround(t.Position);
        }

        /// <summary>Where a melee unit waits for an airborne target: ChaseStrikeFraction of its reach from the landing point, on its own side.</summary>
        private Vector3 LandingWaitSpot(Unit u, ActionDefinition def, Unit target)
        {
            Vector3 land = LandingPoint(target);
            float dist = Mathf.Max(u.ActionStat(def, ActionStat.Range) * Rules.ChaseStrikeFraction, u.BodyRadius + target.BodyRadius + StandingGap);
            Vector3 d = u.Position - land; d.y = 0f;
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
            Vector3 spot = Terrain.OnGround(land + d * dist);
            return FreeSpotNear(u, spot, u.Position, true);
        }

        /// <summary>
        /// Walk (again) toward the chase's target: straight at it, or, while it is up in the air or coming down (lifted,
        /// hovering, falling, in a slam), to a spot ChaseStrikeFraction of the strike's reach from where it will land, to wait
        /// there and strike once it is down and in reach (TickOutOfRangeOrders keeps checking).
        /// A target in the air on a Transcended Move is left to land first. One that can't be reached on foot (on a ledge, flying): a
        /// melee unit goes at it on a Transcended Move of its own, if it can; anyone else goes as near as it gets.
        /// </summary>
        private bool RepathChase(Unit unit, Unit target, UnitCommand cmd)
        {
            var def = cmd.Action;
            var path = new List<Vector3> { unit.Position, unit.Position };
            if (!unit.PlayerOrdered && unit.Phase == UnitPhase.Moving && TranscendedMoves.Takes(unit, cmd)) return true;   // an AI's, in range to get there sooner that way
            if (target.Flight == null && !WalksInReach(unit, target, def, path))
            {
                string why;
                if (!def.IsRanged && TranscendedMoves.At(unit, target, cmd, out why)) return true;
                if (path.Count < 2 && !terrainPaths.TryApproach(unit.Position, target.Position, path)) return false;
            }
            StartMove(unit, path, MoveRamp, unit.Move != null ? unit.Move.RampFrom : -1f);   // the same chase: its speed goes on building up, not again from the start
            unit.ChaseRepathAt = Now + ChaseRepathSeconds;
            return true;
        }

        /// <summary>Can 'unit' get 'target' in reach of 'def' on foot? 'path': its way there (empty: there is none).</summary>
        public bool WalksInReach(Unit unit, Unit target, ActionDefinition def, List<Vector3> path)
        {
            bool flying = HangsInAir(target);
            Vector3 to = flying || Airborne(target) ? LandingWaitSpot(unit, def, target) : target.Position;
            if (!PlanPath(unit, unit.Position, to, path)) { path.Clear(); return false; }
            return !flying || Vector3.Distance(to, target.Position) <= unit.ActionStat(def, ActionStat.Range);
        }

        internal void ClearChase(Unit u)
        {
            if (u.Chase == null) return;
            u.Chase = null;
            Emit(EventType.QueuedActionChanged, u.Id, null, new QueuedActionInfo());
        }

        /// <summary>Give up a chase: stop where the unit is and hand it back for orders.</summary>
        private void StopChase(Unit u, string reason)
        {
            ClearChase(u);
            Emit(EventType.ActionInterrupted, u.Id, null, new InterruptInfo { Reason = reason });
            if (u.Phase == UnitPhase.Moving) EndMove(u);
        }

        /// <summary>Stop a walk on the spot without handing the unit back (it is about to start an action).</summary>
        internal void HaltWalk(Unit u)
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
                if (u.Chase == null || !u.IsAlive || IsGliding(u) || u.IsJumping) continue;   // mid-air: no stopping to strike or re-planning
                string reason;
                var cmd = u.Chase;
                var target = GetUnit(cmd.TargetUnitId);
                if (u.Phase != UnitPhase.Moving) { ClearChase(u); continue; }   // something else stopped the walk
                if (target == null || !target.IsAlive || !IsTargetableBy(target, u)) { StopChase(u, "target lost"); continue; }
                if (Airborne(target)) u.ChaseUntil = Mathf.Max(u.ChaseUntil, Now + 1f);   // waiting for it to come down isn't giving up
                if (Now >= u.ChaseUntil) { StopChase(u, "never came in range"); continue; }
                if (CanUse(u, cmd.Action, target, out reason))
                {
                    var behavior = ActionBehaviors.Get(cmd.Action.BehaviorId);
                    if (cmd.Action.Targeting == TargetType.Position) cmd.TargetPos = target.Position;   // aimed at its feet, wherever it has gone
                    if (!InAimRange(u, cmd.Action, u.Position, cmd.TargetPos)) reason = "out of range";
                    else if (behavior.CanStart(this, u, cmd, out reason))   // in reach: strike at once
                    {
                        ClearChase(u);
                        HaltWalk(u);
                        StartAction(u, cmd, behavior);
                        continue;
                    }
                }
                if (!ChaseMends(reason)) { StopChase(u, reason); continue; }
                if (Now >= u.ChaseRepathAt && !RepathChase(u, target, cmd)) StopChase(u, "no path");
            }
        }
    }
}
