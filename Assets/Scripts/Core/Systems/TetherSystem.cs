using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Tethers (You.'s chain), owned by the battle (BattleSimulation.Tethers). A tethered unit is held to its anchor by a chain
    /// of some length: once the two are further apart than that, by any means (it walked, dashed or was shoved away, or the
    /// anchor moved off), and stay so for the snap delay, the chain snaps taut. The unit is yanked back toward the anchor (a
    /// forced move: Unstoppable shrugs it off), and the anchor's hit lands on it, sure to connect: the tether's ability's damage
    /// and stun. Each snap spends one of its snaps; with none left, or once its time is up or either end is gone, the chain
    /// comes off. A chain is a TetherState on the tethered unit. The view follows "chain_on" / "chain_off" AbilityFx events
    /// (Radius: the chain's length).
    /// </summary>
    public sealed class TetherSystem
    {
        private readonly BattleSimulation sim;

        internal TetherSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>
        /// Chain 'target' to 'anchor' (the anchor's ability 'def' is the hit a snap lands) for 'seconds': 'length' metres of
        /// slack, 'snapDelay' seconds over it before it snaps, 'snaps' snaps before it comes off, and a snap drags the unit
        /// back to 'yankTo' of the length from the anchor. A new chain on the same unit replaces the old one.
        /// </summary>
        public void Attach(Unit target, Unit anchor, ActionDefinition def, float length, float snapDelay, float seconds, int snaps = 1, float yankTo = 0.5f)
        {
            if (target == null || anchor == null || !target.IsAlive || !anchor.IsAlive || target == anchor || length <= 0f || seconds <= 0f) return;
            if (target.Tether != null) End(target);
            float now = sim.Now;
            target.AddState(new TetherState
            {
                AnchorId = anchor.Id, Definition = def, Length = length, SnapDelay = Mathf.Max(0f, snapDelay), EndsAt = now + seconds,
                SnapsLeft = Mathf.Max(1, snaps), YankTo = Mathf.Clamp01(yankTo),
            });
            sim.ApplyStatus(target, new StatusEffect { Id = StatusIds.Chained, SourceId = anchor.Id, ExpiresAt = now + seconds }, anchor);
            sim.EmitFx(anchor, target, "chain_on", def, target.Position, length, anchor.Position);
        }

        /// <summary>Take the chain off 'u' (its time is up, it snapped its last, or an end is gone).</summary>
        public void End(Unit u)
        {
            var t = u != null ? u.Tether : null;
            if (t == null) return;
            u.RemoveState(t);
            if (u.HasStatus(StatusIds.Chained)) sim.RemoveStatus(u, StatusIds.Chained);
            sim.EmitFx(sim.GetUnit(t.AnchorId), u, "chain_off", t.Definition, u.Position);
        }

        /// <summary>Each tick, after everyone has moved: chains past their length count toward their snap; snapped ones yank.</summary>
        internal void Tick()
        {
            float now = sim.Now;
            foreach (var u in sim.State.Units.ToArray())
            {
                var t = u.Tether;
                if (t == null) continue;
                var anchor = sim.GetUnit(t.AnchorId);
                if (!u.IsAlive || anchor == null || !anchor.IsAlive || now + 1e-4f >= t.EndsAt) { End(u); continue; }
                Vector3 d = u.Position - anchor.Position; d.y = 0f;
                if (d.magnitude <= t.Length + 1e-3f) { t.OverSince = -1f; continue; }
                if (t.OverSince < 0f) t.OverSince = now;
                if (now - t.OverSince + 1e-4f < t.SnapDelay) continue;
                Snap(u, anchor, t, d);
            }
        }

        private void Snap(Unit u, Unit anchor, TetherState t, Vector3 away)
        {
            t.OverSince = -1f;
            t.SnapsLeft--;
            float back = Mathf.Max(anchor.BodyRadius + u.BodyRadius + BattleSimulation.StandingGap, t.Length * t.YankTo);
            Vector3 to = anchor.Position + away.normalized * back;
            to.y = u.Position.y;
            sim.EmitFx(anchor, u, "chain_snap", t.Definition, u.Position, t.Length, anchor.Position);
            sim.PushUnit(u, to, sim.Rules.Tethers.YankSeconds, anchor);   // a forced move: not past an Unstoppable unit
            if (t.Definition != null)
                sim.StrikeNow(new AttackEffect { Source = anchor, TargetId = u.Id, Definition = t.Definition, IgnoreRange = true, IgnoreCover = true, Unerring = true, Tag = "chain_snap" });
            if (t.SnapsLeft <= 0 && u.Tether == t) End(u);
        }
    }
}
