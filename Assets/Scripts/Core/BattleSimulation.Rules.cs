using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Interrupts, stuns, strain, focus and speed changes, and emitting events.</summary>
    public partial class BattleSimulation
    {
        internal void Interrupt(Unit u, string reason, bool emitReady = true)
        {
            var a = u.ActiveAction;
            if (a == null) return;
            u.RecastPending = null;   // an interrupted ability opens no recast
            a.Behavior.OnInterrupted(this, a);
            ClearWindupStatuses(a);
            if (u.HoverEndsAfterAction && a.Actor == u) EndHover(u, false, null);
            u.ActiveAction = null;
            bool walking = u.Phase == UnitPhase.Charging && u.Move != null;   // a charge broken mid-walk: the walk goes on, at its own speed
            if (u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Charging) u.Phase = UnitPhase.Ready;
            if (walking) { u.Phase = UnitPhase.Moving; RestartWalk(u, u.EffectiveMoveSpeed()); }
            Emit(EventType.ActionInterrupted, u.Id, null, new InterruptInfo { Reason = reason });
            if (emitReady && u.Phase == UnitPhase.Ready)
            {
                Emit(EventType.UnitReady, u.Id, null);
                Triggers.Fire(new TriggerContext { Type = TriggerType.UnitReady, Sim = this, Subject = u });
            }
        }

        /// <summary>
        /// Stun on a winding-up unit does nothing unless that action is InterruptedByStun (Heavy impacts already
        /// cancelled the windup before we get here). Recovery is replaced by the stun, never shortened.
        /// Stun drops Dodge to 0 through UnitPhase.Stunned.
        /// </summary>
        /// <param name="piercesImmunity">Unravel and falls: lands even on a stun-immune (blocking) unit, and always breaks a windup.</param>
        /// <param name="unravel">It is an Unravel: it lands whatever the unit is immune to, Unstoppable included.</param>
        internal void ApplyStun(Unit target, float duration, Unit source, bool piercesImmunity = false, bool unravel = false)
        {
            if (target.Phase == UnitPhase.Dead) return;
            if (IsInviolable(target)) return;   // nothing stops it, not even an Unravel (Split The Minds)
            BreakJump(target, source);    // stunned mid-jump: it falls (and that fall's own stun lands first)
            if (unravel) piercesImmunity = true;
            else if (target.IsUnstoppable) return;   // nothing but Unravel stops an Unstoppable unit, not even a fall
            if (target.IsStunImmune && !piercesImmunity) return;   // Transcended Block, Brace, a grapple
            if (!piercesImmunity) duration *= Mathf.Max(0f, target.Stat(StatId.StunTaken, 1f));   // Block halves it
            ClearChase(target);           // a stun ends a chase
            if (target.Phase == UnitPhase.Windup)
            {
                if (target.ActiveAction == null || (!target.ActiveAction.Definition.InterruptedByStun && !piercesImmunity)) return;
                Interrupt(target, "stun", false);
            }
            if (target.Phase == UnitPhase.Charging) Interrupt(target, "stun", false);   // a stun always breaks a charge
            if (target.Phase == UnitPhase.Channeling) EndChannel(target, "stun", false);   // and a channel
            if (target.Phase == UnitPhase.Moving)
            {
                target.Move = null;
                Emit(EventType.MoveEnded, target.Id, null, new MoveEndedInfo { Position = target.Position });
                SettleOutOfBodies(target);
            }

            // A stun gives a hidden unit away as damage does (HIDDEN).
            for (int i = target.Statuses.Count - 1; i >= 0; i--)
                if (i < target.Statuses.Count && target.Statuses[i].Has(StatusFlags.Untargetable) && target.Statuses[i].Has(StatusFlags.BreaksOnDamage)) RemoveStatus(target, target.Statuses[i]);

            float end = Now + duration;
            var held = target.GetState<HeldState>();
            bool locked = held != null && held.Locked && target.Phase == UnitPhase.Recovery;   // Grasp's hold is an open-ended recovery: no part of a stun
            if (!locked && (target.Phase == UnitPhase.Stunned || target.Phase == UnitPhase.Recovery)) end = Mathf.Max(end, target.PhaseEndsAt);
            target.Phase = UnitPhase.Stunned;
            target.PhaseEndsAt = end;
            LoseMomentum(target);
            Emit(EventType.Stun, source != null ? source.Id : null, target.Id, new StunInfo { Duration = end - Now });
            Triggers.Fire(new TriggerContext { Type = TriggerType.Stunned, Sim = this, Subject = target, Other = source, Amount = duration });
        }

        /// <summary>Strain drains on its own once a unit has gone StrainRecoveryDelay without gaining any, in RateTicks steps so
        /// the timeline gets a few events per second rather than one per tick. In Clear Mind, it drains FocusStrainOf on top
        /// (even right after a strain gain), in the same steps.</summary>
        private void RecoverStrain()
        {
            if (tick % RateTicks != 0) return;
            float step = RateTicks * TickLength;
            foreach (var u in State.Units)
            {
                if (!u.IsAlive || u.Strain <= 0f) continue;
                float drain = 0f;
                if (u.HasStatus(StatusIds.ClearMind)) drain += FocusStrainOf(u) * step;
                if (u.StrainRecoveryPerSecond > 0f && Now - u.LastStrainGainAt >= u.StrainRecoveryDelay) drain += u.StrainRecoveryPerSecond * step;
                if (drain > 0f) AddStrain(u, -drain);
            }
        }

        /// <summary>
        /// Focus bookkeeping, first thing every tick. A unit that isn't in a Wait any more has stopped focusing (back-to-back
        /// Waits never show a tick in between: the next one starts before the sim steps again). Once a unit has focused for
        /// FocusDelayOf without a break it enters Clear Mind (a status), which RecoverStrain drains strain for.
        /// </summary>
        private void TickFocus()
        {
            foreach (var u in State.Units)
            {
                bool waiting = u.IsAlive && u.Phase == UnitPhase.Recovery && u.Waiting && !u.Idling;
                var rest = u.GetState<RestState>();
                if (rest != null && !waiting) u.RemoveState(rest);
                if (rest != null && waiting) u.PhaseEndsAt = u.Strain > 0f ? Mathf.Min(rest.By, Now + Mathf.Max(2f * TickLength, RestSeconds(u))) : Now;   // until its strain is gone
                if (!waiting) { if (u.FocusSince >= 0f) BreakFocus(u, false); continue; }
                if (u.FocusSince >= 0f && Now - u.FocusSince >= FocusDelayOf(u) - 1e-4f && !u.HasStatus(StatusIds.ClearMind))
                {
                    RemoveStatus(u, StatusIds.Focusing);
                    ApplyStatus(u, new StatusEffect { Id = StatusIds.ClearMind, SourceId = u.Id, ExpiresAt = float.MaxValue  }, u);

                }
            }
        }

        /// <summary>Stop (or, restart: hit while focusing) a unit's run of focus.</summary>
        private void BreakFocus(Unit u, bool restart)
        {
            u.FocusSince = restart ? Now : -1f;
            if (u.HasStatus(StatusIds.ClearMind)) RemoveStatus(u, StatusIds.ClearMind);
            if (!restart) { RemoveStatus(u, StatusIds.Focusing); return; }
            ApplyStatus(u, new StatusEffect { Id = StatusIds.Focusing, SourceId = u.Id, ExpiresAt = Now + FocusDelayOf(u) }, u);
        }

        /// <summary>Add (or, negative, relieve) strain, clamped to 0..MaxStrain.</summary>
        /// <param name="delaysRecovery">A gain holds off strain recovery (StrainRecoveryDelay); a steady drain (Overburdened) doesn't.</param>
        public void AddStrain(Unit u, float delta, bool delaysRecovery = true)
        {
            if (delta > 0f && u.HasFlag(StatusFlags.InvertsStrainGain)) delta = -delta;   // True Inversion: gains become losses
            if (delta > 0f && delaysRecovery) u.LastStrainGainAt = Now;
            float before = u.Strain;
            u.Strain = Mathf.Clamp(u.Strain + delta, 0f, u.MaxStrain);
            if (Mathf.Abs(u.Strain - before) < 1e-4f) return;
            Emit(EventType.StrainChanged, u.Id, null, new StrainInfo { Amount = u.Strain - before, Total = u.Strain });
        }

        /// <summary>
        /// Haste/slow changed a unit's speeds mid-action: rescale the time that is LEFT in its windup/recovery,
        /// and restart a walk in progress at the new speed. Emits events so the view can follow.
        /// </summary>
        private void HandleSpeedChange(Unit u, float oldAction, float oldMove)
        {
            float newAction = u.EffectiveActionSpeed(), newMove = u.EffectiveMoveSpeed();
            bool actionChanged = Mathf.Abs(newAction - oldAction) > 1e-4f;
            bool moveChanged = Mathf.Abs(newMove - oldMove) > 1e-4f;
            if (!actionChanged && !moveChanged) return;

            var info = new SpeedInfo { ActionSpeed = newAction, MoveSpeed = newMove, WindupEndsAt = -1f, ReadyAt = -1f, ChargeFullAt = -1f };
            if (actionChanged && (u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Recovery) && u.PhaseEndsAt > Now)
            {
                float newEnd = Now + (u.PhaseEndsAt - Now) * oldAction / newAction;
                u.PhaseEndsAt = newEnd;
                if (u.Phase == UnitPhase.Windup && u.ActiveAction != null)
                {
                    u.ActiveAction.ResolveAt = newEnd;
                    info.WindupEndsAt = newEnd;
                    var a = u.ActiveAction;
                    info.ReadyAt = newEnd + (a.IsFree || a.NoRecovery ? 0f : a.Stat(ActionStat.Recovery) * a.RecoveryScale / newAction);
                }
                else info.ReadyAt = newEnd;
            }
            // A charge: what it built so far stays; the rest builds at the new speed. (A channel runs for its own time.)
            if (actionChanged && u.Phase == UnitPhase.Charging && u.ActiveAction != null)
            {
                u.ActiveAction.ChargeBanked = ChargeSeconds(u, oldAction);
                u.ActiveAction.ChargeSince = Now;
                info.ChargeFullAt = ChargeFullAt(u);
            }

            if (moveChanged && IsWalking(u)) RestartWalk(u, WalkSpeedOf(u));

            Emit(EventType.SpeedChanged, u.Id, null, info);
        }

        /// <summary>A walk in progress goes on from here at 'speed' (the view is sent the rest of it).</summary>
        private void RestartWalk(Unit u, float speed)
        {
            if (u.Move == null) return;
            u.Move.Speed = speed;
            if (u.IsJumping) return;   // mid-jump, the landing re-sends the rest of the walk at the new speed
            var rest = new List<Vector3> { u.Position };
            for (int i = u.Move.NextIndex; i < u.Move.Path.Count; i++) rest.Add(u.Move.Path[i]);
            Emit(EventType.MoveStarted, u.Id, null, WalkInfo(u, rest));
        }

        internal void Emit(EventType type, string actorId, string targetId, object payload = null)
        {
            Timeline.AddEvent(new TimelineEvent(Now, actorId, targetId, type, payload));
        }

        /// <summary>Stun every living unit but 'u' for 'seconds', whatever it is immune to (Unstoppable too): Freedom's Embrace
        /// and Split The Minds. A unit still dropping in from the sky is left to land.</summary>
        internal void StunAllBut(Unit u, float seconds)
        {
            foreach (var o in State.Units.ToArray())
            {
                if (o == u || !o.IsAlive || o.GetState<DropState>() != null) continue;
                ApplyStun(o, seconds, u, true, true);
            }
        }
    }
}
