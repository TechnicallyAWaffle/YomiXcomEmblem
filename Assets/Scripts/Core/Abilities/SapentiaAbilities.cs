using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Seek (seek): a channel that sets an explosion (AreaRadius) on the target, which follows it at follow_speed until the channel
    /// runs out and it goes off (the ability's hit on every enemy in it). A broken channel takes it away.
    /// </summary>
    public class SeekBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Channel; } }
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("follow_speed", 7f); } }
        public override bool RollsToHit(ActionDefinition def) { return true; }
        public override bool IsHitscan(ActionDefinition def) { return false; }
        public override bool ChannelEndsInHit(ActionDefinition def) { return true; }
        public override bool UsesAreaRadius(ActionDefinition def) { return true; }
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.AreaBlast; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("follow_speed", Param(tip.Def, "follow_speed"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            a.Steps = target != null && target.IsAlive && sim.InReach(a.Actor, a.Definition, target) ? 1 : 0;
            if (a.Steps > 0) sim.ScheduleBlast(a.Actor, a.Definition, target.Position, a.Stat(ActionStat.AreaRadius), a.Definition.ChannelSeconds, target, Param(a.Definition, "follow_speed"));
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a) { return a.Steps > 0; }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken)
        {
            if (broken) sim.CancelBlasts(a.Actor, a.Definition);
        }
    }
}
