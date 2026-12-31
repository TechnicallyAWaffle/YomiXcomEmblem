using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Holding up a shield toward one side (GuardSystem): what comes at the unit from within half of GuardRules.Arc of it is met
    /// with Block and StunTaken. It moves with the unit but keeps its side whichever way the unit turns.
    /// </summary>
    public class GuardState : ControlState
    {
        public string StatusId;          // the status that times and shows it; it is over with that
        public object Origin;            // ...and which ability's: another's status of the same id is no part of it
        /// <summary>That status, while the unit still has it.</summary>
        public StatusEffect Status { get { return Unit.GetStatus(StatusId, Origin); } }
        public float FromYaw, Yaw;       // the side it was held toward and the one it has been moved to, in degrees...
        public float TurnedAt;           // ...since when (GuardRules.TurnSeconds)
        public float Block, StunTaken = 1f;
        public float BrokenAt = -1f;     // a Heavy impact broke it: over for all but the hits landing with that one
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// Shields held toward one side, owned by the battle (BattleSimulation.Guards): Block's, and the one Savior gives an ally. A
    /// status with Block and StunTaken modifiers, raised here, gives them only against hits from its side. Areas that don't
    /// spread from their user go round it, and a Heavy impact breaks it (Guard Broken).
    /// </summary>
    public sealed class GuardSystem
    {
        private readonly BattleSimulation sim;
        private GuardRules Rules { get { return sim.Rules.Guards; } }

        internal GuardSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>
        /// 'u' holds the shield 'status' (just put on it) is, toward 'toward' (flat; none: its nearest enemy). Its Block (at the unit's
        /// GuardBlock) and StunTaken go to the shield, off the unit. One it holds already moves over to that side.
        /// </summary>
        public void Raise(Unit u, StatusEffect status, Vector3 toward)
        {
            if (u == null || !u.IsAlive || status == null) return;
            float yaw = YawToward(u, toward), block = 0f, stun = 1f;
            var others = new List<Modifier>();
            if (status.Modifiers != null)
                foreach (var m in status.Modifiers)
                {
                    if (m.Stat == StatId.Block && m.Op == ModOp.Add) block += m.Value;
                    else if (m.Stat == StatId.StunTaken && m.Op == ModOp.Multiply) stun *= m.Value;
                    else others.Add(m);
                }
            status.Modifiers = others;
            var g = Of(u);
            if (g == null)
            {
                u.RemoveState<GuardState>();
                g = u.AddState(new GuardState { FromYaw = yaw });
            }
            else
            {
                g.FromYaw = YawNow(g);
                if (g.Status != status) sim.RemoveStatus(u, g.Status);   // one shield at a time
            }
            g.StatusId = status.Id; g.Origin = status.Origin; g.Yaw = yaw; g.TurnedAt = sim.Now;
            g.Block = Mathf.Clamp01(block * u.Stat(StatId.GuardBlock, 1f)); g.StunTaken = stun;
            sim.Emit(EventType.GuardRaised, u.Id, null, new GuardInfo { StatusId = status.Id, FromYaw = g.FromYaw, Yaw = yaw, TurnSeconds = Rules.TurnSeconds, Arc = Rules.Arc, EndsAt = status.ExpiresAt });
        }

        /// <summary>The shield 'u' holds now, or null.</summary>
        public GuardState Of(Unit u)
        {
            var g = u != null ? u.GetState<GuardState>() : null;
            return g != null && g.BrokenAt < 0f && g.Status != null ? g : null;
        }

        /// <summary>The side it faces now, in degrees (moving over to its new one: GuardRules.TurnSeconds).</summary>
        public float YawNow(GuardState g)
        {
            return Mathf.LerpAngle(g.FromYaw, g.Yaw, Rules.TurnSeconds > 0f ? (sim.Now - g.TurnedAt) / Rules.TurnSeconds : 1f);
        }

        /// <summary>Would the shield 'u' holds meet what comes at it from 'from'?</summary>
        public bool Covers(Unit u, Vector3 from) { return Covers(u, Of(u), from); }

        /// <summary>Would the shield 'u' holds now meet 'def' used from 'from'?</summary>
        public bool Meets(Unit u, ActionDefinition def, Vector3 from) { return !GoesRound(def) && Covers(u, from); }

        private bool Covers(Unit u, GuardState g, Vector3 from)
        {
            if (g == null) return false;
            Vector3 d = from - u.Position; d.y = 0f;
            return d.sqrMagnitude < 1e-6f || Mathf.Abs(Mathf.DeltaAngle(YawNow(g), YawOf(d))) <= Rules.Arc * 0.5f + 1e-3f;
        }

        /// <summary>Does 'def' go round a shield (an area that doesn't spread from its user: ActionBehavior.SpreadsFromUser)?</summary>
        public static bool GoesRound(ActionDefinition def) { return !ActionBehaviors.Get(def.BehaviorId).SpreadsFromUser(def); }

        /// <summary>A hit has landed, before its damage is worked out: a shield on that side meets it.</summary>
        internal void Meet(HitContext hit)
        {
            var u = hit.Target;
            var g = u.GetState<GuardState>();
            if (g == null || hit.Source == null || hit.Source == u || BlockBehavior.FullGuard(u) != null) return;
            if (GoesRound(hit.Definition) || (hit.Effect != null && hit.Effect.PastShields)) return;
            bool up = g.BrokenAt < 0f ? g.Status != null : g.BrokenAt >= sim.Now - 1e-4f;   // hits landing together all meet it
            if (!up || !Covers(u, g, hit.Origin)) return;
            hit.Guarded = true;
            hit.Block = Mathf.Clamp01(hit.Block + g.Block);
            hit.StunScale *= g.StunTaken;
        }

        /// <summary>Its damage is dealt: a Heavy impact breaks the shield that met it.</summary>
        internal void Met(HitContext hit)
        {
            if (!hit.Guarded || hit.Impact != ImpactType.Heavy) return;
            var g = Of(hit.Target);
            if (g == null) return;
            g.BrokenAt = sim.Now;
            sim.RemoveStatus(hit.Target, g.Status);
            sim.Emit(EventType.GuardBroke, hit.Target.Id, hit.Source.Id);
            sim.BlockDownFor(hit.Target, sim.Rules.HeavyBlockCooldown);
        }

        private float YawToward(Unit u, Vector3 toward)
        {
            toward.y = 0f;
            if (toward.sqrMagnitude < 0.01f)
            {
                var near = sim.NearestEnemy(u);
                toward = near != null ? near.Position - u.Position : Vector3.forward;
                toward.y = 0f;
            }
            return YawOf(toward);
        }

        private static float YawOf(Vector3 d) { return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg; }
    }
}
