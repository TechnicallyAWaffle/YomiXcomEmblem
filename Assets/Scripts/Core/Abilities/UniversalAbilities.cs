using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Block, every unit's universal option: a shield held toward the side it is aimed at (SelfStatusesOnWindup "blocking":
    /// +block, stuns last half as long; GuardSystem holds them to hits from that side), up at once and with no recovery: used
    /// again, it moves over there and lasts anew. Areas go round it; a Heavy hit on it breaks it (Guard Broken: no Block for
    /// BattleRules.HeavyBlockCooldown).
    /// Blocking is always allowed: past max strain it just leaves you at max (and so open to Unravel, which pierces Block).
    /// Transcended: all round, held through a recovery (TranscendRecovery) that any hit on it ends. It raises Block to 100%
    /// (block pierce still gets that share through), makes the unit stun immune (Unravel aside), stops areas too, and
    /// nothing breaks it.
    /// </summary>
    public class BlockBehavior : SelfBuffBehavior
    {
        public override bool AimsDirection { get { return true; } }
        public override bool NeedsAim(ActionDefinition def, bool transcended) { return !transcended; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            var rules = tip.Sim != null ? tip.Sim.Rules : new BattleRules();
            tip.Stat("shield_arc", rules.Guards.Arc);
            tip.Stat("heavy_block_cooldown", rules.HeavyBlockCooldown);
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Guard; }
        public override bool TakesBlockSlot { get { return true; } }

        public override bool AllowsStrainOverflow { get { return true; } }

        /// <summary>The guard's Stacks when it is Transcended.</summary>
        public const int TranscendedGuard = 2;

        /// <summary>The Transcended Block 'u' has up, or null.</summary>
        public static StatusEffect FullGuard(Unit u)
        {
            var guard = u != null ? u.GetStatus(StatusIds.Blocking) : null;
            return guard != null && guard.Stacks >= TranscendedGuard ? guard : null;
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                var u = ctx.Subject;
                if (FullGuard(u) != null && u.IsAlive && u.Phase == UnitPhase.Recovery) sim.EndRecoveryNow(u);
            });
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            var guard = a.Actor.GetStatus(StatusIds.Blocking);   // put up as the windup started (SelfStatusesOnWindup)
            if (guard == null) return;
            if (!a.Transcended)
            {
                sim.Guards.Raise(a.Actor, guard, a.TargetUnitId == a.Actor.Id ? Vector3.zero : a.TargetPos - a.Actor.Position);
                return;
            }
            // Block raised to 100% (clamped there, so block pierce still gets through), stun immune, not worn down, and
            // not knocked back, by its hits or anyone's shove.
            var held = a.Actor.GetState<GuardState>();
            if (held != null && held.StatusId == guard.Id) a.Actor.RemoveState(held);   // in place of the Block it held
            if (guard.Modifiers == null) guard.Modifiers = new List<Modifier>();
            guard.Modifiers.Add(Modifier.Add(StatId.Block, 1f));
            guard.Flags |= StatusFlags.StunImmune | StatusFlags.KeepsBlock | StatusFlags.ResistsKnockback;
            guard.Stacks = TranscendedGuard;
            sim.Emit(EventType.StatusStacks, a.Actor.Id, a.Actor.Id, new StatusStacksInfo { Id = guard.Id, Stacks = TranscendedGuard });   // the views: all round
            sim.Hooks.TranscendedGuardRaised.Run(sim, a.Actor);   // rules that wait on one (Revenge Maxim)
        }
    }

    /// <summary>
    /// Dash, every unit's other universal option (key G): slide toward the target point at dodge speed, as far as the
    /// unit's dash distance (BattleSimulation.DashDestination), paid for in strain. Like a dodge, the unit can't start
    /// anything until it lands. Transcended: TranscendDashDistanceMult times as far, in TranscendDashSeconds.
    /// </summary>
    public class DashBehavior : ActionBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (tip.Who != null) tip.UnitStat("dash", u => u.DashDistanceNow(), 0f);
            if (tip.Who != null ? tip.Who.CanTranscend(tip.Def) : tip.Def.CanTranscend) tip.Stat("transcend_distance", tip.Sim != null ? tip.Sim.Rules.TranscendDashDistanceMult : 1.8f);
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Dash; }

        public override bool MovesUser { get { return true; } }   // not while airborne
        public override bool Dashes { get { return true; } }      // a CRIPPLED unit can't

        public override bool CountsAsMove { get { return true; } }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            sim.DashUnitTo(a.Actor, a.TargetPos, a.Transcended);
        }
    }
}
