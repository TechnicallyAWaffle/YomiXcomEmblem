using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>One of a behavior's own numbers, set for one ability (ActionDefinition.Params; see ActionBehavior.Parameters).</summary>
    [System.Serializable]
    public struct BehaviorParam
    {
        public string Key;
        public float Value;
        public BehaviorParam(string key, float value) { Key = key; Value = value; }
    }

    /// <summary>What an ability's effect looks like when it lands (CombatVfx). Auto: picked from the ability itself.</summary>
    public enum VfxKind { Auto, Tracer, Bolt, Slash, Beam, Shockwave, Chain, Heal, Buff, Lob }

    [System.Serializable]
    public class ActionVisuals
    {
        public VfxKind Kind = VfxKind.Auto;
        [Tooltip("Its colour (also an aura's dome). Used when Kind isn't Auto.")]
        public Color Color = Color.white;
        [Tooltip("Line width of tracers, bolts, slashes and beams.")]
        public float Width = 0.06f;
        [Tooltip("Tracer: carries on past the target (shots that pierce cover).")]
        public bool Pierce;
        [Tooltip("Its projectiles are glowing balls (their size: ProjectileRadius) instead of barbs (the Forsaken's Divulge and Fray The Mind).")]
        public bool Orb;

        public ActionVisuals() { }
        public ActionVisuals(VfxKind kind, Color color, float width = 0.06f, bool pierce = false) { Kind = kind; Color = color; Width = width; Pierce = pierce; }
        public bool IsSet { get { return Kind != VfxKind.Auto; } }
    }

    /// <summary>
    /// Author-time data for one action (basic attack, ability, etc.).
    /// Numbers live here; special rules (e.g. Snipe cancels when line of
    /// sight is lost) live in an ActionBehavior selected by BehaviorId.
    /// Each field names the section the editor shows it in ([Section]): how they are grouped there is ActionSectionView's.
    /// The order here is only the order within a section, and the order assets are written in: a new field can go anywhere.
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/Action Definition")]
    public class ActionDefinition : ScriptableObject
    {
        [Section(ActionSection.Identity)] public string Id = "basic_attack";
        [Section(ActionSection.Identity)] public string DisplayName = "Attack";
        [Tooltip("The rules it plays by beyond its numbers (ActionBehaviors). It decides which specialist sections below apply.")]
        [BehaviorId] [Section(ActionSection.Identity)] public string BehaviorId = "basic_attack";
        [Tooltip("What the AI uses it for. Nothing ticked: worked out from its behavior and numbers (see AbilityRole).")]
        [Section(ActionSection.Identity)] public AbilityRole Roles = AbilityRole.None;
        [Tooltip("Player-facing text shown when hovering the ability in the orders panel.")]
        [TextArea(2, 5)]
        [Section(ActionSection.Text)] public string Description = "";
        [Tooltip("Extra information shown under the ability's stats when it is inspected (the battle popup and the campaign hover). Empty: nothing.")]
        [TextArea(2, 8)]
        [Section(ActionSection.Text)] public string Details = "";
        [Tooltip("Changes to the lines its hover popup shows (Windup, Damage, and the lines its behavior words, like Howl or Blink), found by the line's label. New Label empty: the label stays. Text empty: the worked-out value stays; {value} in it stands for that value. Hide: the line is left out.")]
        [Section(ActionSection.Text)] public List<TipOverride> TipOverrides = new List<TipOverride>();
        [Tooltip("Up to three stats shown big at the top of its popup, by their label as the popup shows them (Damage, Root Duration, Strikes...). Empty: picked from its numbers by how telling each kind is (StatKinds).")]
        [Section(ActionSection.Text)] public List<string> HeadlineStats = new List<string>();

        /// <summary>One change to a line of a hover popup: an ability's (TipOverrides) or an Etching's (EtchingDefinition.TipOverrides).</summary>
        [System.Serializable]
        public class TipOverride
        {
            [Tooltip("The label of the line to change, as the popup shows it before any change (Windup, Damage, Howl...).")]
            public string Label = "";
            [Tooltip("Its new label. Empty: unchanged.")]
            public string NewLabel = "";
            [Tooltip("Its new text. Empty: the worked-out value. {value} stands for that value (\"{value}, then it fades\").")]
            [TextArea(1, 3)] public string Text = "";
            [Tooltip("Leave the line out of the popup.")]
            public bool Hide;

            /// <summary>A popup line with 'overrides' applied: false if it is hidden, else 'label' and 'value' as they are to be shown.</summary>
            public static bool Apply(List<TipOverride> overrides, ref string label, ref string value)
            {
                if (overrides == null || overrides.Count == 0 || label == null) return true;
                foreach (var o in overrides)
                {
                    if (o == null || string.IsNullOrEmpty(o.Label) || !string.Equals(o.Label.Trim(), label.Trim(), System.StringComparison.OrdinalIgnoreCase)) continue;
                    if (o.Hide) return false;
                    if (!string.IsNullOrEmpty(o.Text)) value = o.Text.Replace("{value}", value ?? "");
                    if (!string.IsNullOrEmpty(o.NewLabel)) label = o.NewLabel;
                    return true;
                }
                return true;
            }
        }

        /// <summary>
        /// A popup line with this ability's TipOverrides applied: false if it is hidden, else 'label' and 'value' as they are
        /// to be shown. Every hover popup of an ability goes through this (AbilityTip.Add, the orders panel's own lines).
        /// </summary>
        public bool ApplyTipOverride(ref string label, ref string value) { return TipOverride.Apply(TipOverrides, ref label, ref value); }

        [Tooltip("What its windup bar reads while it winds up (Grasp and Impel: Grasp). Empty: Display Name.")]
        [Section(ActionSection.Presentation)] public string WindupName = "";

        /// <summary>The name its windup bar shows: WindupName, else DisplayName.</summary>
        public string WindupLabel { get { return string.IsNullOrEmpty(WindupName) ? DisplayName : WindupName; } }

        // ---- Targeting
        [Section(ActionSection.Targeting)] public TargetType Targeting = TargetType.Enemy;
        [Section(ActionSection.Targeting)] public float Range = 15f;
        [Section(ActionSection.Targeting)] public bool IsRanged = true;          // ranged attacks are affected by cover exposure
        [Tooltip("Unit-targeted (Ally / AnyUnit) abilities only: the user can't pick itself.")]
        [Section(ActionSection.Targeting)] public bool CannotTargetSelf = false;
        [Tooltip("Above 0: after the unit, the player also picks a point within this many metres of it (Wrinkles of Reality's teleport).")]
        [Section(ActionSection.Targeting)] public float DestinationRange = 0f;

        // ---- Timing (seconds, before the unit's ActionSpeed is applied)
        [Section(ActionSection.Timing)] public float Windup = 0.5f;
        [Section(ActionSection.Timing)] public float Recovery = 0.5f;
        [Section(ActionSection.Timing)] public float Cooldown = 0f;

        // ---- Resources
        [Tooltip("Only usable while the actor has this status (e.g. Final Cut needs 'trance'). Several, separated by '|': any one will do (Fatebreak: 'trance|wrath').")]
        [Section(ActionSection.Requirements)] public string RequiredStatus = "";
        [Section(ActionSection.Requirements)] public bool ConsumesRequiredStatus = false;
        [Tooltip("The required status must be tied to this order's target (its TargetId, set by SelfStatusesOnHit): the follow-up only goes at the unit the opener hit (Fate Encumbers Its Prey).")]
        [Section(ActionSection.Requirements)] public bool RequiredStatusOnTarget = false;
        [Tooltip("Consume the required status(es) when the action lands instead of when its windup starts (so it still counts for the hit).")]
        [Section(ActionSection.Requirements)] public bool ConsumeOnResolve = false;

        // ---- Offense
        [Section(ActionSection.Hit)] public ImpactType Impact = ImpactType.Light;
        [Tooltip("How its windup shows (the bar and text over the unit, the ring at its feet). Auto: Heavy only for a Heavy attack that deals damage or stuns. Light / Heavy: shown that way whatever it does (flavour), its impact unchanged.")]
        [Section(ActionSection.Presentation)] public WindupDisplay WindupDisplay = WindupDisplay.Auto;

        /// <summary>Is it an attack on enemies (damage or a stun, at enemies or an area)? Its windup can show as Heavy (Auto).</summary>
        public bool IsAttack
        {
            get
            {
                bool attack = Damage > 0f || StunDuration > 0f;
                bool atEnemies = Targeting == TargetType.Enemy || Targeting == TargetType.Position || Targeting == TargetType.AnyUnit || (Targeting == TargetType.Self && Shape != AreaShape.None);
                return attack && atEnemies;
            }
        }

        /// <summary>Does its windup show as Heavy (the big orange bar, the reversed ring)? WindupDisplay, or with Auto a Heavy attack.</summary>
        public bool ShowsHeavyWindup
        {
            get { return WindupDisplay == WindupDisplay.Heavy || (WindupDisplay == WindupDisplay.Auto && Impact == ImpactType.Heavy && IsAttack); }
        }

        /// <summary>Does its channel show as Heavy (like a Heavy windup)? One that ends in the ability's hit, where that hit is Heavy.</summary>
        public bool ShowsHeavyChannel
        {
            get { return ShowsHeavyWindup && ChannelEndsInHit; }
        }

        /// <summary>Does it channel toward a hit of its own at the end?</summary>
        public bool ChannelEndsInHit { get { return ChannelSeconds > 0f && ActionBehaviors.Get(BehaviorId).ChannelEndsInHit(this); } }

        [Section(ActionSection.Hit)] public float Damage = 10f;
        [Section(ActionSection.Hit)] public float BaseAccuracy = 1f;
        [Section(ActionSection.Hit)] public float StunDuration = 0.5f;
        [Section(ActionSection.Hit)] public float StrainOnTarget = 0f;     // strain added to units this action HITS (0 for most actions)
        [Section(ActionSection.Cost)] public float StrainOnSelf = 0f;       // strain the user gains for using it; negative relieves strain (behaviors may discount it)
        [Tooltip("Health the user pays to start it (Etching of Voracity). It can't be used with this much health or less.")]
        [Section(ActionSection.Cost)] public float HealthCost = 0f;
        [Tooltip("HYSTERIA the user gains each time it uses this (the Forsaken's Devour); nothing outside Diverged form.")]
        [Min(0)] [Section(ActionSection.Forms)] public int HysteriaOnUse = 0;
        [Tooltip("May be used past max strain; if its strain cost takes the user over max, the user Unravels as soon as it lands (Praa's Truth).")]
        [Section(ActionSection.Cost)] public bool UnravelsOverMaxStrain = false;
        [Section(ActionSection.Hit)] public bool PiercesTerrain = false;   // ignores cover exposure
        [Section(ActionSection.Hit)] public float BlockPierce = 0f;        // 0.5 = ignores half of the target's block
        [Tooltip("Damage multiplier against a target that is stunned when the hit lands (Lethal Prescience: 3). 1 = none.")]
        [Section(ActionSection.Hit)] public float StunnedDamageMultiplier = 1f;
        [Tooltip("Its own chance to strike critically (0.5: 50%). Schemas and Etchings add to it.")]
        [Range(0f, 1f)] [Section(ActionSection.Hit)] public float CritChance = 0f;
        [Tooltip("How much more its critical strikes deal (1: double).")]
        [Min(0f)] [Section(ActionSection.Hit)] public float CritDamage = 0f;

        // ---- Forms (the Forsaken)
        [Tooltip("The Forsaken's other form of this ability: while Diverged, this one is swapped for it (Divulge -> Devour). Empty: the same in both forms.")]
        [Section(ActionSection.Forms)] public ActionDefinition DivergedVersion;
        [Tooltip("Only usable in this form of the Forsaken's (Any: either).")]
        [Section(ActionSection.Forms)] public FormLock Form = FormLock.Any;

        // ---- Area (area_attack / trap)
        [Section(ActionSection.Area)] public AreaShape Shape = AreaShape.None;
        [Tooltip("Cone shape: how wide it opens, in degrees (AreaRadius is how far it reaches).")]
        [Section(ActionSection.Area)] public float ConeAngle = 90f;
        [Section(ActionSection.Area)] public float AreaRadius = 0f;         // circle radius, or a trap's trigger radius
        [Section(ActionSection.Area)] public float LineWidth = 1f;          // line length is Range
        [Tooltip("Dome height for an aura (with AreaRadius as its radius): how far above the user's feet it reaches.")]
        [Section(ActionSection.Area)] public float AreaHeight = 0f;

        // ---- Aura (a dome around the user: behavior aura)
        [Tooltip("Held by every unit inside the dome (AreaRadius wide, AreaHeight tall, centred on the user and moving with it) for as long as it is inside and the dome lasts. Each one's AppliesTo picks allies or enemies; the user itself is left out. Durations are ignored.")]
        [Section(ActionSection.Aura)] public List<StatusSpec> AuraStatuses = new List<StatusSpec>();
        [Tooltip("How long the dome lasts once the action lands. A channeled action's dome lasts as long as the channel instead.")]
        [Section(ActionSection.Aura)] public float AuraSeconds = 0f;
        [Tooltip("The dome is left on the ground at the target point (a zone: Abstract Decay) instead of moving with the user.")]
        [Section(ActionSection.Aura)] public bool AuraAtTarget = false;
        [Tooltip("A zone that stays its whole time even once its user is dead (PURPOSE), as wide as it was when it was left.")]
        [Section(ActionSection.Aura)] public bool AuraOutlivesUser = false;
        [Tooltip("Damage per second to every enemy inside the dome (no hit roll).")]
        [Section(ActionSection.Aura)] public float AuraDamagePerSecond = 0f;
        [Tooltip("Strain per second added to every enemy inside the dome.")]
        [Section(ActionSection.Aura)] public float AuraStrainPerSecond = 0f;
        [Tooltip("Each second the dome has been up adds this share to its damage per second (Baneful Domain: 0.2 = +20% a second).")]
        [Section(ActionSection.Aura)] public float AuraDamageGrowth = 0f;
        [Tooltip("An always-on ability: never ordered; its dome is up around the unit from the start of the battle (or its arrival) until it dies (Wasteful Thought).")]
        [Section(ActionSection.Aura)] public bool InnatePassive = false;

        // ---- Summon (behavior summon)
        [Tooltip("The unit it brings into the battle, on the user's side.")]
        [Section(ActionSection.Summon)] public UnitDefinition SummonUnit;
        [Tooltip("Units it brings in, one of each (Split The Minds' parts).")]
        [Section(ActionSection.Summon)] public List<UnitDefinition> SummonUnits = new List<UnitDefinition>();
        [Tooltip("Statuses a hit can put on its target: one of them, picked at random, with each hit (Joyous Dance).")]
        [Section(ActionSection.Statuses)] public List<StatusSpec> RandomStatusesOnHit = new List<StatusSpec>();
        [Min(0)] [Section(ActionSection.Summon)] public int SummonCount = 0;
        [Tooltip("Summons on the player's side are played by this AI style (UnitAIs: seek_strike chases the nearest enemy with its basic attack) instead of being ordered by the player. Empty: the player orders them.")]
        [AIStyle] [Section(ActionSection.Summon)] public string SummonAIStyle = "";

        // ---- Guard break
        [Tooltip("Above 0: when it lands, the target's Block comes down and can't be used for this many seconds (Stutter).")]
        [Section(ActionSection.GuardBreak)] public float GuardBreakSeconds = 0f;

        // ---- Cooldown
        [Tooltip("The battle starts with it on cooldown (Tear Apart Reality).")]
        [Section(ActionSection.Timing)] public bool StartsOnCooldown = false;
        [Tooltip("Each point of damage its unit takes (after block) takes this many seconds off its cooldown (Mental Overload: 0.05).")]
        [Min(0f)] [Section(ActionSection.Timing)] public float CooldownPerDamageTaken = 0f;

        // ---- Channel
        [Tooltip("Above 0: once it lands, the user channels it for up to this many seconds, then recovers (Recovery). A channel can't be cancelled, the user can't do anything else meanwhile (the AI never cancels one either), and any damage or stun breaks it.")]
        [Section(ActionSection.Channel)] public float ChannelSeconds = 0f;
        [Tooltip("The channel comes first and the ability lands when it runs its course: a broken channel lands nothing (Cataclysm, Worldpiercer). Off: it lands, then the user channels.")]
        [Section(ActionSection.Channel)] public bool LandsAfterChannel = false;
        [Tooltip("Extra damage: this share of the target's missing health (Witness To The End: 0.2), added to Damage before multipliers and block.")]
        [Section(ActionSection.Hit)] public float MissingHealthDamage = 0f;
        [Tooltip("The channel also breaks when its target unit leaves the user's sight or Range.")]
        [Section(ActionSection.Channel)] public bool ChannelNeedsSight = false;
        [Tooltip("Damage on the user doesn't break the channel (it still ends if the user is stunned or dies).")]
        [Section(ActionSection.Channel)] public bool ChannelIgnoresDamage = false;

        // ---- Aerial slam (behavior aerial_slam: DisplaceDistance is the height)
        [Tooltip("Seconds rising with the target, hanging at the top, and slamming down.")]
        [Section(ActionSection.AerialSlam)] public float AirRiseSeconds = 0.75f;
        [Section(ActionSection.AerialSlam)] public float AirHoldSeconds = 0.75f;
        [Section(ActionSection.AerialSlam)] public float AirSlamSeconds = 0.5f;

        // ---- Support
        [Section(ActionSection.Support)] public float Heal = 0f;
        [Section(ActionSection.Support)] public DisplaceMode Displace = DisplaceMode.None;   // TowardSource applies on hit; AwayFromEnemies via heal_displace
        [Section(ActionSection.Support)] public float DisplaceDistance = 0f;

        // ---- Statuses
        [Section(ActionSection.Statuses)] public List<StatusSpec> SelfStatuses = new List<StatusSpec>();
        [Tooltip("Apply SelfStatuses when the windup starts instead of when the action resolves.")]
        [Section(ActionSection.Statuses)] public bool SelfStatusesOnWindup = false;
        [Tooltip("Applied to each unit this action hits (or that springs this trap). Each one's AppliesTo can limit it to allies or enemies.")]
        [Section(ActionSection.Statuses)] public List<StatusSpec> TargetStatusesOnHit = new List<StatusSpec>();
        [Tooltip("Statuses the user gains when this lands on an enemy (blocked hits count; dodged or missed ones don't): Spark the Flame opening Light the Pyre.")]
        [Section(ActionSection.Statuses)] public List<StatusSpec> SelfStatusesOnHit = new List<StatusSpec>();
        [Tooltip("Put on the target unit while the windup runs, and taken off when it lands or is interrupted (Fatebreak's slow). Durations are ignored.")]
        [Section(ActionSection.Statuses)] public List<StatusSpec> TargetStatusesDuringWindup = new List<StatusSpec>();
        [Tooltip("Put on the user while the windup runs, and taken off when it lands or is interrupted (Hidden Strike's stealth). Durations are ignored.")]
        [Section(ActionSection.Statuses)] public List<StatusSpec> SelfStatusesDuringWindup = new List<StatusSpec>();

        // ---- Traps
        [Section(ActionSection.Traps)] public float TrapArmDelay = 1f;
        [Section(ActionSection.Traps)] public float TrapLifetime = 30f;

        // ---- Linked action
        [Tooltip("The action a stance or reaction fires: Take Aim's Snipe, Retaliate's free shot.")]
        [Section(ActionSection.LinkedAction)] public ActionDefinition LinkedAction;

        // ---- Schemas
        [Tooltip("The Schemas it gives its user (gain_schema), or picks from (random_schemas).")]
        [Section(ActionSection.Schemas)] public List<SchemaDefinition> Schemas = new List<SchemaDefinition>();

        // ---- Charge (IsCharge)
        [Tooltip("Using it starts a charge: the unit can only keep charging or release it, targeting at release. Any unshielded damage breaks the charge.")]
        [Section(ActionSection.Charge)] public bool IsCharge = false;
        [Section(ActionSection.Charge)] public float MaxChargeSeconds = 2f;          // power stops growing here (the drain goes on)
        [Section(ActionSection.Charge)] public float ChargeStrainPerSecond = 0f;     // resource drained while charging
        [Section(ActionSection.Charge)] public float ChargeHealthPerSecond = 0f;
        [Tooltip("Damage and stun multipliers at full charge (1 = none); they grow linearly with charge time.")]
        [Section(ActionSection.Charge)] public float ChargeDamageMultiplier = 1f;
        [Section(ActionSection.Charge)] public float ChargeStunMultiplier = 1f;
        [Tooltip("Heal multiplier at full charge (charged_heal: Deluge of Creation).")]
        [Section(ActionSection.Charge)] public float ChargeHealMultiplier = 1f;

        // ---- Weakpoints (BattleSimulation, Weakpoints.cs)
        [Tooltip("Weakpoints it opens on the unit it hits (or is used on), the first on the side away from its user. They last Weakpoint Seconds.")]
        [Range(0, 4)] [Section(ActionSection.Weakpoints)] public int WeakpointsOnTarget = 0;
        [Tooltip("Weakpoints it opens on its user for as long as it winds up, the first behind it.")]
        [Range(0, 4)] [Section(ActionSection.Weakpoints)] public int WeakpointsOnSelfDuringWindup = 0;
        [Tooltip("Weakpoints it opens on its user as it starts, lasting Weakpoint Seconds whatever the windup does.")]
        [Range(0, 4)] [Section(ActionSection.Weakpoints)] public int WeakpointsOnSelf = 0;
        [Tooltip("How long the timed ones last. 0: the battle's default (1.5s).")]
        [Min(0f)] [Section(ActionSection.Weakpoints)] public float WeakpointSeconds = 0f;
        [Tooltip("Each hit of it breaks this many of the target's weakpoints at random, from any side (area abilities break none otherwise).")]
        [Range(0, 4)] [Section(ActionSection.Weakpoints)] public int BreaksWeakpoints = 0;

        // ---- Follow-up
        [Tooltip("Abilities this one opens (its follow-up chain): they come with it in any loadout, so unlocking it unlocks them (Destiny Closes In).")]
        [Section(ActionSection.Links)] public List<ActionDefinition> FollowUps = new List<ActionDefinition>();
        [Tooltip("While this is the last ability the unit used, Space re-casts it (same target) and its button is highlighted.")]
        [Section(ActionSection.Links)] public bool IsFollowup = false;
        [Tooltip("The name its button shows at each later stage of a staged follow-up, in order (Scepter Of Tyranny: of Neglect, of Insanity). Empty: always Display Name.")]
        [Section(ActionSection.Links)] public List<string> StageNames = new List<string>();
        [Tooltip("Chain: right after it, it can be used this many more times in a row on the same target (each within ChainWindow seconds of the last one's recovery), ignoring its cooldown, for ChainCostMultiplier of its strain. 0 = no chain. Behavior chain_attack.")]
        [Section(ActionSection.Links)] public int ChainFollowups = 0;
        [Section(ActionSection.Links)] public float ChainCostMultiplier = 1f;
        [Section(ActionSection.Links)] public float ChainWindow = 1f;

        // ---- Projectiles (abilities that fire them: ProjectileBehavior)
        [Tooltip("Speed (m/s) a projectile leaves at.")]
        [Min(0.1f)] [Section(ActionSection.Projectiles)] public float ProjectileSpeed = 7f;
        [Tooltip("Speed (m/s) it gains every second in flight, up to Projectile Max Speed (0: steady).")]
        [Min(0f)] [Section(ActionSection.Projectiles)] public float ProjectileAcceleration = 16f;
        [Min(0.1f)] [Section(ActionSection.Projectiles)] public float ProjectileMaxSpeed = 26f;
        [Tooltip("Its size: the radius (m) within which it touches a body, and how big it is drawn.")]
        [Min(0.01f)] [Section(ActionSection.Projectiles)] public float ProjectileRadius = 0.3f;
        [Tooltip("Seconds it flies before it falls apart unspent.")]
        [Min(0.05f)] [Section(ActionSection.Projectiles)] public float ProjectileLifetime = 4f;
        [Tooltip("What it steers toward: None flies straight; Target the unit it was fired at; Closest Enemy whichever enemy is nearest it, picked afresh as it flies. A homing one fizzles on cover and terrain.")]
        [Section(ActionSection.Projectiles)] public ProjectileHoming ProjectileHoming = ProjectileHoming.ClosestEnemy;
        [Tooltip("Homing: seconds it flies as launched before it starts to steer.")]
        [Min(0f)] [Section(ActionSection.Projectiles)] public float ProjectileHomingDelay = 0.25f;
        [Tooltip("Homing power: degrees a second it can turn toward what it homes on.")]
        [Min(0f)] [Section(ActionSection.Projectiles)] public float ProjectileTurnRate = 200f;
        [Tooltip("Homing power gained: degrees a second added to its turn rate every second it steers (it locks on harder).")]
        [Min(0f)] [Section(ActionSection.Projectiles)] public float ProjectileTurnGrowth = 500f;

        // ---- Linked
        [Tooltip("Abilities this one links to. Once it lands, each can be used straight after it, at any target, with no time limit, as long as the unit uses no other ability first (walking, dashing and waiting don't count). Unlike Follow Ups, no window and no same-target rule. They come with it in any loadout. It may link to itself (Sever: each use in a row is stronger).")]
        [Section(ActionSection.Links)] public List<ActionDefinition> LinkedAbilities = new List<ActionDefinition>();
        [Tooltip("Usable only as a linked ability: straight after one that links to it (Fate Encumbers Its Prey after Destiny Closes In).")]
        [Section(ActionSection.Links)] public bool RequiresLink = false;

        // ---- Transcend
        [Tooltip("Hold the ability's button to Transcend it: a stronger version (its behavior decides how) for TranscendStrain extra strain.")]
        [Section(ActionSection.Transcend)] public bool CanTranscend = false;
        [Section(ActionSection.Transcend)] public float TranscendStrain = 15f;
        [Tooltip("Windup multiplier when Transcended (Praa's Truth: 0 = instant). 1 = unchanged.")]
        [Section(ActionSection.Transcend)] public float TranscendWindupMultiplier = 1f;
        [Tooltip("Its cooldown when Transcended, in seconds, in place of Cooldown (Unsigned Rebuttal: 4). -1 = unchanged.")]
        [Section(ActionSection.Transcend)] public float TranscendCooldown = -1f;
        [Tooltip("Its recovery when Transcended, in seconds, in place of Recovery (Block: 1). -1 = unchanged.")]
        [Section(ActionSection.Transcend)] public float TranscendRecovery = -1f;

        // ---- Presentation
        [Tooltip("Its button's picture in the order panel: alone in the top row (the basic attack, Dash, the guard, abilities had for now), over a small line of its name for the class's abilities. Empty: the name is shown.")]
        [Section(ActionSection.Presentation)] public Texture2D Icon;
        [Tooltip("Signature move: the cinematic camera always films it, in battle and in replays, and slows time around its impact.")]
        [Section(ActionSection.Presentation)] public bool ExtraCinematic = false;
        [Tooltip("How it looks when it lands (and its dome, for an aura). Kind Auto: worked out from the ability (shape, range, heal...).")]
        [Section(ActionSection.Presentation)] public ActionVisuals Visuals = new ActionVisuals();

        // ---- Interrupts
        // Rule: a Heavy impact that lands always cancels a windup; Light impacts do not.
        // These flags make THIS action's windup more fragile (e.g. Tracking Shot).
        [Section(ActionSection.Timing)] public bool InterruptedByDamage = false;      // broken by any landed hit, even Light
        [Section(ActionSection.Timing)] public bool InterruptedByStun = false;        // broken by any stun

        // ---- Behavior numbers
        [Tooltip("Numbers its behavior has of its own (Rapid Slices' follow-up discount, Bash's wall bonus...), by key; any left out keep the behavior's default. The Tuning & Text window lists them.")]
        [Section(ActionSection.BehaviorNumbers)] public List<BehaviorParam> Params = new List<BehaviorParam>();


        /// <summary>RequiredStatus split on '|' (empty if none): the actor needs any one of them.</summary>
        public string[] RequiredStatuses()
        {
            if (string.IsNullOrEmpty(RequiredStatus)) return System.Array.Empty<string>();
            var parts = RequiredStatus.Split('|');
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            return parts;
        }
    }
}
