using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The numbers an AI style plays by: distances, timings, strain thresholds, and how much each thing it weighs is worth
    /// when it picks what to do (BasicEnemyAI's options). Each style has its defaults in code (BasicEnemyAI.Defaults); an
    /// AI Style asset (AIStyleDefinition) that a unit picks replaces them for that unit. How sharply it plays (its judgment)
    /// is its AI Tactics tier instead: the tier's knobs scale the "Tactics" weights here.
    /// </summary>
    [System.Serializable]
    public class AIWeights
    {
        [Header("Shooting (ranged units)")]
        [Tooltip("A melee enemy inside this is close (a firing spot's safety caps out past 1.5x it).")]
        public float KeepDistance = 6f;
        [Tooltip("Seconds to spare a shot needs, past its windup, before a melee enemy could strike.")]
        public float ShotMargin = 0.2f;
        [Tooltip("Seconds of safety kept while it has no shot ready (cooling down), else it steps away.")]
        public float SafeSeconds = 1f;
        [Tooltip("Seconds of safety a move must win, after its own walking time, to be worth taking over shooting.")]
        public float EscapeGain = 0.35f;
        [Tooltip("It closes in this many metres at most per order, so it looks again on the way and shoots as soon as someone is in reach.")]
        public float ApproachStepLength = 5f;

        [Header("Closing in (melee units)")]
        [Tooltip("Chases straight in once this close to its reach, cover or not.")]
        public float DirectChaseGap = 3f;
        [Tooltip("How far a single repositioning hop goes.")]
        public float HopDistance = 4.5f;
        [Tooltip("Metres of progress one enemy shooter's line of sight is worth giving up on the way in.")]
        public float ExposurePenalty = 2.5f;

        [Header("Strain and resting")]
        [Tooltip("Guards only while strain stays at least this far below max (a heavy hit at max strain unravels).")]
        public float BlockStrainMargin = 5f;
        [Tooltip("Strain (share of max) at which it breaks off to Focus somewhere safe.")]
        [Range(0f, 1f)] public float HighStrain = 0.65f;
        [Tooltip("Strain (share of max) at which it stops Focusing.")]
        [Range(0f, 1f)] public float RestedStrain = 0.2f;
        [Tooltip("A melee enemy this close makes a spot unsafe to Focus in, seen or not.")]
        public float BrawlerDangerDistance = 6f;

        [Header("Last stand")]
        [Tooltip("The chance a unit about to run stands its ground instead, before the bonus below.")]
        [Range(0f, 1f)] public float LastStandChance = 0.04f;
        [Tooltip("Added at most to that chance, in full when the enemies near it are all nearly dead and at max strain.")]
        [Range(0f, 1f)] public float LastStandWeaknessBonus = 0.3f;
        [Tooltip("How far it looks for those enemies.")]
        public float LastStandSenseRange = 12f;
        [Tooltip("A unit that keeps running rolls again only this often (seconds).")]
        public float LastStandRollSeconds = 4f;

        [Header("Getting out of the way")]
        [Tooltip("Metres of extra distance from where it stands that one metre closer to where it wants to be is worth.")]
        public float EvadeDetour = 0.5f;
        [Tooltip("Seconds to spare a way out needs: it is out this long before the hit lands.")]
        public float EvadeMargin = 0.05f;
        [Tooltip("How far it looks for the edge of what is on it (metres).")]
        public float EvadeSearch = 14f;
        [Tooltip("The steps it looks in (metres).")]
        public float EvadeStep = 0.5f;
        [Tooltip("How far past the edge it goes, so a nudge from a crowd doesn't put it back in.")]
        public float EvadeClearance = 0.5f;

        [Header("Tactics (each scaled by its AI Tactics knob)")]
        [Tooltip("Hazard Awareness: score a spot loses for each hazard that would catch it there before it is over.")]
        public float HazardSpotPenalty = 8f;
        [Tooltip("Spacing: score a spot loses for each ally one enemy area attack could catch along with it (in full on the same spot, nothing at twice the attack's radius).")]
        public float SpacingPenalty = 4f;
        [Tooltip("Spacing: metres further a melee target counts for each ally on it past the first (twice that while an enemy area attack is ready that reaches it).")]
        public float DogpilePenalty = 5f;
        [Tooltip("Hazard Awareness: metres further a melee target counts while closing in on it means standing in a hazard.")]
        public float HazardTargetPenalty = 8f;
        [Tooltip("Evasion Judgment: hits worth less than this share of its max health (with no real stun and not Heavy) aren't worth strain to get out of.")]
        [Range(0f, 1f)] public float MinorHarmShare = 0.05f;
        [Tooltip("Evasion Judgment: a stun this long or longer makes a hit worth getting out of, whatever its damage.")]
        public float MajorStunSeconds = 0.3f;
        [Tooltip("Evasion: seconds of a zone's damage counted as what staying in it costs.")]
        public float ZoneHarmSeconds = 2f;
        [Tooltip("Evasion: seconds it gives itself to walk out of a zone (a zone has no moment it lands).")]
        public float ZoneWalkSeconds = 3f;
        [Tooltip("Spacing and Caution: metres an enemy may still step before its area attack counts as reaching a spot.")]
        public float AreaThreatMargin = 3f;

        [Header("Choosing (what each kind of option is worth, before its target and tactics)")]
        [Tooltip("Breaking off to Focus at high strain (it beats everything but a reaction).")]
        public float RestScore = 1000f;
        [Tooltip("A shooter stepping away from a brawler that would strike before its shot lands.")]
        public float KiteScore = 500f;
        [Tooltip("Attacking someone (a shot, or closing in on a melee target).")]
        public float AttackScore = 100f;
        [Tooltip("A shooter with nothing ready but someone in sight: holding where it is.")]
        public float HoldScore = 50f;
        [Tooltip("A shooter with no one in sight: moving to a spot with a shot.")]
        public float FiringSpotScore = 40f;
        [Tooltip("A shooter with no spot in a hop: closing in a step.")]
        public float ApproachScore = 30f;
        [Tooltip("Shots: what the shot with the best expected damage (damage x chance to land) is worth over the attack score; the others in proportion.")]
        public float ShotSpread = 10f;
        [Tooltip("Melee targets: metres closer a target counts for its share of health missing.")]
        public float HurtTargetWeight = 3f;
        [Tooltip("Melee targets: metres closer a target counts while a hit would land inside its stun (a combo).")]
        public float ComboBonus = 25f;
        [Tooltip("Melee targets: metres closer a ranged target counts (assassins hunt shooters).")]
        public float RangedTargetBonus = 0f;
        [Tooltip("A shooter with no one in sight closes in to this share of its longest reach (at least Keep Distance).")]
        [Range(0f, 1f)] public float ApproachShare = 0.7f;

        [Header("Tactics: caution, opportunism, coordination (each scaled by its AI Tactics knob)")]
        [Tooltip("Caution: score an option loses when it would still be locked in it (windup, recovery, channel) when a ready enemy area attack could land on it; more for each ally an area attack would catch with it.")]
        public float CautionPenalty = 4f;
        [Tooltip("Opportunism: score an attack gains when it lands while its target is still busy (winding up, channelling, charging, recovering, focusing).")]
        public float PunishBonus = 4f;
        [Tooltip("Opportunism: and more when what the target is busy with is an area attack.")]
        public float CasterBonus = 8f;
        [Tooltip("Opportunism: and more when the hit would break it (a Heavy hit on a windup, any hit on a charge or channel).")]
        public float InterruptBonus = 6f;
        [Tooltip("Coordination: score an attack on the side's focus target gains (the enemy it is closest to taking down).")]
        public float FocusBonus = 4f;
        [Tooltip("Coordination: score an attack on the side's priority target gains (an enemy casting an area attack).")]
        public float PriorityBonus = 6f;
        [Tooltip("Coordination: score a melee target loses when every attack slot around it is taken (unless one hit could finish it).")]
        public float SlotPenalty = 10f;
        [Tooltip("Coordination: most brawlers around one target; fewer while an enemy area attack is ready (slots are spaced by its radius).")]
        public int MaxSlots = 4;

        [Header("Role play (what the generic styles switch on)")]
        [Tooltip("Sniper: marks a target with its Mark ability, then Snipes marked targets; never Snipes an unmarked one. It steps away by its quickest shot.")]
        public bool MarkThenSnipe = false;
        [Tooltip("Sniper: what Sniping a marked target and marking one are worth.")]
        public float SnipeScore = 300f, MarkScore = 250f;
        [Tooltip("Assassin: hunts a prey (Ranged Target Bonus), opens with its Opener, blinks (Gapcloser) beside a prey beyond a dash, Dashes only when one dash puts the prey in reach, and at high strain escapes (Escape) before resting.")]
        public bool Hunts = false;
        [Tooltip("Assassin: Dash at the prey only when this close (metres); 0: when one dash puts it in Strike reach.")]
        public float DashWithin = 0f;
        [Tooltip("Assassin: never Dash when the dash would leave strain above this share of max.")]
        [Range(0f, 1f)] public float DashStrainCeiling = 0.35f;
        [Tooltip("Skirmisher: dives straight at its target with its Chain ability, Strike as the fallback, cover or not.")]
        public bool DivesIn = false;
        [Tooltip("Skirmisher: meets an attack winding up on it with its Dodge Buff, timed so the dodge is up when it lands.")]
        public bool DodgeBuffReactions = false;
        [Tooltip("Healer: plays support (heals by its Heal abilities, Peels brawlers off, keeps near allies) instead of fighting.")]
        public bool Supports = false;
        [Tooltip("Healer: allies under this share of their health are worth a heal.")]
        [Range(0f, 1f)] public float HealBelow = 0.85f;
        [Tooltip("Healer: it tries to stay within this many metres of an ally.")]
        public float StayNearAllies = 9f;
        [Tooltip("Healer: a melee enemy this close (or an attack winding up on it) is danger.")]
        public float DangerDistance = 4.5f;
        [Tooltip("Caster: drops its Area Blast where it catches the most (someone who can't step out in time counts in full, others half).")]
        public bool AreaBlasts = false;
        [Tooltip("Caster: what a blast is worth.")]
        public float BlastScore = 300f;
        [Tooltip("Brutebeast: takes its Combo follow-up only when it lands inside the stun of the target it just hit.")]
        public bool ComboFollowUps = false;
        [Tooltip("Brutebeast: Rushes when the rush would pin someone against a wall.")]
        public bool PinCharges = false;
        [Tooltip("Brutebeast: what a follow-up combo and a pinning rush are worth.")]
        public float FollowUpScore = 300f, RushScore = 250f;

        /// <summary>A copy to edit (an AI Style asset reset to a style's defaults).</summary>
        public AIWeights Clone() { return (AIWeights)MemberwiseClone(); }
    }
}
