using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// A permanent passive a squad member can take between missions (an asset under Assets/Etchings, in ProgressionConfig.Etchings's pool; see Progression). It can
    /// change the unit's stats (UnitModifiers), its abilities' numbers (ActionModifiers), give a rule of its own (Trait,
    /// with Params: see EtchingTraits) and pay ability points. Taking one twice stacks it: modifiers fold in again (two
    /// Multiply x0.7 are x0.49) and a Trait counts its copies.
    /// OneAbility: the ActionModifiers go on the ability picked for it, and only abilities that have one of the numbers
    /// they change can be picked (Stats.Has: no range Etching on an ability without a range).
    /// </summary>
    [CreateAssetMenu(menuName = "Tactics/Etching", fileName = "Etching")]
    public class EtchingDefinition : ScriptableObject
    {
        public string Id = "etching";
        public string Name = "Etching";
        [Tooltip("What it does, in words only: its numbers are shown in its popup's stats (EtchingNumbers), read off the fields below.")]
        [TextArea(2, 4)] public string Description = "";
        [Tooltip("Changes to the stat lines beside it on hover, found by the line's label. New Label empty: the label stays. Text empty: the worked-out value stays; {value} in it stands for that value. Hide: the line is left out.")]
        public List<ActionDefinition.TipOverride> TipOverrides = new List<ActionDefinition.TipOverride>();
        [Tooltip("What it is for: its outline colour and its hover animation.")]
        public EtchingCategory Category = EtchingCategory.Intricacy;
        [Tooltip("Its picture on tiles and cards (none: its initials).")]
        public Texture2D Icon;
        [Tooltip("How likely it is to be among the ones offered, against the others' weights.")]
        [Min(0f)] public float Weight = 1f;
        public EtchingScope Scope = EtchingScope.Unit;
        public List<Modifier> UnitModifiers = new List<Modifier>();
        [Tooltip("Unit scope: an empty Action Id changes every ability. One Ability: the Action Id is ignored; it goes on the picked ability.")]
        public List<ActionModifier> ActionModifiers = new List<ActionModifier>();
        [Tooltip("A rule of its own (EtchingTraits): closing_windup, compiled. Empty: none.")]
        [TraitId] public string Trait = "";
        [Tooltip("The Trait's numbers, by key (any left out keep EtchingTraits' default).")]
        public List<BehaviorParam> Params = new List<BehaviorParam>();
        [Tooltip("One Ability: gives that ability a Transcend (it must have none of its own), for GrantStrain extra strain.")]
        public TranscendGrant Grant = TranscendGrant.None;
        public float GrantStrain = 15f;
        [Tooltip("One Ability: gives that ability a follow-up (it must have none of its own), for FollowupStrain extra strain. Its numbers are Params.")]
        public FollowupGrant GrantsFollowup = FollowupGrant.None;
        public float FollowupStrain = 25f;
        [Tooltip("One Ability: changes used instead of Action Modifiers when the ability has none of the numbers they change (Imprinted Memory: no strain cost, so it sheds strain instead).")]
        public List<ActionModifier> FallbackActionModifiers = new List<ActionModifier>();
        [Tooltip("Abilities the unit loses, by behavior id (Witless: block; Dance Between Their Rage: dash).")]
        [BehaviorId] public List<string> RemovesBehaviors = new List<string>();

        [Header("Offers")]
        [Tooltip("Once a member has it, it is never offered to that member again. Off: it can be offered (and taken) any number of times.")]
        public bool OfferedOnce = false;

        [Header("A slot every unit has")]
        [Tooltip("Unit scope: aims it at the unit's ability in this slot, with no picking: its Action Modifiers with no Action Id, its " +
                 "granted Transcend and its Slot Replacement go on that ability (Basic: Basic Attack; Vault; Suppress: Block).")]
        public EtchingSlot Slot = EtchingSlot.None;
        [Tooltip("With a Slot: the ability that takes the place of the one in it (Suppress replaces the Block slot's guard).")]
        public ActionDefinition SlotReplacement;

        [Header("One Ability: what it can go on")]
        [Tooltip("The ability must have every one of these numbers (Go: Cooldown), as well as one its changes use.")]
        public List<ActionStat> RequiresStats = new List<ActionStat>();

        [Header("One Ability: conditional changes")]
        [Tooltip("When the When Modifiers are on its ability (AbilityCondition; numbers in Params: health_below, ready_share, seconds, uses).")]
        public AbilityCondition When = AbilityCondition.None;
        [Tooltip("Changes to its ability while the condition holds (an empty Action Id: that ability).")]
        public List<ActionModifier> WhenModifiers = new List<ActionModifier>();
        [Tooltip("While the condition holds the ability is EMPOWERED (its tile pulses). Off: the changes are just there (Burst).")]
        public bool WhenEmpowered = true;

        // ---- making one in code (the sim tests' fixtures: Tests/SimTests/Fixtures/TestEtchings.cs)

        /// <summary>How a new instance is made: ScriptableObject.CreateInstance in Unity. Code run outside Unity (tests) swaps it.</summary>
        public static System.Func<EtchingDefinition> Allocate = () => CreateInstance<EtchingDefinition>();

        /// <summary>A new Etching with the default values, then 'init' applied.</summary>
        public static EtchingDefinition Make(System.Action<EtchingDefinition> init)
        {
            var e = Allocate();
            e.SetDefaults();
            if (init != null) init(e);
            return e;
        }

        /// <summary>The field defaults, set explicitly (an instance made outside Unity skips field initialisers).</summary>
        private void SetDefaults()
        {
            Id = "etching"; Name = "Etching"; Description = ""; TipOverrides = new List<ActionDefinition.TipOverride>(); Category = EtchingCategory.Intricacy; Icon = null; Weight = 1f; Scope = EtchingScope.Unit;
            UnitModifiers = new List<Modifier>(); ActionModifiers = new List<ActionModifier>(); Trait = ""; Params = new List<BehaviorParam>();
            Grant = TranscendGrant.None; GrantStrain = 15f; GrantsFollowup = FollowupGrant.None; FollowupStrain = 25f;
            FallbackActionModifiers = new List<ActionModifier>(); RemovesBehaviors = new List<string>();
            OfferedOnce = false; Slot = EtchingSlot.None; SlotReplacement = null; RequiresStats = new List<ActionStat>();
            When = AbilityCondition.None; WhenModifiers = new List<ActionModifier>(); WhenEmpowered = true;
        }

        /// <summary>One Ability: can it go on 'a'? (The ability has at least one of the numbers it changes.)</summary>
        public bool CanEtch(ActionDefinition a)
        {
            if (Scope == EtchingScope.Unit || a == null) return false;
            if (RequiresStats != null) foreach (var s in RequiresStats) if (!Stats.Has(a, s)) return false;   // Go: only on one with a cooldown
            if (GrantsFollowup == FollowupGrant.Linked || GrantsFollowup == FollowupGrant.Auto) return CanLink(a);
            if (GrantsFollowup != FollowupGrant.None)
            {
                if (!CanGetFollowup(a)) return false;
                if (Grant == TranscendGrant.None) return true;
            }
            if (Grant != TranscendGrant.None)   // a Transcend only for one that has none, and that has what it changes
            {
                if (a.CanTranscend) return false;
                switch (Grant)
                {
                    case TranscendGrant.DodgeOnCast: return true;   // anything can be cast
                    case TranscendGrant.ShieldOnCast: return true;   // anything can be cast
                    case TranscendGrant.CritChance: return a.Damage > 0f;   // only what deals damage can strike critically
                    case TranscendGrant.BreakWeakpoints: case TranscendGrant.ExposeWeakpoints: return a.Damage > 0f;   // through its hits
                    case TranscendGrant.UnstoppableWindup: case TranscendGrant.QuickWindup: return Stats.Has(a, ActionStat.Windup);
                    case TranscendGrant.NoRecovery: return Stats.Has(a, ActionStat.Recovery);
                    default: return Stats.Has(a, ActionStat.Cooldown);
                }
            }
            if (FallbackActionModifiers != null && FallbackActionModifiers.Count > 0) return true;   // something for any ability
            foreach (var m in ActionModifiers) if (Stats.Has(a, m.Stat)) return true;
            if (When != AbilityCondition.None && WhenModifiers != null)
                foreach (var m in WhenModifiers) if (Stats.Has(a, m.Stat)) return true;   // only changes while EMPOWERED (Wait, Go, Emergency)
            return false;
        }

        /// <summary>The ability 'def' has in this Etching's Slot (null: no Slot, or it has none there).</summary>
        public ActionDefinition SlotAbility(UnitDefinition def)
        {
            if (def == null) return null;
            switch (Slot)
            {
                case EtchingSlot.BasicAttack: return def.BasicAttack;
                case EtchingSlot.Block: return def.Makina || def.CannotBlock ? null : def.Universal;
                case EtchingSlot.Dash: return def.Makina || def.CannotDash ? null : def.Dash;
                case EtchingSlot.Vault: return def.Makina || def.CannotMove || def.Flies ? null : def.Vault;
            }
            return null;
        }

        /// <summary>The conditional changes it gives ability 'actionId' (When, WhenModifiers, Params), as a unit carries them.</summary>
        public GrantedCondition ConditionFor(string actionId, int slot)
        {
            var mods = new List<ActionModifier>();
            if (WhenModifiers != null) foreach (var m in WhenModifiers) mods.Add(new ActionModifier(actionId, m.Stat, m.Op, m.Value));
            return new GrantedCondition { ActionId = actionId, When = When, Modifiers = mods, Params = Params, Empowered = WhenEmpowered, Slot = slot };
        }

        /// <summary>Its Description for a unit whose Block slot holds 'blockName' (its guard: Parry, Suppress...): every {block}
        /// reads as that name, wrapped in 'format' ("{0}": the plain name).</summary>
        public string DescriptionFor(string blockName, string format = "{0}") { return EtchingText.Resolve(Description, blockName, format); }

        /// <summary>
        /// Can 'a' be given a follow-up: it has none of its own (it opens no chain, isn't re-cast by Space, doesn't chain, isn't
        /// itself a stage that needs another to open it, and isn't always on), and it has a cooldown for the recast to skip.
        /// </summary>
        public static bool CanGetFollowup(ActionDefinition a)
        {
            if (a == null || a.InnatePassive || a.IsFollowup || a.ChainFollowups > 0 || a.IsCharge) return false;   // a charge is paid as it starts charging
            if (a.FollowUps != null && a.FollowUps.Exists(f => f != null)) return false;
            if (a.RequiresLink || (a.LinkedAbilities != null && a.LinkedAbilities.Exists(f => f != null))) return false;   // links of its own
            if (a.RequiredStatuses().Length > 0) return false;
            return Stats.Has(a, ActionStat.Cooldown);
        }

        /// <summary>Can 'a' be one of a linked pair (Related Concepts): anything used now, with a windup to shorten (not always on,
        /// not charged, not a follow-up stage another ability opens).</summary>
        public static bool CanLink(ActionDefinition a)
        {
            return a != null && !a.InnatePassive && !a.IsCharge && !a.RequiresLink && a.RequiredStatuses().Length == 0;
        }

        /// <summary>One Ability: the changes it makes to 'a': its Action Modifiers if 'a' has a number they change, else the fallback.</summary>
        public List<ActionModifier> ModifiersFor(ActionDefinition a)
        {
            if (a == null || FallbackActionModifiers == null || FallbackActionModifiers.Count == 0) return ActionModifiers;
            foreach (var m in ActionModifiers) if (Stats.Has(a, m.Stat)) return ActionModifiers;
            return FallbackActionModifiers;
        }

        // ---- authoring helpers
        public EtchingDefinition Add(StatId stat, float value) { UnitModifiers.Add(Modifier.Add(stat, value)); return this; }
        public EtchingDefinition Mult(StatId stat, float value) { UnitModifiers.Add(Modifier.Mult(stat, value)); return this; }
        public EtchingDefinition MultAbility(ActionStat stat, float value) { ActionModifiers.Add(new ActionModifier("", stat, ModOp.Multiply, value)); return this; }
        public EtchingDefinition MultAbility(string actionId, ActionStat stat, float value) { ActionModifiers.Add(new ActionModifier(actionId, stat, ModOp.Multiply, value)); return this; }
        public EtchingDefinition AddAbility(ActionStat stat, float value) { ActionModifiers.Add(new ActionModifier("", stat, ModOp.Add, value)); return this; }
        public EtchingDefinition AddAbility(string actionId, ActionStat stat, float value) { ActionModifiers.Add(new ActionModifier(actionId, stat, ModOp.Add, value)); return this; }
        public EtchingDefinition GrantsTranscend(TranscendGrant kind, float strain, params BehaviorParam[] ps) { Grant = kind; GrantStrain = strain; Params.AddRange(ps); return this; }
        public EtchingDefinition WithTrait(string trait, params BehaviorParam[] ps) { Trait = trait; Params.AddRange(ps); return this; }

        public EtchingDefinition Otherwise(ActionStat stat, ModOp op, float value) { FallbackActionModifiers.Add(new ActionModifier("", stat, op, value)); return this; }
        public EtchingDefinition Removes(string behaviorId) { RemovesBehaviors.Add(behaviorId); return this; }

        /// <summary>The Transcend it gives the ability it is on (Grant, GrantStrain, and its Params for the numbers).</summary>
        public GrantedTranscend GrantFor() { return new GrantedTranscend { Kind = Grant, Strain = GrantStrain, Params = Params }; }

        public EtchingDefinition GrantsFollowupOf(FollowupGrant kind, float strain, params BehaviorParam[] ps) { GrantsFollowup = kind; FollowupStrain = strain; Params.AddRange(ps); return this; }

        /// <summary>The follow-up it gives the ability it is on (GrantsFollowup, FollowupStrain, and its Params).</summary>
        /// <param name="partnerId">Linked: the other ability of the pair.</param>
        public GrantedFollowup FollowupFor(string partnerId = null) { return new GrantedFollowup { Kind = GrantsFollowup, Strain = FollowupStrain, Params = Params, PartnerId = partnerId }; }
    }

    /// <summary>
    /// Etching text that names a unit's own abilities: {block} is the ability in its Block slot (the Duelist's Parry, a
    /// Suppress that replaced it), so one Etching reads right on every class. The screens wrap the name in rich text.
    /// </summary>
    public static class EtchingText
    {
        public const string BlockToken = "{block}";

        /// <summary>'text' with every {block} as 'blockName' in 'format' ("{0}": the plain name). Null or empty name: "Block".</summary>
        public static string Resolve(string text, string blockName, string format = "{0}")
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(BlockToken, System.StringComparison.Ordinal) < 0) return text ?? "";
            string name = string.IsNullOrEmpty(blockName) ? "Block" : blockName;
            return text.Replace(BlockToken, string.IsNullOrEmpty(format) ? name : string.Format(format, name));
        }

        /// <summary>The name of the ability in 'def''s Block slot: what an Etching of the member's replaced it with (Suppress),
        /// else the class's own guard (UnitDefinition.Universal).</summary>
        public static string BlockNameOf(RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            if (m != null && config != null)
                foreach (var p in m.Etchings)
                {
                    var e = config.Etching(p.Id);
                    if (e != null && e.Slot == EtchingSlot.Block && e.SlotReplacement != null) return e.SlotReplacement.DisplayName;
                }
            return def != null && def.Universal != null ? def.Universal.DisplayName : null;
        }

        /// <summary>The name of the ability in a battle unit's Block slot (its guard as it fights; the class's if it lost it).</summary>
        public static string BlockNameOf(Unit u)
        {
            if (u == null) return null;
            foreach (var a in u.Actions)
                if (a != null && (a.BehaviorId == "block" || ActionBehaviors.Get(a.BehaviorId).TakesBlockSlot)) return a.DisplayName;
            return u.Definition != null && u.Definition.Universal != null ? u.Definition.Universal.DisplayName : null;
        }
    }

}
