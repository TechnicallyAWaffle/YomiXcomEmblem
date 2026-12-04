using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Schism (schism): the user splits a copy of itself off. The copy has 'share' of the user's maximum health and strain, as full
    /// as the user's are, and each of the two is thrown DisplaceDistance metres away from the other. Copies can do the same, until a
    /// copy would have less than min_health.
    /// </summary>
    public class SchismBehavior : ActionBehavior
    {
        private const float ApartSeconds = 0.25f;

        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("share", 0.5f); yield return new BehaviorParam("min_health", 8f); }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("clone_share", Param(tip.Def, "share"));
        }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.MaxHealth * Param(cmd.Action, "share") < Param(cmd.Action, "min_health") ? "nothing left to split" : null;
            return reason == null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var me = a.Actor;
            if (me.Definition == null) return;
            float share = Param(a.Definition, "share"), apart = a.Stat(ActionStat.DisplaceDistance);
            // To either side of whoever it faces, so neither is thrown at them.
            var enemy = sim.NearestEnemy(me);
            Vector3 ahead = enemy != null ? enemy.Position - me.Position : Vector3.forward; ahead.y = 0f;
            Vector3 side = ahead.sqrMagnitude > 1e-6f ? Vector3.Cross(Vector3.up, ahead.normalized) : Vector3.right;
            Vector3 from = me.Position;
            sim.SpawnUnit(me.Definition, me.Team, from, me, null,
                clone => sim.SlideUnitTo(clone, from - side * apart, ApartSeconds),
                clone =>
                {
                    clone.MaxHealth = me.MaxHealth * share; clone.Health = me.Health * share;
                    clone.MaxStrain = me.MaxStrain * share; clone.Strain = me.Strain * share;
                });
            sim.SlideUnitTo(me, from + side * apart, ApartSeconds);
        }
    }
}
