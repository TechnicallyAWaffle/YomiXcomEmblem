using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Charge abilities, movement helpers for behaviors, and the Mesmerize counter.</summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ charge abilities

        /// <summary>
        /// A charge ability (ActionDefinition.IsCharge): pay its costs and start charging. From here the unit can only keep
        /// charging (ContinueCharge), walk on charging (a Move, at ChargeMoveSpeedMultiplier of its speed, until the walk ends)
        /// or release it (ReleaseCharge, which picks the target); it is asked at once and then every time its ContinueCharge
        /// or walk runs out. Charging drains the definition's per-second resources and breaks on any damage.
        /// </summary>
        private void StartCharge(Unit unit, UnitCommand cmd, ActionBehavior behavior)
        {
            var def = cmd.Action;
            unit.Waiting = false;
            BreakLinks(unit);   // charging is using an ability
            BreakFollowups(unit, def);
            PayCosts(unit, def, behavior, null);
            unit.ActiveAction = new ActionInstance { Actor = unit, Definition = def, Behavior = behavior, StartedAt = Now, ResolveAt = float.MaxValue, ChargeSince = Now };
            unit.Phase = UnitPhase.Charging;
            unit.PhaseEndsAt = float.MaxValue;
            unit.ChargeDecisionAt = Now;
            unit.LastActionId = def.Id;
            unit.LastActionTargetId = null;
            Emit(EventType.ChargeStarted, unit.Id, null, new ChargeInfo { ActionId = def.Id, MaxSeconds = def.MaxChargeSeconds / unit.EffectiveActionSpeed() });   // at the speed it has now
        }

        /// <summary>The reach 'def' has for 'u' right now: its Range, scaled by how far 'u''s charge of it has come
        /// (ActionBehavior.ChargeRangeScale: Howling End's grows as it charges). The aiming markers show this.</summary>
        public float ReachNow(Unit u, ActionDefinition def)
        {
            float r = u.ActionStat(def, ActionStat.Range);
            if (u.Phase == UnitPhase.Charging && u.ActiveAction != null && u.ActiveAction.Definition == def)
                r *= ActionBehaviors.Get(def.BehaviorId).ChargeRangeScale(def, ChargeLevel(u));
            return r;
        }

        /// <summary>0..1: how far a charging unit is toward full power. A charge builds at its user's action speed (x1.5: full in
        /// two thirds of MaxChargeSeconds); a change of speed mid-charge changes how fast the rest builds (HandleSpeedChange).</summary>
        public float ChargeLevel(Unit unit)
        {
            if (unit.Phase != UnitPhase.Charging || unit.ActiveAction == null) return 0f;
            var def = unit.ActiveAction.Definition;
            return def.MaxChargeSeconds > 0f ? Mathf.Clamp01(ChargeSeconds(unit, unit.EffectiveActionSpeed()) / def.MaxChargeSeconds) : 1f;
        }

        /// <summary>Charge-seconds a charging unit has built so far, the time since its speed last changed counted at 'speed'.</summary>
        private float ChargeSeconds(Unit unit, float speed)
        {
            var a = unit.ActiveAction;
            return a.ChargeBanked + Mathf.Max(0f, Now - a.ChargeSince) * speed;
        }

        /// <summary>When a charging unit's charge is full at its speed now (Now if it already is).</summary>
        private float ChargeFullAt(Unit unit)
        {
            float speed = unit.EffectiveActionSpeed();
            return Now + Mathf.Max(0f, unit.ActiveAction.Definition.MaxChargeSeconds - ChargeSeconds(unit, speed)) / speed;
        }

        internal bool ReleaseCharge(Unit unit, UnitCommand cmd, out string reason)
        {
            reason = null;
            var charged = unit.ActiveAction;
            if (charged == null) { reason = "not charging"; return false; }
            var def = charged.Definition;
            var release = def.Targeting == TargetType.Position ? UnitCommand.UseActionAt(unit.Id, def, cmd.TargetPos)
                                                               : UnitCommand.UseAction(unit.Id, def, cmd.TargetUnitId ?? unit.Id);
            if (def.Targeting == TargetType.Enemy || def.Targeting == TargetType.Ally || def.Targeting == TargetType.AnyUnit)
            {
                if (!CanUse(unit, def, GetUnit(release.TargetUnitId), out reason, false)) return false;   // already paid for
            }
            else if (def.Targeting == TargetType.Position && def.Shape != AreaShape.Line && Vector3.Distance(unit.Position, cmd.TargetPos) > unit.ActionStat(def, ActionStat.Range))
            {
                reason = "out of range"; return false;
            }
            float level = ChargeLevel(unit);
            unit.ActiveAction = null;
            unit.Phase = UnitPhase.Ready;
            StartAction(unit, release, charged.Behavior, WindupOf(unit, def), level);
            return true;
        }

        /// <summary>Charging units drain their charge resources (in RateTicks steps, like strain recovery).</summary>
        private void TickCharges()
        {
            if (tick % RateTicks != 0) return;
            float step = RateTicks * TickLength;
            foreach (var u in State.Units)
            {
                if (!u.IsAlive || u.Phase != UnitPhase.Charging || u.ActiveAction == null) continue;
                var def = u.ActiveAction.Definition;
                if (def.ChargeStrainPerSecond > 0f) AddStrain(u, def.ChargeStrainPerSecond * step);
                if (def.ChargeHealthPerSecond > 0f)
                {
                    float drain = def.ChargeHealthPerSecond * step;
                    u.Health -= drain;
                    Emit(EventType.Damage, u.Id, u.Id, new DamageInfo { ActionId = def.Id, Amount = drain, Impact = ImpactType.Light, RemainingHealth = u.Health });
                }
            }
        }

        // ------------------------------------------------------------------ helpers for movement abilities

        /// <summary>Slide a unit to 'to' over 'duration' (Phantom Strike, Mesmerize's blink). Can't start anything until it lands.
        /// phaseFrom: for a move that passes through walls (Phantom Strike), the point a crowded landing spot is searched
        /// from instead of the unit, so the search stays on the far side. arc: a bound through the air, this high at its peak
        /// (shown by the views; the simulation keeps it on the ground).</summary>
        public void SlideUnitTo(Unit unit, Vector3 to, float duration, Vector3? phaseFrom = null, float arc = 0f)
        {
            if (!unit.IsAlive || (to - unit.Position).sqrMagnitude <= 1e-4f) return;
            Relocate(unit, to, duration, false, null, phaseFrom, false, arc);
        }

        /// <summary>A dash toward 'desired' that phases through walls and cover (PhaseLanding), over 'duration'.</summary>
        public void PhaseDashTo(Unit unit, Vector3 desired, float duration, float arc = 0f)
        {
            Vector3 landing = PhaseLanding(unit.Position, desired);
            SlideUnitTo(unit, landing, duration, landing, arc);
        }

        /// <summary>A dash up to 'target' that phases through walls and cover (Phantom Strike's way): it lands at arm's length on
        /// the side it comes from, on the target's side of anything in between. Returns where it lands.</summary>
        public Vector3 PhaseDashBeside(Unit unit, Unit target, float duration)
        {
            Vector3 d = unit.Position - target.Position; d.y = 0f;
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.back;
            Vector3 landed = Paths.ClampDash(target.Position, target.Position + d * (unit.BodyRadius + target.BodyRadius + 0.3f));   // from the target out
            SlideUnitTo(unit, landed, duration, target.Position);
            FollowDuringGlide(unit, target);
            return landed;
        }

        /// <summary>
        /// The dash 'unit' just started ends beside 'target': keep it so while it flies (AdvanceGlides re-aims it at where
        /// 'target' is now, on the same side, at the same distance), so a target on the move is still caught. Any other
        /// relocation of 'unit' ends it.
        /// </summary>
        public void FollowDuringGlide(Unit unit, Unit target)
        {
            if (unit == null || target == null || target == unit || !IsGliding(unit)) return;
            unit.GlideFollowId = target.Id;
            unit.GlideFollowOffset = unit.GlideTo - target.Position;
            unit.GlideFollowOffset.y = 0f;
        }

        /// <summary>Shove a unit to 'to' over 'duration', as a push does (forced: off a ledge it falls; a jump is broken). Charge's drag.
        /// height: how high a unit that flies ends up (none: what its direction from 'source' makes it, FlightSystem).</summary>
        public void PushUnit(Unit unit, Vector3 to, float duration, Unit source, float? height = null)
        {
            if (unit == null || !unit.IsAlive) return;
            bool climbs = unit.IsFlyer && height.HasValue && Mathf.Abs(height.Value - unit.Position.y) > 0.05f;
            if (!climbs && (to - unit.Position).sqrMagnitude <= 1e-4f) return;
            Relocate(unit, to, duration, true, source, null, false, 0f, height);
        }


        /// <summary>Break a unit's windup or charge, if it has one (Stutter). True if something was interrupted.</summary>
        public bool InterruptUnit(Unit unit, string reason)
        {
            if (unit == null || !unit.IsAlive || unit.ActiveAction == null || unit.IsUnstoppable) return false;
            if (unit.Phase != UnitPhase.Windup && unit.Phase != UnitPhase.Charging) return false;
            Interrupt(unit, reason);
            return true;
        }

        public const float MesmerBlinkSeconds = 0.06f;

        /// <summary>
        /// Mesmerize's counter: drop whatever the unit was doing, blink next to the attacker and line up 'strikes' rapid
        /// strikes at it. Each strike is its own order (the AI always continues; a player can stop after any), and any
        /// other order ends the counter.
        /// </summary>
        public void StartMesmerCounter(Unit unit, Unit attacker, ActionDefinition strike, int strikes)
        {
            if (!unit.IsAlive || attacker == null || !attacker.IsAlive || strike == null || unit.AnyState(s => s.BlocksMesmerCounter)) return;
            if (unit.Phase == UnitPhase.Windup || unit.Phase == UnitPhase.Charging) Interrupt(unit, "mesmerize", false);
            HaltWalk(unit);
            ClearChase(unit);
            unit.Waiting = false;
            unit.Phase = UnitPhase.Ready;
            unit.PhaseEndsAt = Now;
            EndMesmer(unit);
            unit.AddState(new MesmerState { TargetId = attacker.Id, Strike = strike, StrikesLeft = strikes });
            Vector3 away = unit.Position - attacker.Position; away.y = 0f;
            away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.forward;
            SlideUnitTo(unit, attacker.Position + away * (unit.BodyRadius + attacker.BodyRadius + 0.3f), MesmerBlinkSeconds);
            Emit(EventType.UnitReady, unit.Id, null);
        }

        /// <summary>The player chose to stop a Mesmerize counter early.</summary>
        public void CancelMesmer(string unitId)
        {
            Recording(BattleCall.Unit(BattleCallKind.CancelMesmer, unitId));
            try
            {
            var u = GetUnit(unitId);
            if (u != null) EndMesmer(u);
            }
            finally { EndRecording(); }
        }

        /// <summary>A Mesmerize counter is over (stopped, another order given, or its target gone).</summary>
        private static void EndMesmer(Unit u) { u.RemoveState<MesmerState>(); }
    }
}
