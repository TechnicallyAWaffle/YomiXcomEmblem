using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Grapples, owned by the battle (BattleSimulation.Grapples): Subjugate's grab (holding, headbutting, carrying and
    /// throwing) and Grasp and Impel's hold of an ally. The holder has a GrappleState, the held unit a HeldState.
    /// </summary>
    public sealed class GrappleSystem
    {
        /// <summary>ActionInstance.Tag of Subjugate's throw (the same action, second stage).</summary>
        public const string ThrowTag = "subjugate_throw";

        private const float TickLength = BattleSimulation.TickLength;
        private readonly BattleSimulation sim;
        private BattleRules Rules { get { return sim.Rules; } }

        internal GrappleSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>How far in front of the grappler the held unit is carried.</summary>
        public static float CarryOffset(Unit holder, Unit held) { return holder.BodyRadius + held.BodyRadius + 0.1f; }

        /// <summary>
        /// Subjugate's grab landed and stunned 'target': 'unit' holds it (stun immune, "grappling") and carries it in front
        /// of itself until the stun runs out or it lets go (ReleaseGrapple), then throws it. Meanwhile the unit can only move
        /// or keep headbutting: it is asked for orders after every headbutt (see Tick, Hold).
        /// </summary>
        public void Start(Unit unit, Unit target, ActionDefinition def)
        {
            if (!unit.IsAlive || !target.IsAlive || unit.Grapple != null || target.Phase != UnitPhase.Stunned || target.IsHeldAloft || target.FallLandAt >= 0f || !sim.CanDisplace(target, unit)) return;
            if (target.HeldById != null) ReleaseHeld(target);   // taken out of someone else's grip
            if (target.Grapple != null) End(target);            // and it lets go of whoever it was holding
            target.GlideEnd = -1f;                              // a shove in progress stops here
            Vector3 facing = target.Position - unit.Position; facing.y = 0f;
            unit.AddState(new GrappleState
            {
                TargetId = target.Id, Definition = def, NextHeadbuttAt = sim.Now + Rules.Grapples.HeadbuttSeconds, EndsAt = target.PhaseEndsAt,
                Facing = facing.sqrMagnitude > 1e-6f ? facing.normalized : Vector3.forward,
            });
            target.AddState(new HeldState { HolderId = unit.Id });
            sim.ApplyStatus(unit, new StatusEffect { Id = StatusIds.Grappling, SourceId = unit.Id, ExpiresAt = float.MaxValue, Flags = StatusFlags.StunImmune }, unit);
            sim.ApplyStatus(target, new StatusEffect { Id = StatusIds.Grappled, SourceId = unit.Id, ExpiresAt = float.MaxValue  }, unit);
            PlaceHeld(unit, target);
            sim.Emit(EventType.Carry, unit.Id, target.Id, new CarryInfo { Carrying = true, Offset = CarryOffset(unit, target), Position = target.Position });
            Hold(unit);
        }

        /// <summary>
        /// Grasp and Impel's hold: 'unit' holds 'ally' (no stun: it is locked out of acting instead, HeldState.Locked) for up
        /// to 'seconds', carrying it in front of itself once it arrives (a pull may still be bringing it in), and can only
        /// move or throw it meanwhile, asked for orders every Grapples.HeadbuttSeconds (no headbutts: its behavior has none).
        /// The throw is its behavior's GrappleThrow ability. Out of time, it throws as a grab does.
        /// </summary>
        public void StartHold(Unit unit, Unit ally, ActionDefinition def, float seconds)
        {
            if (!unit.IsAlive || !ally.IsAlive || unit.Grapple != null || ally == unit || ally.IsHeldAloft || ally.FallLandAt >= 0f) return;
            if (ally.HeldById != null) ReleaseHeld(ally);
            if (ally.Grapple != null) End(ally);
            if (ally.Phase == UnitPhase.Windup || ally.Phase == UnitPhase.Charging) sim.Interrupt(ally, "grasped", false);
            if (ally.Phase == UnitPhase.Channeling) sim.EndChannel(ally, "grasped", false);
            if (ally.Phase == UnitPhase.Moving) sim.HaltWalk(ally);
            sim.ClearChase(ally);
            Vector3 facing = ally.Position - unit.Position; facing.y = 0f;
            float now = sim.Now;
            unit.AddState(new GrappleState
            {
                TargetId = ally.Id, Definition = def, NextHeadbuttAt = now + Rules.Grapples.HeadbuttSeconds, EndsAt = now + Mathf.Max(TickLength, seconds),
                Facing = facing.sqrMagnitude > 1e-6f ? facing.normalized : Vector3.forward,
            });
            ally.AddState(new HeldState { HolderId = unit.Id, Locked = true });
            LockHeld(ally);
            sim.ApplyStatus(unit, new StatusEffect { Id = StatusIds.Grappling, SourceId = unit.Id, ExpiresAt = float.MaxValue }, unit);
            sim.ApplyStatus(ally, new StatusEffect { Id = StatusIds.Grappled, SourceId = unit.Id, ExpiresAt = float.MaxValue }, unit);
            sim.Emit(EventType.Carry, unit.Id, ally.Id, new CarryInfo { Carrying = true, Offset = CarryOffset(unit, ally), Position = ally.Position });
            Hold(unit);
        }

        /// <summary>A held ally does nothing: it recovers for as long as it is held (End frees it).</summary>
        private static void LockHeld(Unit ally)
        {
            ally.Phase = UnitPhase.Recovery;
            ally.PhaseEndsAt = float.MaxValue;
            ally.Waiting = false;
        }

        /// <summary>What the unit holding someone would throw them with (its behavior's GrappleThrow), or null.</summary>
        public ActionDefinition ThrowActionOf(Unit unit)
        {
            var g = unit != null ? unit.Grapple : null;
            return g != null ? ActionBehaviors.Get(g.Definition.BehaviorId).GrappleThrow(g.Definition) : null;
        }

        /// <summary>How far a throw by 'unit' sends who it holds: a throw ability's Range, else Grapples.ThrowDistance.</summary>
        public float ThrowReach(Unit unit)
        {
            var g = unit != null ? unit.Grapple : null;
            var t = ThrowActionOf(unit);
            return g != null && t != null && t != g.Definition ? unit.ActionStat(t, ActionStat.Range) : Rules.Grapples.ThrowDistance;
        }

        /// <summary>Does the unit holding someone headbutt them while it holds (Subjugate), rather than just hold (Grasp)?</summary>
        public bool HoldHeadbutts(Unit unit)
        {
            var g = unit != null ? unit.Grapple : null;
            return g != null && ActionBehaviors.Get(g.Definition.BehaviorId).GrappleHeadbutt(g.Definition) != null;
        }

        /// <summary>Keep holding: stand and headbutt, asked for orders again right after the next headbutt.</summary>
        internal void Hold(Unit unit)
        {
            var g = unit.Grapple;
            if (g == null || g.Throwing) return;
            unit.Waiting = false;
            unit.Phase = UnitPhase.Recovery;
            unit.PhaseEndsAt = Mathf.Max(sim.Now + TickLength, Mathf.Min(g.NextHeadbuttAt, g.EndsAt));
        }

        /// <summary>Let go into the throw: its windup starts now (the held unit stays stunned through it). 'aim': throw toward
        /// that point (the held unit swings round to that side), else the way the holder faces.</summary>
        internal void StartThrow(Unit unit, Vector3? aim = null)
        {
            var g = unit.Grapple;
            var held = g != null ? sim.GetUnit(g.TargetId) : null;
            if (g == null || g.Throwing || held == null) return;
            sim.HaltWalk(unit);
            if (aim.HasValue)
            {
                Vector3 d = aim.Value - unit.Position; d.y = 0f;
                if (d.sqrMagnitude > 1e-4f) { g.Facing = d.normalized; PlaceHeld(unit, held); }
            }
            g.Throwing = true;
            g.AwaitingThrow = false;
            unit.Waiting = false;
            // The throw: the grab itself again (Subjugate), or an ability of its own (Grasp and Impel's Impel), with its windup.
            var def = ActionBehaviors.Get(g.Definition.BehaviorId).GrappleThrow(g.Definition) ?? g.Definition;
            float now = sim.Now;
            float speed = unit.EffectiveActionSpeed(), windup = (def != g.Definition ? unit.ActionStat(def, ActionStat.Windup) : Rules.Grapples.ThrowWindup) / speed;
            var inst = new ActionInstance
            {
                Actor = unit, Definition = def, Behavior = ActionBehaviors.Get(def.BehaviorId), TargetUnitId = held.Id, TargetPos = held.Position,
                StartedAt = now, ResolveAt = now + windup, Tag = ThrowTag,
            };
            unit.ActiveAction = inst;
            unit.Phase = UnitPhase.Windup;
            unit.PhaseEndsAt = inst.ResolveAt;
            if (held.Team != unit.Team) sim.ApplyStun(held, windup + BattleSimulation.DisplaceDuration, unit, true);   // an ally held is locked out already
            sim.Emit(EventType.ActionStarted, unit.Id, held.Id, new ActionStartedInfo { ActionId = def.Id, Windup = windup, Recovery = unit.ActionStat(def, ActionStat.Recovery) / speed, TargetPos = held.Position,
                Range = unit.RangeOf(def), Radius = unit.ActionStat(def, ActionStat.AreaRadius) });
            sim.Triggers.Fire(new TriggerContext { Type = TriggerType.ActionStarted, Sim = sim, Subject = unit, Action = def });
        }

        /// <summary>Stop holding (the throw went off, or the hold broke): both statuses come off and the held unit is put down.
        /// A unit that was only holding (not throwing) is handed back for orders.</summary>
        public void End(Unit unit)
        {
            var g = unit.Grapple;
            if (g == null) return;
            unit.RemoveState(g);
            sim.RemoveStatus(unit, StatusIds.Grappling);
            var held = sim.GetUnit(g.TargetId);
            if (held != null)
            {
                var hs = held.GetState<HeldState>();
                if (hs != null && hs.Locked && held.IsAlive && held.Phase == UnitPhase.Recovery) held.PhaseEndsAt = sim.Now;   // free to act again
                held.RemoveState<HeldState>();
                if (held.HasStatus(StatusIds.Grappled)) sim.RemoveStatus(held, StatusIds.Grappled);
                sim.Emit(EventType.Carry, unit.Id, held.Id, new CarryInfo { Carrying = false, Position = held.Position });
            }
            if (!g.Throwing && unit.IsAlive && unit.Phase == UnitPhase.Recovery) sim.EndRecoveryNow(unit);
        }

        /// <summary>Stop holding, with no throw to follow: the held unit stays where it was carried, out of anyone's body.</summary>
        public void PutDown(Unit unit)
        {
            var held = unit.Grapple != null ? sim.GetUnit(unit.Grapple.TargetId) : null;
            End(unit);
            if (held != null) sim.SettleArrival(held);
        }

        /// <summary>Free 'held' from whoever is holding it.</summary>
        internal void ReleaseHeld(Unit held)
        {
            var holder = sim.GetUnit(held.HeldById);
            if (holder != null && holder.Grapple != null && holder.Grapple.TargetId == held.Id) End(holder);
            held.RemoveState<HeldState>();
        }

        /// <summary>A player's grab ran out: its holder is being asked which way to throw.</summary>
        public bool AwaitingThrow(Unit unit) { return unit.Grapple != null && unit.Grapple.AwaitingThrow; }

        /// <summary>The direction a unit holding someone is facing right now (where the throw goes).</summary>
        public Vector3 Facing(Unit unit) { return unit.Grapple != null ? unit.Grapple.Facing : Vector3.forward; }

        private void PlaceHeld(Unit unit, Unit held)
        {
            held.Position = sim.Paths.ClampDash(unit.Position, unit.Position + unit.Grapple.Facing * CarryOffset(unit, held));
        }

        /// <summary>Each tick, after movement (so the held unit is carried to where the grappler walked).</summary>
        internal void Tick()
        {
            float now = sim.Now;
            foreach (var u in sim.State.Units)
            {
                if (u.Grapple == null)
                {
                    // Stun immunity from a grab that never took hold (missed, dodged, blocked) goes once the windup is over.
                    if (u.HasStatus(StatusIds.Grappling) && !(u.Phase == UnitPhase.Windup && u.ActiveAction != null && u.ActiveAction.Behavior is SubjugateBehavior))
                        sim.RemoveStatus(u, StatusIds.Grappling);
                    continue;
                }
                var g = u.Grapple;
                var held = sim.GetUnit(g.TargetId);
                // The hold breaks if either goes down, the holder is knocked out of it (Unravel, a fall), or the held unit is lifted away.
                if (!u.IsAlive || held == null || !held.IsAlive || u.Phase == UnitPhase.Stunned || held.IsHeldAloft || held.FallLandAt >= 0f) { PutDown(u); continue; }
                if (!g.Throwing && u.Phase == UnitPhase.Moving && u.Move != null && u.Move.NextIndex < u.Move.Path.Count)
                {
                    Vector3 d = u.Move.Path[u.Move.NextIndex] - u.Position; d.y = 0f;
                    if (d.sqrMagnitude > 1e-4f) g.Facing = d.normalized;   // carried in front, the way it walks
                }
                if (!sim.IsGliding(held)) PlaceHeld(u, held);   // one still being pulled in is carried once it arrives
                if (held.Phase == UnitPhase.Ready && held.GetState<HeldState>() != null && held.GetState<HeldState>().Locked) LockHeld(held);   // stunned in the grip, and over it: still held
                if (g.Throwing) continue;
                if (g.AwaitingThrow)
                {
                    if (held.Phase == UnitPhase.Stunned) held.PhaseEndsAt = Mathf.Max(held.PhaseEndsAt, now + 0.25f);   // held on until the throw goes
                    continue;
                }
                if (now + 1e-4f >= g.EndsAt)
                {
                    // A player picks the throw's direction: the unit is handed back for that order (HoldGrapple/Wait throw ahead).
                    // The AI throws the way it faces.
                    if (u.PlayerOrdered)
                    {
                        g.AwaitingThrow = true;
                        if (held.Phase == UnitPhase.Stunned) held.PhaseEndsAt = Mathf.Max(held.PhaseEndsAt, now + 0.25f);
                        if (u.Phase == UnitPhase.Recovery) sim.EndRecoveryNow(u);
                        else if (u.Phase == UnitPhase.Moving) { sim.HaltWalk(u); sim.Emit(EventType.UnitReady, u.Id, null); }   // stop to throw
                        continue;
                    }
                    StartThrow(u);
                    continue;
                }
                if (now + 1e-4f >= g.NextHeadbuttAt)
                {
                    g.NextHeadbuttAt += Rules.Grapples.HeadbuttSeconds;
                    var headbutt = ActionBehaviors.Get(g.Definition.BehaviorId).GrappleHeadbutt(g.Definition);
                    if (headbutt != null) sim.QueueFreeAction(u, headbutt, held.Id, 0f);
                }
            }
        }
    }
}
