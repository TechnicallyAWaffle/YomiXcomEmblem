using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>A unit folded out of the world (VOIDED): it does nothing and nothing reaches it until EndsAt (or VoidSystem.End).</summary>
    public class VoidState : ControlState
    {
        public float EndsAt;
        public string SourceId;

        public override bool BlocksDodgeDash { get { return true; } }
        public override bool BlocksTeleport { get { return true; } }
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>Where a unit stood before Cross Beyond Thresholds: damage or a dash sends it back there while the status lasts.</summary>
    public class ThresholdState : ControlState
    {
        public Vector3 Origin;
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// The Strategist's space-folding, owned by the battle (BattleSimulation.Voids): VOIDED (a unit folded out of the world,
    /// VoidState; BattleSimulation.IsVoided asks), and Cross Beyond Thresholds' way back (ThresholdState).
    /// </summary>
    public sealed class VoidSystem
    {
        private class PendingVoid { public string UnitId, SourceId; public float At, Seconds; }

        private readonly BattleSimulation sim;
        private readonly List<PendingVoid> pending = new List<PendingVoid>();

        internal VoidSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>
        /// Fold 'u' out of the world for 'seconds' (float.MaxValue: until End): whatever it was doing is dropped, and it
        /// is untargetable, takes no damage, can't be stunned or moved, and can't act. Not an Unstoppable unit someone else
        /// tries to send, nor one mid-split.
        /// </summary>
        public bool Begin(Unit u, float seconds, Unit source)
        {
            if (u == null || !u.IsAlive || sim.IsInviolable(u) || u.GetState<VoidState>() != null || u.GetState<MeldState>() != null) return false;
            if (source != u && u.IsUnstoppable) return false;
            if (u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Charging) sim.Interrupt(u, "voided", false);
            if (u.Phase == UnitPhase.Channeling) sim.EndChannel(u, "voided", false);
            if (u.Phase == UnitPhase.Moving) sim.HaltWalk(u);
            sim.ClearChase(u); sim.ClearQueued(u, null);
            if (u.Grapple != null) sim.Grapples.End(u);
            if (u.HeldById != null) sim.Grapples.ReleaseHeld(u);
            sim.ClearHover(u);
            var terrain = sim.Terrain;
            if (u.IsLifted) { u.RemoveState<LiftState>(); u.Position = terrain.OnGround(u.Position); }
            if (u.IsJumping) { u.Position = u.JumpTo; u.JumpEnd = -1f; }
            if (u.FallLandAt >= 0f || u.GlideEnd >= 0f) { u.Position = terrain.OnGround(u.GlideEnd >= 0f ? u.GlideTo : u.Position); u.FallLandAt = -1f; u.GlideEnd = -1f; }
            sim.DropDodgeDecision(u);
            u.AddState(new VoidState { EndsAt = seconds >= BattleSimulation.UntimedStatus ? float.MaxValue : sim.Now + Mathf.Max(BattleSimulation.TickLength, seconds), SourceId = source != null ? source.Id : null });
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = StatusIds.Voided, SourceId = source != null ? source.Id : u.Id, ExpiresAt = float.MaxValue,
                Flags = StatusFlags.Untargetable | StatusFlags.NegatesDamage | StatusFlags.StunImmune | StatusFlags.Unstoppable,
            }, source);
            u.Phase = UnitPhase.Recovery;   // nothing at all while it is gone
            u.PhaseEndsAt = float.MaxValue;
            u.Waiting = false;
            sim.EmitFx(u, null, "void", null, u.Position);
            return true;
        }

        /// <summary>Bring 'u' back from the void, stunned for 'stun' seconds if any (Spatial Chrysalis).</summary>
        public void End(Unit u, float stun = 0f, Unit source = null)
        {
            var v = u != null ? u.GetState<VoidState>() : null;
            if (v == null) return;
            u.RemoveState(v);
            if (u.HasStatus(StatusIds.Voided)) sim.RemoveStatus(u, StatusIds.Voided);
            if (!u.IsAlive) return;
            u.PhaseEndsAt = sim.Now;   // free again at the end of this tick
            sim.EmitFx(u, null, "unvoid", null, u.Position);
            if (stun > 0f) sim.StunUnit(u, stun, source);
        }

        /// <summary>VOID 'u' for 'seconds', starting 'delay' from now (after Scepter Of Tyranny's lift).</summary>
        public void After(Unit u, float delay, float seconds, Unit source)
        {
            if (u == null) return;
            pending.Add(new PendingVoid { UnitId = u.Id, SourceId = source != null ? source.Id : null, At = sim.Now + Mathf.Max(0f, delay), Seconds = seconds });
        }

        /// <summary>Every tick: VOIDED units coming back, and Cross Beyond Thresholds' mark coming off.</summary>
        internal void Tick()
        {
            float now = sim.Now;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (now + 1e-4f < p.At) continue;
                pending.RemoveAt(i);
                Begin(sim.GetUnit(p.UnitId), p.Seconds, sim.GetUnit(p.SourceId));
            }
            foreach (var u in sim.State.Units.ToArray())
            {
                var v = u.GetState<VoidState>();
                if (v != null && (!u.IsAlive || now + 1e-4f >= v.EndsAt)) End(u);
                var t = u.GetState<ThresholdState>();
                if (t != null && (!u.IsAlive || !u.HasStatus(StatusIds.BeyondThresholds))) u.RemoveState(t);   // the status ran out: it stays where it is
            }
        }

        /// <summary>Cross Beyond Thresholds: 'u' goes back to where it started from, and the status ends.</summary>
        public void ReturnAcrossThreshold(Unit u)
        {
            var t = u != null ? u.GetState<ThresholdState>() : null;
            if (t == null) return;
            u.RemoveState(t);
            if (u.HasStatus(StatusIds.BeyondThresholds)) sim.RemoveStatus(u, StatusIds.BeyondThresholds);
            if (u.IsAlive) sim.TeleportUnit(u, t.Origin, u);
        }
    }
}
