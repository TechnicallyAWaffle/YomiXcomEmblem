using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Suppress (the Suppress Etching puts it in the Block slot): at an enemy in range, with no hit roll: its TargetStatusesOnHit
    /// (FATED: far slower actions) and a pull of 'pull_speed' (8 m/s) for 'pull_seconds' (0.5s) toward the user, or for a
    /// flyer straight down (BattleSimulation.Pull).
    /// </summary>
    public class SuppressBehavior : ActionBehavior
    {
        public override bool TakesBlockSlot { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("pull_speed", 8f); yield return new BehaviorParam("pull_seconds", 0.5f); }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("pull_speed", Param(tip.Def, "pull_speed"));
            tip.Stat("pull_seconds", Param(tip.Def, "pull_seconds"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || !sim.InReach(a.Actor, a.Definition, target)) return;
            foreach (var spec in a.Definition.TargetStatusesOnHit)
                if (spec.AppliesToUnit(a.Actor, target))
                    effects.Add(new ApplyStatusEffect { Source = a.Actor, TargetId = target.Id, Status = spec.Create(sim.Now, a.Actor.Id, null, a.Actor.DurationScale(a.Definition)) });
            float seconds = Mathf.Max(BattleSimulation.TickLength, Param(a.Definition, "pull_seconds"));
            sim.Pull(target, a.Actor, Param(a.Definition, "pull_speed") * seconds, seconds);
        }
    }
}
