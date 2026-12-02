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
        [TextArea(2, 4)] public string Description = "";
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

        // ---- making one in code (the defaults in ProgressionConfig.DefaultEtchings; Build Scene saves them as assets)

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
            Id = "etching"; Name = "Etching"; Description = ""; Weight = 1f; Scope = EtchingScope.Unit;
            UnitModifiers = new List<Modifier>(); ActionModifiers = new List<ActionModifier>(); Trait = ""; Params = new List<BehaviorParam>();
            Grant = TranscendGrant.None; GrantStrain = 15f; GrantsFollowup = FollowupGrant.None; FollowupStrain = 25f;
            FallbackActionModifiers = new List<ActionModifier>(); RemovesBehaviors = new List<string>();
        }

        /// <summary>One Ability: can it go on 'a'? (The ability has at least one of the numbers it changes.)</summary>
        public bool CanEtch(ActionDefinition a)
        {
            if (Scope == EtchingScope.Unit || a == null) return false;
            if (GrantsFollowup == FollowupGrant.Linked) return CanLink(a);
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
            return false;
        }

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

}
