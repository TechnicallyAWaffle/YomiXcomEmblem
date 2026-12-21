using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// How sharply the AI plays a unit: a tier (Grunt, Veteran, Elite...) that UnitDefinition.Tactics picks, so enemies of
    /// one tier are tuned together. Each knob runs 0..1: 0 is no judgment of that kind at all, 1 at its sharpest. A unit
    /// with no tier plays at AITactics.Default (every knob at the middle). See BasicEnemyAI's "tactics" section; what a
    /// style does with them is its weights (AIStyleDefinition).
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/AI Tactics")]
    public class AITacticsDefinition : ScriptableObject
    {
        [Tooltip("Steering clear of what is about to hit: it won't pick a spot (or chase a target) inside an area attack winding up, a timed blast or a projectile's path, and it notices lingering zones that hurt (and gets out of them). 0: it only reacts to what is on it right now.")]
        [Range(0f, 1f)] public float HazardAwareness = AITactics.Mid;

        [Tooltip("Not bunching up for an enemy's area attack: while an enemy has one ready that could reach it, it keeps that attack's radius from its allies, and it doesn't pile onto a target others are already on. 0: it ignores where its allies are.")]
        [Range(0f, 1f)] public float Spacing = AITactics.Mid;

        [Tooltip("Getting out of the way in proportion: it shrugs off small hits instead of spending strain on them, tries a plain Dash before a Transcended one, and won't dash itself into high strain over anything but a big hit (a stun, a Heavy blow, a large share of its health). 0: it always escapes, Transcended first.")]
        [Range(0f, 1f)] public float EvasionJudgment = AITactics.Mid;

        [Tooltip("Not getting caught committed: before a long windup, a channel, a charge or a Focus, it checks whether an enemy area attack could land on it before it is free again, and picks something quicker or a safer spot. 0: it commits to anything anywhere.")]
        [Range(0f, 1f)] public float Caution = AITactics.Mid;

        [Tooltip("Punishing openings: an enemy winding up, channelling or charging a big attack (an area attack most of all) is a target worth switching to, diving or interrupting with a Heavy hit before it lands. 0: it ignores what its enemies are doing.")]
        [Range(0f, 1f)] public float Opportunism = AITactics.Mid;

        [Tooltip("Fighting as a squad: it follows its side's calls (a shared focus target, which enemy caster is a priority), and brawlers take spaced attack slots around a target instead of all crowding in; past the slots, they pick someone else. 0: every unit fights on its own.")]
        [Range(0f, 1f)] public float Coordination = AITactics.Mid;

        public AITactics Values { get { return new AITactics(HazardAwareness, Spacing, EvasionJudgment, Caution, Opportunism, Coordination); } }
    }

    /// <summary>A unit's AI tactics knobs, 0..1 each (AITacticsDefinition).</summary>
    public struct AITactics
    {
        /// <summary>The middle of every knob: what a unit with no tier plays at.</summary>
        public const float Mid = 0.5f;

        public readonly float HazardAwareness, Spacing, EvasionJudgment, Caution, Opportunism, Coordination;

        public AITactics(float hazardAwareness, float spacing, float evasionJudgment, float caution, float opportunism, float coordination)
        {
            HazardAwareness = Mathf.Clamp01(hazardAwareness);
            Spacing = Mathf.Clamp01(spacing);
            EvasionJudgment = Mathf.Clamp01(evasionJudgment);
            Caution = Mathf.Clamp01(caution);
            Opportunism = Mathf.Clamp01(opportunism);
            Coordination = Mathf.Clamp01(coordination);
        }

        /// <summary>Every knob at 'level'.</summary>
        public static AITactics Uniform(float level) { return new AITactics(level, level, level, level, level, level); }

        /// <summary>Every knob at the middle: a unit whose definition picks no tier.</summary>
        public static readonly AITactics Default = Uniform(Mid);

        /// <summary>'u''s tactics: its definition's tier, else Default.</summary>
        public static AITactics Of(Unit u)
        {
            var def = u != null ? u.Definition : null;
            var tier = def != null ? def.Tactics : null;
            return tier != null ? tier.Values : Default;
        }
    }
}
