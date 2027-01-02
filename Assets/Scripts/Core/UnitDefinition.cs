using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>What a Makina does when its strain reaches maximum (UnitDefinition.AtMaxStrain).</summary>
    public enum MaxStrainRule
    {
        Break,         // it breaks (dies): the Strategist's Makina
        ChangeSides,   // it goes over to the squad's side (the Obliterator); an Unravel sends it back
        Nothing,       // nothing happens (Convergence): an Unravel still can
    }

    /// <summary>What kind of map objective one is (UnitDefinition.Category): the mission builder never puts two of a kind in a
    /// mission of two. Assets save the number: new ones go at the end.</summary>
    public enum ObjectiveCategory
    {
        Objective,   // something to go and deal with (the Obliterator, the Omen, the Totalizer)
        Disruptor,   // something that changes the fight around it (Convergence, Fifth Notion, the Martyr)
    }

    /// <summary>What a class is like to play, each from 1 to 5 (class selection's radar chart). 0: not rated.</summary>
    [System.Serializable]
    public class ClassRatings
    {
        [Range(0, 5)] public int Utility, Offense, Defense, Complexity, Speed;
        public bool Rated { get { return Utility + Offense + Defense + Complexity + Speed > 0; } }
    }

    /// <summary>Author-time stat template. Copied into a runtime Unit at battle start.</summary>
    [CreateAssetMenu(menuName = "TacticsGame/Unit Definition")]
    public class UnitDefinition : ScriptableObject
    {
        [Tooltip("Stable id for saves (rosters name classes by it). Empty: the asset's name.")]
        public string Id = "";
        public string DisplayName;
        [Tooltip("A class of the squad's: how it is rated in class selection, 1 to 5 each (its radar chart). All 0: no chart.")]
        public ClassRatings Ratings = new ClassRatings();
        public float MaxHealth = 100f;
        public float BaseDodge = 0.1f;
        public float BaseBlock = 0f;
        public float MaxStrain = 100f;
        [Tooltip("Strain shed per second once the unit has gone StrainRecoveryDelay seconds without gaining any.")]
        public float StrainRecoveryPerSecond = 6f;
        public float StrainRecoveryDelay = 1f;
        public float ActionSpeed = 1f;     // scales windup/recovery (2 = twice as fast)
        public float MoveSpeed = 4f;
        public float DashDistance = 3f;
        public float EyeHeight = 1.6f;
        public float BodyHeight = 1.8f;
        public float BodyRadius = 0.4f;    // units block line of sight; bigger units block more
        [Tooltip("Enemies: seconds it takes to react to standing in an area attack's windup or a projectile's path, before it tries to get out of the way (rolled each time: x0.5-1.5 for areas, x1-2 for projectiles). See BattleSimulation.Evasion.")]
        [Min(0f)] public float ReactionSpeed = 0.25f;
        [Tooltip("Always-available fallback attack (no cooldown or cost). Added after Actions.")]
        public ActionDefinition BasicAttack;
        [Tooltip("A Makina: a construct the player orders, but which can't move, Block or Dash, only Waits (no Clear Mind), gains Strain Per Second, and breaks at max strain (BattleSimulation, Makina.cs).")]
        public bool Makina;
        [Tooltip("It has no Block (no guard in its kit, whatever Universal holds), so it never guards (the Howler).")]
        public bool CannotBlock;
        [Tooltip("It can't Focus: a Wait is only a pause, never Clear Mind (the Howler).")]
        public bool CannotFocus;
        [Tooltip("It can't walk (a Makina can't either). It can still be moved by others.")]
        public bool CannotMove;
        [Tooltip("It has no Dash.")]
        public bool CannotDash;
        [Tooltip("It has no Transcended Move (nor has anything that flies, can't move, or is a Makina).")]
        public bool CannotTranscendMove;
        [Tooltip("It never dodges: no dodge rolls at all, whatever raises its dodge.")]
        public bool CannotDodge;
        [Tooltip("A map objective (the Omen): placed on a map with the Map Builder rather than listed in an encounter, and it doesn't count toward victory (the battle is won with only objectives left).")]
        public bool MapObjective;
        [Tooltip("Strain it gains every second, always (a Makina's decay). 0: none.")]
        [Min(0f)] public float StrainPerSecond = 0f;
        [Header("Map objective rules")]
        [Tooltip("A Makina that can walk (Convergence); every other Makina rule still holds.")]
        public bool MakinaWalks;
        [Tooltip("A Makina at max strain: Break (dies), ChangeSides (goes over to the squad: the Obliterator; an Unravel sends it back), or Nothing.")]
        public MaxStrainRule AtMaxStrain = MaxStrainRule.Break;
        [Tooltip("The squad's units within Proximity Radius of it, while it isn't on their side, have this ability for as long as they stay (the Obliterator's Overwrite).")]
        public ActionDefinition ProximityAction;
        [Min(0f)] public float ProximityRadius = 5f;
        [Tooltip("Cast for it instead of dying, once: the killing blow leaves it at 1 health (Convergence: ANAMNESIS).")]
        public ActionDefinition LastStandAction;
        [Tooltip("Cast for it, once, when its health drops low, whatever was holding it (a unit with the Ascension passive: the Monarch's DESPERATE ASCENSION). Never ordered.")]
        public ActionDefinition LowHealthAction;
        [Tooltip("How big a part of an enemy force it is: the same points as its Cost in the Mission Builder. AIs read it (the Exemplar).")]
        [Min(0)] public int PointCost;
        [Tooltip("A storm around it this wide (Convergence's Mnemonic Storm): sight can't pass in or out of it, and squad and enemy units that die in it rise as Revive As on the enemies' side. 0: none. An Unravel blows it away for the length of the Unravel's stun.")]
        [Min(0f)] public float StormRadius;
        [Tooltip("What a unit that dies in its storm rises as (a Wraith).")]
        public UnitDefinition ReviveAs;
        [Tooltip("The share of the fallen unit's maximum health and strain the risen one has.")]
        [Range(0f, 1f)] public float ReviveShare = 0.5f;
        [Tooltip("A storm never raises it (Wraiths, raised or not).")]
        public bool CannotBeRevived;
        [Tooltip("The storm AI (Convergence): it keeps within this many metres of the map's centre.")]
        [Min(0f)] public float WanderRadius = 30f;
        [Tooltip("Statuses it comes onto the field with, at the start of the battle or when it arrives (Convergence: HIDDEN for its first 10s).")]
        public List<StatusSpec> StartingStatuses = new List<StatusSpec>();
        [Tooltip("A map objective on no side (Convergence): placed on the neutral side (Rogue), everyone's enemy.")]
        public bool NeutralObjective;
        [Tooltip("A map objective with no body (Fifth Notion): it isn't placed on the map; the conditions it brings (its Rules in the Mission Builder) are the objective.")]
        public bool Bodiless;
        [Tooltip("An objective carried by one of the mission's enemies (Fifth Notion): the mission builder only picks it with an enemy costing at least this many points in the mission, and it costs its own points plus Carrier Cost Share of that enemy's (rounded up). 0: no carrier.")]
        [Min(0)] public int CarrierMinCost;
        [Range(0f, 1f)] public float CarrierCostShare = 0.5f;
        [Tooltip("A map objective: max health it gains for every mission the squad got through before the one it spawns in (mission 1: +0, mission 2: +1x, mission 3: +2x).")]
        [Min(0f)] public float HealthPerMission = 10f;

        [Tooltip("A map objective: max Strain it gains for every mission the squad got through before the one it spawns in, as Health Per Mission.")]
        [Min(0f)] public float StrainPerMission = 0f;
        [Tooltip("A map objective's category. A mission with two objectives gets one of each.")]
        public ObjectiveCategory Category = ObjectiveCategory.Objective;

        /// <summary>The max health a map objective spawning in mission 'missionIndex' (0: the first) gains (HealthPerMission).</summary>
        public float ObjectiveHealthBonus(int missionIndex) { return MapObjective ? HealthPerMission * Mathf.Max(0, missionIndex) : 0f; }

        /// <summary>The max strain it gains the same way (StrainPerMission).</summary>
        public float ObjectiveStrainBonus(int missionIndex) { return MapObjective ? StrainPerMission * Mathf.Max(0, missionIndex) : 0f; }

        [Tooltip("What its Strain is called on screen (the Forsaken: Entropy). Empty: Strain. It works as Strain whatever its name.")]
        public string StrainName = "";
        [Tooltip("Etching ids it is never offered (the Forsaken: those that Unravel or spend past maximum strain).")]
        public List<string> ExcludedEtchings = new List<string>();
        [Tooltip("The Forsaken: the ability cast for it when its strain (Entropy) reaches maximum, which turns it Diverged (NEUROSIS). Never ordered.")]
        public ActionDefinition DivergeAction;
        [Tooltip("The Forsaken: the ability cast for it when its Entropy runs out while Diverged, which turns it Composed again (REGRESSION). Never ordered.")]
        public ActionDefinition RegressAction;
        [Tooltip("The Forsaken: the ability cast for it once its HYSTERIA reaches the limit, as soon as it can act (SHATTERED MIND), which makes it INSANE. Never ordered. Empty: INSANE at once.")]
        public ActionDefinition InsanityAction;
        [Header("Execution (ExecutionSystem): its part when the squad finishes the last enemy off. Never ordered.")]
        [Tooltip("What it does when its blow set the execution off (a behavior exec_...). Only a class with all three takes part.")]
        public ActionDefinition ExecutionStarter;
        [Tooltip("What it does in between.")]
        public ActionDefinition ExecutionFollowup;
        [Tooltip("What it kills the enemy with.")]
        public ActionDefinition ExecutionFinisher;

        /// <summary>Has it a part to play in an execution?</summary>
        public bool CanExecute { get { return ExecutionStarter != null && ExecutionFollowup != null && ExecutionFinisher != null; } }

        /// <summary>Its execution abilities (those it has).</summary>
        public IEnumerable<ActionDefinition> ExecutionActions()
        {
            if (ExecutionStarter != null) yield return ExecutionStarter;
            if (ExecutionFollowup != null) yield return ExecutionFollowup;
            if (ExecutionFinisher != null) yield return ExecutionFinisher;
        }

        [Tooltip("What this class is good at, shown when the player inspects it on the class selection screen.")]
        [TextArea(3, 8)] public string Description = "";
        [Tooltip("The universal Block (shared asset). Added after BasicAttack.")]
        public ActionDefinition Universal;
        [Tooltip("The universal Dash (shared asset; key G). Every unit has it alongside Block.")]
        public ActionDefinition Dash;
        [Header("Flying")]
        [Tooltip("It flies: it moves about in the air and never touches the ground unless it is stunned. Damage can't knock it down.")]
        public bool Flies;
        [Tooltip("How high above the highest thing (ground or cover) at the point it hovers over it likes to be (m). It flies there diagonally, at its move speed.")]
        public float FlightHeight = 4f;
        [Tooltip("The highest it can fly (m above the map's base ground).")]
        public float MaxFlightHeight = 10f;
        [Tooltip("The closest it comes to the ground or cover under it (m). Counts for more than Max Flight Height where they conflict.")]
        public float MinGroundClearance = 2f;
        public List<ActionDefinition> Actions = new List<ActionDefinition>();
        [Tooltip("Its always-on traits (Passives, ContentIds.Passives).")]
        [PassiveId] public List<string> Passives = new List<string>();
        [Tooltip("How the AI plays this unit: a style (UnitAIs), or auto to pick one from its abilities. Empty: the general BasicEnemyAI.")]
        [AIStyle] public string AIProfile = "";
        [Tooltip("How sharply the AI plays it (an AI Tactics tier: hazard awareness, spacing, evasion judgment, caution, opportunism, coordination). Empty: every knob at the middle.")]
        public AITacticsDefinition Tactics;
        [Tooltip("The numbers its AI style plays it by (an AI Style asset: distances, strain thresholds, what each choice is worth). Used only while the unit is played by that asset's style. Empty: the style's defaults.")]
        public AIStyleDefinition StyleWeights;
        [Tooltip("A boss: while any boss is in the battle, defeating every boss wins it, whatever else is left on the field (endless reinforcements).")]
        public bool Boss;
        public GameObject ViewPrefab;
        [Tooltip("Its 3D model (an imported FBX), shown in place of the placeholder capsule and props. Empty: the placeholder. Filled in on import for models under Assets/Models/<DisplayName>/ (UnitModelImport).")]
        public GameObject Model;
        [Tooltip("The model's Animator Controller: its clips played on battle events (UnitView's triggers). Made and kept up to date on import (UnitModelImport).")]
        public RuntimeAnimatorController ModelAnimations;
        [Tooltip("The pattern on the model's \"Etched\" material slot (dark lines on white), laid over the team's colour. Set on import from Assets/Models/<DisplayName>/<DisplayName>Etchings.png (UnitModelImport).")]
        public Texture2D ModelEtchings;
        [Tooltip("The Forsaken: the model of its Diverged form, shown in place of Model while Diverged. Filled in on import for models under Assets/Models/<DisplayName>Diverged/ (UnitModelImport).")]
        public GameObject DivergedModel;
        [Tooltip("The Diverged model's Animator Controller (UnitModelImport).")]
        public RuntimeAnimatorController DivergedAnimations;
        [Tooltip("Its silhouette, light on clear, for the battle's timeline and unit list. Empty: the unit's initials. Made from its look by Tools > Combat Test > Make Unit Icons.")]
        public Texture2D Icon;
    }
}
