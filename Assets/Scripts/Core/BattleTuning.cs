using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The game's battle rules (BattleRules), in full: every battle is made with a copy of Rules (BattleController). The
    /// battle loads it from Resources (ResourceName); edit it in Tools > Combat Test > Tuning &amp; Text > Battle Rules, or in
    /// the Inspector.
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/Battle Tuning")]
    public class BattleTuning : ScriptableObject
    {
        /// <summary>Where the battle looks for it: Assets/Resources/BattleTuning.asset.</summary>
        public const string ResourceName = "BattleTuning";

        public BattleRules Rules = new BattleRules();

        /// <summary>The rules a battle is made with (the defaults when there is no asset), for screens outside one. Read only.</summary>
        public static BattleRules Shipped()
        {
            var tuning = Resources.Load<BattleTuning>(ResourceName);
            return tuning != null ? tuning.Rules : new BattleRules();
        }
    }
}
