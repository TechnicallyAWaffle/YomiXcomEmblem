using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The Strategist's always-on rule, as a passive any unit can carry (StrategistModule):
    ///   conscience_flows_into_a_shell - a targeted ability used on a Makina goes on half its cooldown (CooldownScale).
    ///   shared_force - any FORCE on it is on the Makina it summoned too, for as long as it lasts (ForceSystem.ShareWithSummons).
    /// </summary>
    public static class StrategistPassives
    {
        public const string ConscienceFlows = "conscience_flows_into_a_shell";
        public const string SharedForce = "shared_force";
        /// <summary>What a targeted ability's cooldown is scaled by when its target is a Makina.</summary>
        public const float MakinaCooldownRefund = 0.5f;

        /// <summary>Conscience Flows Into A Shell: a targeted ability used on a Makina by a unit with the passive goes on half its
        /// cooldown. 1 otherwise.</summary>
        public static float CooldownScale(Unit unit, Unit target)
        {
            return target != null && target.IsMakina && target != unit && unit.Passives.Contains(ConscienceFlows) ? MakinaCooldownRefund : 1f;
        }
    }
}
