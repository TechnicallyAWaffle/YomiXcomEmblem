using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// A Schema: a special bullet a unit holds (SchemaSystem) until a damaging ability uses it up, giving every hit of that
    /// ability what is set here. Abilities that hand them out list them (ActionDefinition.Schemas).
    /// </summary>
    [CreateAssetMenu(menuName = "Tactics/Schema Definition")]
    public class SchemaDefinition : ScriptableObject
    {
        public string Id = "schema";
        public string DisplayName = "Schema";
        [TextArea(2, 4)] public string Description = "";
        [Tooltip("The picture on its banner.")]
        public Texture2D Icon;
        [Tooltip("The colour of its banner.")]
        public Color Color = Color.white;

        [Header("What it gives the ability")]
        [Tooltip("0.5: +50% damage. -0.3: 30% less.")]
        public float Force = 0f;
        [Tooltip("Metres added to its range.")]
        public float Range = 0f;
        [Tooltip("1: it goes through all of a target's Block.")]
        [Range(0f, 1f)] public float BlockPierce = 0f;
        [Tooltip("Above 0: an enemy it hits can't Block for this many seconds.")]
        [Min(0f)] public float GuardBreakSeconds = 0f;
        [Tooltip("Added to its chance to strike critically (0.5: +50%). A critical strike deals double damage, or more if the ability's own does.")]
        [Range(0f, 1f)] public float CritChance = 0f;
        [Tooltip("Put on every enemy it hits.")]
        public List<StatusSpec> TargetStatusesOnHit = new List<StatusSpec>();

        [Header("Ricochet")]
        [Tooltip("The share of a hit's damage, stun and status durations that carries over to the enemies it ricochets to. 0: no ricochet.")]
        [Range(0f, 1f)] public float RicochetEffectiveness = 0f;
        [Min(0f)] public float RicochetRange = 0f;

        [Header("Debuffs")]
        [Tooltip("Seconds added to everything an enemy it hits is suffering from (stun too), per point of damage the hit dealt.")]
        [Min(0f)] public float DebuffSecondsPerDamage = 0f;

        /// <summary>Its numbers, for its popup. The statuses it puts on enemies are the popup's own (AbilityTipView).</summary>
        public void Describe(AbilityTip tip)
        {
            if (Mathf.Abs(Force) > 1e-4f) tip.Stat("force", Force);
            if (Range > 0f) tip.Stat("bonus_range", Range);
            if (BlockPierce > 0f) tip.Stat("block_pierce", BlockPierce);
            if (GuardBreakSeconds > 0f) tip.Stat("guard_break", GuardBreakSeconds);
            if (CritChance > 0f) tip.Stat("bonus_crit", CritChance);
            if (RicochetEffectiveness > 0f) { tip.Stat("ricochet_effectiveness", RicochetEffectiveness); tip.Stat("ricochet_range", RicochetRange); }
            if (DebuffSecondsPerDamage > 0f) tip.Stat("debuff_per_damage", DebuffSecondsPerDamage);
        }
    }
}
