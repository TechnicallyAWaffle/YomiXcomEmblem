using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Stitch's meld, on the one who melded (MeldSystem): inside TargetId, untargetable and taking no damage
    /// (the Melded status), healing, until EndsAt or until the target is no longer up in the air; then it dashes out.
    /// </summary>
    public class MeldState : ControlState
    {
        public string TargetId;
        public ActionDefinition Definition;
        public float EndsAt, ExitDash;

        public override bool BlocksDodgeDash { get { return true; } }
        public override bool BlocksTeleport { get { return true; } }
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>Stitch's meld, owned by the battle (BattleSimulation.Melds): a unit inside another lifted one (MeldState).</summary>
    public sealed class MeldSystem
    {
        private readonly BattleSimulation sim;

        internal MeldSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>
        /// Stitch landed on 'target' and lifted it: 'u' melds into it for 'seconds' (untargetable, taking no damage, healing
        /// 'healPerSecond' and shedding 'strainReliefPerSecond' of strain), then dashes 'exitDash' out of it.
        /// </summary>
        public void Begin(Unit u, Unit target, ActionDefinition def, float seconds, float healPerSecond, float exitDash, float strainReliefPerSecond = 0f)
        {
            if (u == null || target == null || !u.IsAlive || !target.IsAlive || !target.IsHeldAloft || u.GetState<MeldState>() != null) return;
            float ends = sim.Now + Mathf.Max(BattleSimulation.TickLength, seconds);
            u.AddState(new MeldState { TargetId = target.Id, Definition = def, EndsAt = ends, ExitDash = exitDash });
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = StatusIds.Melded, SourceId = u.Id, ExpiresAt = float.MaxValue, HealPerSecond = healPerSecond, StrainPerSecond = -Mathf.Max(0f, strainReliefPerSecond),
                Flags = StatusFlags.Untargetable | StatusFlags.NegatesDamage | StatusFlags.StunImmune | StatusFlags.Unstoppable,
            }, u);
            if (u.Phase == UnitPhase.Moving) sim.HaltWalk(u);
            u.Phase = UnitPhase.Recovery;   // nothing else while inside it
            u.PhaseEndsAt = float.MaxValue;
            u.Waiting = false;
            sim.EmitFx(u, target, "meld", def, target.Position);
        }

        /// <summary>Every tick: melds running out, or whose target came down.</summary>
        internal void Tick()
        {
            foreach (var u in sim.State.Units.ToArray())
            {
                var meld = u.GetState<MeldState>();
                if (meld == null) continue;
                var target = sim.GetUnit(meld.TargetId);
                bool over = !u.IsAlive || sim.Now + 1e-4f >= meld.EndsAt || target == null || !target.IsAlive || !target.IsHeldAloft;   // knocked out of the air: out early
                if (over) End(u, meld, target);
            }
        }

        private void End(Unit u, MeldState meld, Unit target)
        {
            u.RemoveState(meld);
            if (u.HasStatus(StatusIds.Melded)) sim.RemoveStatus(u, StatusIds.Melded);
            if (!u.IsAlive) return;
            u.PhaseEndsAt = sim.Now;   // free again at the end of this tick
            sim.EmitFx(u, target, "unmeld", meld.Definition, u.Position);
            // Out of it, away from the nearest enemy.
            var threat = sim.NearestEnemy(u);
            Vector3 d = threat != null ? u.Position - threat.Position : Vector3.back; d.y = 0f;
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.back;
            if (meld.ExitDash > 0f) sim.SlideUnitTo(u, sim.WalkablePointNear(u.Position + d * meld.ExitDash, u.Position), BattleSimulation.DashDuration);
        }
    }
}
