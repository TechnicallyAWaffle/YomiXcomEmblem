using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The battle's rule numbers (fall damage, focus, grapple timings, Temperance...): every number the battle plays by that
    /// isn't on an ability or a unit. A battle is made with one (BattleSimulation.Rules) and never changes it; the game's live
    /// on the BattleTuning asset (Assets/Resources/BattleTuning.asset), edited in Tools > Combat Test > Tuning &amp; Text >
    /// Battle Rules. The values written here are the defaults (a fresh asset, and the tests).
    /// The core simulation's own numbers are fields here; each subsystem and content rule set has its own settings class
    /// (Grapples, Reinforcements, Temperance...). A renamed field keeps its tuned value with [FormerlySerializedAs]; moving
    /// one into another class needs a migration of the asset (Unity can't follow a field across classes).
    /// </summary>
    [System.Serializable]
    public class BattleRules
    {
        /// <summary>Seconds before an attack would land that the units it is going to hit roll their dodge (a dodge is a dash
        /// out of the way: it doesn't stop the hit, so a dash that doesn't get out of reach in time is hit anyway).</summary>
        [Header("Core: dodges, focus, falls, guards, high ground, Transcend")]
        public float DodgeLead = 0.1f;
        /// <summary>Several sources of HASTE: the strongest counts in full, and each weaker one's bonus is worth this share of
        /// what the one before it was (0.5: half, a quarter...; 1: they multiply in full; 0: only the strongest). HasteFold.</summary>
        [Range(0f, 1f)] public float HasteFalloff = 0.5f;
        /// <summary>Longest a unit chases a target that is out of its ability's range before giving up.</summary>
        public float MaxRangeWait = 10f;
        // Elevation (see TerrainMap). A fall: shoved off a ledge, or hit out of a jump. The unit is stunned until it lands
        // plus FallLandingSeconds, and takes FallDamageBase + FallDamagePerMeter * the height it fell.
        public float FallGravity = 12f;            // m/s^2: how long a fall takes (gentler than real gravity, so it reads)
        public float FallLandingSeconds = 0.25f;
        public float FallDamageBase = 3f;
        public float FallDamagePerMeter = 3f;      // was 6: an 8m drop (Skyward Demise) did 51
        /// <summary>Ranged attacks from at least HighGroundMinHeight above their target get this much extra hit chance.</summary>
        public float HighGroundAccuracyBonus = 0.15f;
        public float HighGroundMinHeight = 0.75f;
        /// <summary>Wake waiting (or walking) enemy-team units when an attack starts winding up on them (AlertTarget).</summary>
        public bool AlertAiTargets = true;
        // Focus (the Wait order): FocusDelay seconds of unbroken focusing, and strain drains at FocusStrainPerSecond on top
        // of normal recovery (no recovery delay) until the unit does anything else. Taking damage restarts the count.
        public float FocusDelay = 1.5f;
        /// <summary>A charging unit may walk (a Move order keeps the charge going until the walk ends), at this share of its
        /// move speed (0.2: 80% slower).</summary>
        public float ChargeMoveSpeedMultiplier = 0.2f;
        /// <summary>A walk starts at this share of the unit's move speed and builds up to all of it, in a straight line, over
        /// MoveRampSeconds (WalkRamp). Walks ordered one after another keep what they built up; anything else the unit does, or a
        /// stun, and the next one starts again (WalkMomentumState).</summary>
        public float MoveRampStartShare = 0.25f;
        public float MoveRampSeconds = 0.15f;
        /// <summary>The shortest a unit can take to reach Clear Mind, however much its Etchings cut FocusDelay (two Mantras of
        /// Focus would otherwise make it instant).</summary>
        public float MinFocusDelay = 0.1f;
        public float FocusStrainPerSecond = 35f;
        // Transcend (UnitCommand.Transcend). The strain price is per ability (ActionDefinition.TranscendStrain).
        /// <summary>A Heavy hit that lands on a (plain) Block puts Block on cooldown this long.</summary>
        public float HeavyBlockCooldown = 1f;
        /// <summary>A hit on a raised Block knocks its holder back this many metres per point of the hit's damage, before block
        /// (GuardKnockback): a 15-damage blow, 1.5m.</summary>
        public float BlockKnockbackPerDamage = 0.1f;
        /// <summary>Windup of a stance's reaction shot (Take Aim's snipe at the first enemy to act).</summary>
        public float ReactionWindup = 0.1f;
        /// <summary>Strain shed on every dodge by a unit with the strain_relief_on_dodge passive (the Fighter).</summary>
        public float DodgeStrainRelief = 15f;
        /// <summary>Transcended Dash: this many times the dash distance, covered in TranscendDashSeconds.</summary>
        public float TranscendDashDistanceMult = 1.8f;
        public float TranscendDashSeconds = 0.1f;
        /// <summary>A dash that would clip a wall, corner or ledge slips past it if that takes a sidestep of no more than this many
        /// metres (0: it stops there).</summary>
        public float DashForgiveness = 0.75f;
        /// <summary>
        /// The Enemy side would rather fight the squad than a third side (Deliverance's): a target that isn't the squad's
        /// counts as SquadTargetPreference farther off, or worth that much less, wherever an AI picks one by distance or value
        /// (TargetWeight), so they are about that much likelier to go for the squad.
        /// </summary>
        public float SquadTargetPreference = 0.2f;
        /// <summary>A line can pass a unit this far below its feet and still catch it (and up to LineReachUp of its height above).</summary>
        public float LineReachDown = 0.5f;
        public float LineReachUp = 0.75f;   // fraction of BodyHeight

        /// <summary>Metres off the line of fire a hitscan shot still catches a body (beyond its radius).</summary>
        [Header("Hits")]
        public float HitscanTolerance = 0.1f;

        /// <summary>A melee unit chasing a target that is up in the air waits for it this fraction of its reach from where it will
        /// land (never closer than the two bodies allow). On the ground a chase strikes as soon as the target is in range.</summary>
        [Header("Chasing a target")]
        public float ChaseStrikeFraction = 0.25f;

        /// <summary>A melee windup carries its user toward the target until their bodies are this far apart.</summary>
        [Header("Melee approach")]
        public float MeleeApproachGap = 0.5f;
        /// <summary>Only abilities with at most this much range step in (a "melee" ability that reaches further stays put).</summary>
        public float MeleeApproachMaxRange = 4f;
        /// <summary>The target has to move this far from where it was aimed at before the step is aimed again.</summary>
        public float MeleeApproachRetarget = 0.25f;

        /// <summary>How long a lifted unit takes to rise to its height.</summary>
        [Header("Lifts and hovers")]
        public float LiftRiseSeconds = 0.4f;
        /// <summary>Seconds a leap takes to rise to its hover point, and a hover's gentle way down.</summary>
        public float HoverRiseSeconds = 0.5f, HoverDescendSeconds = 0.45f;

        /// <summary>Seconds between a walking enemy's looks for hazards around it (it also looks each time it is ready).</summary>
        [Header("AI evasion")]
        public float EvasionCheckSeconds = 0.2f;
        /// <summary>Reaction roll ranges, as multiples of the unit's ReactionSpeed: area attacks, then projectiles.</summary>
        public float AreaReactionMin = 0.5f, AreaReactionMax = 1.5f, ProjectileReactionMin = 1f, ProjectileReactionMax = 2f;
        /// <summary>An enemy that decides to Block an attack aimed at it first waits this many times its ReactionSpeed (rolled between
        /// the two for each attack).</summary>
        public float BlockReactionMin = 0.5f, BlockReactionMax = 1f;

        // ---- each subsystem's and rule set's own

        public GrappleRules Grapples = new GrappleRules();
        public ReinforcementRules Reinforcements = new ReinforcementRules();
        public TemperanceRules Temperance = new TemperanceRules();
        public TetherRules Tethers = new TetherRules();
        public WeakpointRules Weakpoints = new WeakpointRules();
        public GuardRules Guards = new GuardRules();
        public TranscendedMoveRules TranscendedMoves = new TranscendedMoveRules();
        public DeliveranceRules Deliverance = new DeliveranceRules();
        public DeliverancePartRules DeliveranceParts = new DeliverancePartRules();
        public PassiveRules Passives = new PassiveRules();
        public ExecutionRules Executions = new ExecutionRules();
        public MadnessRules Madness = new MadnessRules();

        /// <summary>A copy (a fork, a record) that later edits to this one don't reach.</summary>
        public BattleRules Clone()
        {
            var c = (BattleRules)MemberwiseClone();
            c.Grapples = Copy(Grapples);
            c.Reinforcements = Copy(Reinforcements);
            c.Temperance = Copy(Temperance);
            c.Tethers = Copy(Tethers);
            c.Weakpoints = Copy(Weakpoints);
            c.Guards = Copy(Guards);
            c.TranscendedMoves = Copy(TranscendedMoves);
            c.Deliverance = Copy(Deliverance);
            c.DeliveranceParts = Copy(DeliveranceParts);
            c.Passives = Copy(Passives);
            c.Executions = Copy(Executions);
            c.Madness = Copy(Madness);
            return c;
        }

        // A group missing from old data comes back as its defaults.
        private static T Copy<T>(T rules) where T : RuleSettings, new() { return rules != null ? (T)rules.Clone() : new T(); }
    }

    /// <summary>A group of battle rule numbers (one subsystem's or rule set's: BattleRules). Only plain numbers and switches.</summary>
    [System.Serializable]
    public abstract class RuleSettings
    {
        public RuleSettings Clone() { return (RuleSettings)MemberwiseClone(); }
    }

    /// <summary>Holding someone (GrappleSystem): a headbutt (the Subjugate's LinkedAction) every HeadbuttSeconds while the
    /// grab's stun lasts, then (or when the holder lets go early) a ThrowWindup windup and a throw ThrowDistance onward that
    /// deals the Subjugate's own damage and stuns for ThrowStun.</summary>
    [System.Serializable]
    public class GrappleRules : RuleSettings
    {
        public float HeadbuttSeconds = 0.5f;
        public float ThrowWindup = 0.35f;
        public float ThrowDistance = 4f;
        public float ThrowStun = 0.5f;
    }

    /// <summary>Reinforcements dropping in (ReinforcementSystem).</summary>
    [System.Serializable]
    public class ReinforcementRules : RuleSettings
    {
        public float DropHeight = 7f;
        public float DropSeconds = 1.2f;
        public float MeleeDropDistance = 4f;
        public float RangedDropClearance = 10f;
        /// <summary>Clearance from every unit a random drop looks for (it takes the clearest spot it finds).</summary>
        public float RandomDropClearance = 5f;
        /// <summary>With one enemy left on the field (map objectives aside), the next wave comes this soon.</summary>
        public float LoneEnemySeconds = 1f;
    }

    /// <summary>Temperance, the ship over the map (TemperanceSystem): its explosions and executions.</summary>
    [System.Serializable]
    public class TemperanceRules : RuleSettings
    {
        public float BlastEvery = 1f, BlastDelay = 0.75f, BlastRadius = 9f, BlastSpread = 10f;
        public float BlastDamage = 20f, BlastStun = 1f;
        /// <summary>Seconds before it arrives that the warning (the screen brightening, TEMPERANCE APPROACHES) starts.</summary>
        public float WarningSeconds = 15f;
        /// <summary>Execution threshold: this share of max health at arrival, plus this much more every second after.</summary>
        public float ExecuteThreshold = 0.15f, ExecuteGrowth = 0.01f;
        public float ExecuteWindup = 1f;
    }

    /// <summary>Chains between units (TetherSystem).</summary>
    [System.Serializable]
    public class TetherRules : RuleSettings
    {
        /// <summary>Seconds a snapped chain takes to drag its unit back.</summary>
        public float YankSeconds = 0.15f;
    }

    /// <summary>What INSANITY (ForsakenRules.BecomeInsane) does to its holder: MADNESS's numbers. The MADNESS abilities apply the
    /// same ones (their own statuses; a content test keeps the two alike).</summary>
    [System.Serializable]
    public class MadnessRules : RuleSettings
    {
        /// <summary>Times its action speed, its move speed and its dodge.</summary>
        public float ActionSpeed = 1.75f, MoveSpeed = 1.5f, Dodge = 0f;
        /// <summary>FORCE it gives (0.5: +50% damage dealt).</summary>
        public float Force = 0.5f;
    }

    /// <summary>Shields held toward one side: Block's (BattleSimulation.Guards).</summary>
    [System.Serializable]
    public class GuardRules : RuleSettings
    {
        /// <summary>How wide it covers, in degrees (90: 45 to each side of where it faces).</summary>
        public float Arc = 90f;
        /// <summary>How long one already up takes to move to a new side.</summary>
        public float TurnSeconds = 0.1f;
    }

    /// <summary>Transcended Moves (BattleSimulation.TranscendedMoves).</summary>
    [System.Serializable]
    public class TranscendedMoveRules : RuleSettings
    {
        /// <summary>What one costs in strain.</summary>
        public float Strain = 20f;
        /// <summary>It gathers speed up to WindupSpeedShare of the unit's move speed over WindupSeconds, and WindupPerMetre more for
        /// every metre it goes (a Heavy impact breaks it off until then), and from then on goes SpeedMultiplier times as fast as
        /// the unit moves. One that flies stands on the ground until it has wound up.</summary>
        public float WindupSeconds = 1f, WindupPerMetre = 0.05f, SpeedMultiplier = 6f;
        [Range(0.01f, 1f)] public float WindupSpeedShare = 0.75f;
        /// <summary>It strays from its way every so many metres (between these), this far to a side (between these)...</summary>
        public float JagStepMin = 2f, JagStepMax = 4.7f, JagMin = 0.4f, JagMax = 1.2f;
        /// <summary>...and in the air up to this far up or down too.</summary>
        public float JagRise = 0.8f;
        /// <summary>In the air it keeps this far above what is solid on its way.</summary>
        public float AirClearance = 0.15f;
        /// <summary>It flies to higher or lower ground it could walk to when walking is this many times as long as straight there, and this
        /// many metres longer.</summary>
        public float DetourRatio = 1.5f, DetourMin = 4f;
        /// <summary>The longest its way can be, in metres along it from corner to corner (0: any length). Aimed further, it stops there.</summary>
        public float MaxDistance = 25f;
        /// <summary>An enemy that could walk there goes at a unit this way only while this many others are going at it.</summary>
        public int AiPack = 2;
        /// <summary>An enemy uses one instead of walking when that gets it there this many seconds sooner, it is between this near and
        /// this far, and it would be left with no more than this share of its strain.</summary>
        public float AiSecondsSaved = 0.25f, AiMinDistance = 5f, AiMaxDistance = 20f, AiMaxStrain = 0.4f;
    }

    /// <summary>Weakpoints (BattleSimulation.Weakpoints).</summary>
    [System.Serializable]
    public class WeakpointRules : RuleSettings
    {
        /// <summary>How long one lasts when its ability doesn't say (ActionDefinition.WeakpointSeconds).</summary>
        public float Seconds = 1.5f;
        /// <summary>How much harder a hit that breaks one lands, per weakpoint broken: damage, stun and strain (0.3: +30%).</summary>
        public float Bonus = 0.3f;
        /// <summary>A hit breaks the weakpoint whose side it comes from: within this many degrees of it (45: a quarter each).</summary>
        public float Arc = 45f;
    }

    /// <summary>Deliverance, the final boss (Deliverance.cs).</summary>
    [System.Serializable]
    public class DeliveranceRules : RuleSettings
    {
        /// <summary>Freedom's Embrace: real-time seconds the player has to give orders before Deliverance takes the moment.</summary>
        public float FreedomsEmbraceSeconds = 20f;
        /// <summary>Freedom's Embrace: how long it stuns the squad, and how long its user is Unstoppable.</summary>
        public float FreedomsEmbraceStun = 1.5f, FreedomsEmbraceUnstoppable = 1f;
        /// <summary>Phase two (UnboundTime): while orders are given, time runs at this share of normal speed (0.01: 1%), however
        /// long the orders take.</summary>
        public float DecisionCreepRate = 0.01f;
        /// <summary>HuntsTheSquad: a squad unit counts as this many times nearer when its holder picks a foe.</summary>
        public float SquadHuntBias = 1.25f;
        /// <summary>Freedom's Embrace: orders that are only plain moves and run for less than this (sim seconds, from them to the
        /// next call for orders) don't reset its clock, so a string of tiny moves can't hold it off; any other order does. The presentation keeps the clock (BattleController).</summary>
        public float FreedomsEmbraceResetAfter = 0.5f;
        /// <summary>Split The Minds: how far from where it stood the parts appear, and how high it rises over the windup.</summary>
        public float SplitSpread = 2.5f, SplitRiseHeight = 6f;
        /// <summary>Split The Minds: as each part appears it dashes its own way out (ScatterLanes), at least PartScatterDistance
        /// from the body where there is the room, over PartScatterSeconds. The pulse's shove takes as long.</summary>
        public float PartScatterDistance = 20f, PartScatterSeconds = 0.5f;
        /// <summary>unravel_resistance: an Unravel stuns it for this share as long.</summary>
        public float UnravelResistanceScale = 0.5f;
    }

    /// <summary>Deliverance's parts (DeliveranceParts: Syne, Alio, Revl, Wex).</summary>
    [System.Serializable]
    public class DeliverancePartRules : RuleSettings
    {
        public float PathRangeBonus = 0.75f, SeeEvery = 5f;
        public int SeeMax = 3;
        public float PlightStrain = 0.5f, PlightCooldown = 0.5f;
        public float RevlSpeed = 0.7f;
        public float WexBlockStrain = 0.25f, WexAuraRadius = 15f, WexAuraBlock = 0.5f;
    }

    /// <summary>Executions: the squad finishing off the last enemy (BattleSimulation.Executions).</summary>
    [System.Serializable]
    public class ExecutionRules : RuleSettings
    {
        /// <summary>Share of its max health the last enemy is executed at, for each living unit of the squad (1: 25%, 4: 100%).</summary>
        public float ThresholdPerUnit = 0.25f;
        /// <summary>The blow that sets it off leaves the enemy at least this share of its max health (or what it had, if that is less): what the execution then takes.</summary>
        public float LeftShare = 0.25f;
        /// <summary>The shares of the enemy's health as it starts that the STARTER takes, and the FOLLOWUPS together. The FINISHER takes the rest.</summary>
        public float StarterShare = 0.25f, FollowupShare = 0.5f;
        /// <summary>From the blow that sets it off to the first part: the moment the views slow down and show who opens it.</summary>
        public float OpeningSeconds = 0.12f;
        /// <summary>How fast everything the units do in one goes: 1.5 plays every execution ability (and NEUROSIS in it) in two thirds of the
        /// time its numbers say. The pauses after them ('delay') and the opening keep theirs.</summary>
        public float Speed = 1.5f;
        /// <summary>The longest a Transcended Move into position may take: a longer one goes faster.</summary>
        public float RushMaxSeconds = 0.4f;
        /// <summary>An enemy still up in the air drops over this long as the finisher starts.</summary>
        public float DropSeconds = 0.35f;
        /// <summary>From the killing blow to the end of the battle: everyone lands, the body falls.</summary>
        public float AftermathSeconds = 1f;
    }

    /// <summary>The classes' passives (Passives).</summary>
    [System.Serializable]
    public class PassiveRules : RuleSettings
    {
        /// <summary>Ascension (the Monarch): the share of max health it casts its LowHealthAction below.</summary>
        public float AscensionHealth = 0.3f;
        /// <summary>Territorial (the Abalith): how far around what it guards its ground reaches as the battle starts, and how much further each second.</summary>
        public float TerritoryRadius = 15f, TerritoryGrowth = 0.5f;
        /// <summary>Karranos Sigil (the Duelist): how long NEMESIS lasts, and how much more damage the Duelist deals its NEMESIS.</summary>
        public float NemesisSeconds = 5f, NemesisDamageBonus = 0.3f;
    }
}
