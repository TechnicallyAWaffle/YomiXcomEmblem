using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// An AI style's numbers as an asset (Sniper.asset, Brute.asset...): the weights one style plays by (AIWeights). A unit
    /// picks one with UnitDefinition.StyleWeights; it applies only while the unit is played by that Style (a summon played
    /// another way, or a unit whose AIProfile names another style, keeps that style's own defaults; Validate Content flags
    /// the mismatch). Two enemies of one style can pick different assets. "Reset To Style Defaults" (the asset's menu) fills
    /// it with the style's defaults from code.
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/AI Style")]
    public class AIStyleDefinition : ScriptableObject
    {
        [Tooltip("The AI style these numbers are for (the unit's AIProfile, or the style \"auto\" picks for it).")]
        [AIStyle] public string Style = "";

        public AIWeights Weights = new AIWeights();

        [ContextMenu("Reset To Style Defaults")]
        private void ResetToStyleDefaults()
        {
            var ai = UnitAIs.Create(Style) as BasicEnemyAI;
            Weights = ai != null ? ai.Defaults.Clone() : new AIWeights();
        }
    }
}
