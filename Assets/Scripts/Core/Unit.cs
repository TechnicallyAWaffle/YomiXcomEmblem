using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// A timed status on a unit (buff, debuff, stance): stat modifiers, ability-number modifiers and on/off rules (Flags),
    /// plus fields behaviors keep their bookkeeping in. Its modifiers are its own copy, so it can be changed in place
    /// (Avidous March retunes its speed).
    /// </summary>
    public class StatusEffect
    {
        public string Id;
        public string SourceId;
        public float ExpiresAt;
        public List<Modifier> Modifiers;          // null = none
        public List<ActionModifier> ActionModifiers;
        public StatusFlags Flags;
        public List<string> ForbidsActions; // action ids this unit can't use while it has the status (Wrath: Block, Battle Trance)
        public string TargetId;            // whom a follow-up chain is aimed at (Rapid Slices, Steady Strikes)
        public bool Held;                   // a FollowupWindow whose clock was stopped by a walk or dash (its timer is re-announced when it runs again)
        public int Stacks;                  // free counter for behaviors (Rapid Slices follow-ups used)
        public ActionDefinition LinkedAction; // the action a stance/reaction fires (Take Aim's Snipe, Retaliate's shot)
        public ActionDefinition FromAction;   // the ability whose SelfStatuses it is (ArmsHits reads its TargetStatusesOnHit); null for others
        public float HealPerSecond;         // heals its holder while it lasts (Regeneration Seal; BattleSimulation.TickHealOverTime)
        public float StrainPerSecond;       // strain its holder gains while it lasts (REDUCTION; BattleSimulation.TickHealOverTime)
        public float StrainOnWeakpointBreak;   // strain its holder gains for each weakpoint it breaks (negative: sheds it; Clear and Steady)
        public float BreakStun;             // BreaksOnDamage: the enemy whose hit breaks it is stunned this long (Regeneration Seal)
        public float HealOnExpire, HealMissingOnExpire;   // heals its holder when it runs out: a flat amount plus a share of missing health (Unmake The Harm)
        public float Shield;                // a shield: damage it soaks up before health (what is left of it); used up, the status ends (BattleSimulation.AbsorbWithShields)
        public int UsesLeft;                // SpentOnAbility: abilities left to spend it (1 or less: the next one ends it)
        public float DamageAsStrain;        // damage on its holder takes no health, and gives this share of it as strain instead (Strange Axis)
        public float ReflectShare, ReflectDelay;   // this share of the damage and stun its holder takes goes back at the attacker, ReflectDelay later (Wrathful Reflection)

        public bool Has(StatusFlags flag) { return (Flags & flag) != 0; }

        /// <summary>A copy whose modifier lists are its own.</summary>
        public StatusEffect Copy()
        {
            var c = (StatusEffect)MemberwiseClone();
            if (Modifiers != null) c.Modifiers = new List<Modifier>(Modifiers);
            if (ActionModifiers != null) c.ActionModifiers = new List<ActionModifier>(ActionModifiers);
            return c;
        }
    }

    /// <summary>
    /// Author-time description of a status an action applies, turned into a StatusEffect when it lands: what it changes
    /// (Modifiers on the unit's stats, ActionModifiers on its abilities' numbers) and the rules it gives (Flags).
    /// Assets saved before statuses had modifier lists (DataVersion 14 and earlier) stored one field per bonus; those are
    /// read once on load and folded into Modifiers and Flags (OnAfterDeserialize).
    /// </summary>
    [System.Serializable]
    public class StatusSpec : ISerializationCallbackReceiver
    {
        public string Id = "status";
        public float Duration = 3f;
        public List<Modifier> Modifiers = new List<Modifier>();
        [Tooltip("Changes to the holder's ability numbers while it lasts (empty Action Id = every ability).")]
        public List<ActionModifier> ActionModifiers = new List<ActionModifier>();
        public StatusFlags Flags;
        [Tooltip("Action ids the unit can't use while it has this status (Wrath: block, battle_trance).")]
        public List<string> ForbidsActions = new List<string>();
        [Tooltip("In a list of statuses an ability puts on its target: whom this one lands on.")]
        public StatusTarget AppliesTo = StatusTarget.Any;
        [Tooltip("How it reads on screen. Left empty, the game's built-in look for this id is used (or a plain one).")]
        public StatusLook Look = new StatusLook();
        [Tooltip("Health its holder regains per second while it lasts (Regeneration Seal).")]
        public float HealPerSecond;
        [Tooltip("Strain its holder gains per second while it lasts (REDUCTION).")]
        public float StrainPerSecond;
        [Tooltip("Strain its holder gains for each enemy weakpoint it breaks while it lasts: negative sheds strain (Clear and Steady).")]
        public float StrainOnWeakpointBreak;
        [Tooltip("With Breaks On Damage: the enemy whose hit breaks it is stunned this long (scaled like its duration).")]
        public float BreakStun;
        [Tooltip("Healing when it runs out (a delayed heal: Unmake The Harm): this much, plus HealMissingOnExpire of its holder's missing health then.")]
        public float HealOnExpire;
        public float HealMissingOnExpire;
        [Tooltip("A shield of this much health: damage on its holder comes out of it first; used up, the status ends.")]
        [Min(0f)] public float Shield;
        [Tooltip("With Spent On Ability: how many of its holder's abilities spend it (1: the next one).")]
        [Min(0)] public int Uses = 1;
        [Tooltip("Damage on its holder takes no health while it lasts; this share of it is added as strain instead (Strange Axis: 0.75). The hit's own strain still lands.")]
        [Min(0f)] public float DamageAsStrain;
        [Tooltip("While it lasts (a shield: while it holds), this share of the damage and stun its holder takes from an attack goes back at the attacker, with the attack's impact (Wrathful Reflection: 0.5).")]
        [Min(0f)] public float ReflectShare;
        [Tooltip("Seconds after the hit the reflected share lands.")]
        [Min(0f)] public float ReflectDelay = 0.25f;

        // ---- authoring helpers: new StatusSpec { Id = ..., Duration = 3f }.Add(StatId.Dodge, 0.3f).With(StatusFlags.StunImmune)
        public StatusSpec Add(StatId stat, float value) { Modifiers.Add(Modifier.Add(stat, value)); return this; }
        public StatusSpec Mult(StatId stat, float value) { Modifiers.Add(Modifier.Mult(stat, value)); return this; }
        public StatusSpec With(StatusFlags flags) { Flags |= flags; return this; }
        public StatusSpec Forbids(params string[] actionIds) { ForbidsActions.AddRange(actionIds); return this; }
        public bool Has(StatusFlags flag) { return (Flags & flag) != 0; }

        /// <summary>The value this status gives 'stat', as (0 + adds) for an additive stat or (1 x mults) for a multiplier.</summary>
        public float Total(StatId stat, bool multiplier)
        {
            var f = StatFold.Start;
            f.Take(Modifiers, stat);
            return multiplier ? f.MultProduct : f.AddSum;
        }

        /// <param name="durationScale">What its Duration is scaled by (the ability's: Unit.DurationScale).</param>
        public StatusEffect Create(float now, string sourceId, ActionDefinition linkedAction = null, float durationScale = 1f)
        {
            return new StatusEffect
            {
                Id = Id, SourceId = sourceId, ExpiresAt = now + Duration * durationScale, LinkedAction = linkedAction, Flags = Flags,
                Modifiers = Modifiers != null && Modifiers.Count > 0 ? new List<Modifier>(Modifiers) : null,
                ActionModifiers = ActionModifiers != null && ActionModifiers.Count > 0 ? new List<ActionModifier>(ActionModifiers) : null,
                ForbidsActions = ForbidsActions != null && ForbidsActions.Count > 0 ? new List<string>(ForbidsActions) : null,
                HealPerSecond = HealPerSecond, BreakStun = BreakStun * durationScale, HealOnExpire = HealOnExpire, HealMissingOnExpire = HealMissingOnExpire,
                StrainPerSecond = StrainPerSecond, StrainOnWeakpointBreak = StrainOnWeakpointBreak, Shield = Shield,
                UsesLeft = Mathf.Max(1, Uses), DamageAsStrain = DamageAsStrain, ReflectShare = ReflectShare, ReflectDelay = ReflectDelay,
            };
        }

        /// <summary>Does this status land on 'target' when 'source' puts it there (AppliesTo)?</summary>
        public bool AppliesToUnit(Unit source, Unit target)
        {
            if (AppliesTo == StatusTarget.Any || source == null) return true;
            if (target.Team == Team.Rogue && source.Team != Team.Rogue) return true;   // a neutral unit takes either side's (an ally ability may target it)
            return (target.Team == source.Team) == (AppliesTo == StatusTarget.Allies);
        }

        // ---- the old one-field-per-bonus layout, kept only to read assets saved with it (see the class summary)
#pragma warning disable 0649
        [SerializeField, HideInInspector] private float DodgeBonus, BlockBonus, IncomingAccuracyBonus, DodgeDistanceBonus;
        [SerializeField, HideInInspector] private float ActionSpeedMult = 1f, MoveSpeedMult = 1f, DamageDealtMult = 1f, StrainCostMult = 1f;
        [SerializeField, HideInInspector] private bool Rooted, Untargetable, BreaksOnDamage, StunImmune, KeepsBlock, Unstoppable, RedirectsHits;
#pragma warning restore 0649

        public void OnBeforeSerialize() { }

        public void OnAfterDeserialize()
        {
            if (Modifiers == null) Modifiers = new List<Modifier>();
            if (ActionModifiers == null) ActionModifiers = new List<ActionModifier>();
            if (ForbidsActions == null) ForbidsActions = new List<string>();
            MigrateAdd(ref DodgeBonus, StatId.Dodge);
            MigrateAdd(ref BlockBonus, StatId.Block);
            MigrateAdd(ref IncomingAccuracyBonus, StatId.IncomingAccuracy);
            MigrateAdd(ref DodgeDistanceBonus, StatId.DashDistance);
            MigrateMult(ref ActionSpeedMult, StatId.ActionSpeed);
            MigrateMult(ref MoveSpeedMult, StatId.MoveSpeed);
            MigrateMult(ref DamageDealtMult, StatId.DamageDealt);
            MigrateMult(ref StrainCostMult, StatId.StrainCost);
            MigrateFlag(ref Rooted, StatusFlags.Rooted);
            MigrateFlag(ref Untargetable, StatusFlags.Untargetable);
            MigrateFlag(ref BreaksOnDamage, StatusFlags.BreaksOnDamage);
            MigrateFlag(ref StunImmune, StatusFlags.StunImmune);
            MigrateFlag(ref KeepsBlock, StatusFlags.KeepsBlock);
            MigrateFlag(ref Unstoppable, StatusFlags.Unstoppable);
            MigrateFlag(ref RedirectsHits, StatusFlags.RedirectsHits);
        }

        // Each moves a non-default old value into the new layout and resets it, so a saved asset converts once.
        private void MigrateAdd(ref float old, StatId stat) { if (Mathf.Abs(old) > 1e-6f) Modifiers.Add(Modifier.Add(stat, old)); old = 0f; }
        private void MigrateMult(ref float old, StatId stat) { if (Mathf.Abs(old - 1f) > 1e-6f) Modifiers.Add(Modifier.Mult(stat, old)); old = 1f; }
        private void MigrateFlag(ref bool old, StatusFlags flag) { if (old) Flags |= flag; old = false; }
    }

    /// <summary>How a status reads on screen (StatusDisplay): only the parts that are set replace the built-in look.</summary>
    [System.Serializable]
    public class StatusLook
    {
        [Tooltip("HUD name; empty = the built-in one, or made from the id.")]
        public string Name;
        [Tooltip("Pops over the unit when it lands, and gives it a ring at the feet; empty = the built-in one, if any.")]
        public string Word;
        [Tooltip("Ring and bar colour; transparent = the built-in one.")]
        public Color Color = new Color(0f, 0f, 0f, 0f);
        [Tooltip("The duration bar fills toward the end instead of draining (a countdown to something).")]
        public bool CountsUp;
        [Tooltip("Never shown (bookkeeping).")]
        public bool Hidden;
        [Tooltip("Important: while it lasts, a duration bar under the unit's health and strain bars (Trance, Wrath).")]
        public bool Important;
        [Tooltip("What it does, for this ability's popup (its STATUS EFFECTS section). Empty: the description every ability shares for this status (Tuning & Text > Statuses).")]
        [TextArea(1, 4)] public string Description;

        public bool IsSet { get { return Color.a > 0f || !string.IsNullOrEmpty(Name) || !string.IsNullOrEmpty(Word) || CountsUp || Hidden || Important; } }
    }


    public class ActiveMove
    {
        public List<Vector3> Path;
        public int NextIndex;
        public float Speed;
        public bool Flying;   // a flight through the air at its height (a hover that flies: HoverState.Flies), no ground path
    }

    /// <summary>
    /// Pure-data combatant used by the simulation. Never a MonoBehaviour;
    /// the scene representation is UnitView, linked only by Id.
    /// </summary>
    public class Unit
    {
        public string Id;
        public string DisplayName;
        public string BasicAttackId;          // its class's basic attack (the one ability a BasicAttackOnly status leaves it)
        public Team Team;

        // Stats
        public float MaxHealth = 100f;
        public float Health = 100f;
        public float Block;               // 0..1 incoming damage reduction (base; statuses add to it)
        public float BaseDodge;           // 0..1
        public float ReactionSpeed = 0.25f;   // UnitDefinition.ReactionSpeed: seconds to react to a hazard (BattleSimulation.Evasion)
        public float Strain;
        public float MaxStrain = 100f;
        public bool IsMakina;                // UnitDefinition.Makina: can't move, Block or Dash, Waits without Clear Mind, breaks at max strain
        public string StrainName;            // what its strain is called on screen (UnitDefinition.StrainName: Entropy); null or empty: Strain
        public float FormSeconds;            // the Forsaken: time in Diverged form toward its next HYSTERIA stack (Forsaken.cs)
        // The Forsaken's abilities that run on between casts (ForsakenPsycheAbilities.cs, BattleSimulation.TickPsyche):
        public int BerserkLeft;              // Berserk: rampages still to come
        public Vector3 BerserkOrigin;        // ... aimed back toward here
        public ActionDefinition BerserkAction;   // ... Blind Rampage
        public float BerserkRadius;
        public string FrenzyTargetId;        // Madness Spills Forth: the unit it strikes (ally or enemy: BattleSimulation.CanUse lets it)
        public int FrenzyStrikes;            // ... basic attacks still to start
        public ActionInstance FrenzyCounted; // ... the last one counted
        public bool CacophonyPending;        // Miserable Cacophony: it took damage, and casts it once free
        public float PsycheHysteria;         // Wretched Visions: HYSTERIA building toward its next stack
        public Team? HomeTeam;               // INSANITY: the side it belongs to, while it is on none (Team.Rogue: everyone's enemy) for now
        public Team? SwayedFrom;             // a Makina gone over to another side at max strain (MaxStrainRule.ChangeSides): its own side, which an Unravel gives back
        public float StormDownUntil = -1f;   // its storm (UnitDefinition.StormRadius) is blown away until then (an Unravel)
        public float StrainDrift;            // strain it gains every second, always (UnitDefinition.StrainPerSecond)
        public float StrainRecoveryPerSecond;
        public float StrainRecoveryDelay;
        public float LastStrainGainAt = -999f;   // sim time strain last went up (recovery waits StrainRecoveryDelay after it)
        public float Energy;              // class resource (Melee energy); 0 MaxEnergy = the unit doesn't use it
        public float MaxEnergy;
        public float ActionSpeed = 1f;
        public float MoveSpeed = 4f;
        public float DashDistance = 3f;
        public float EyeHeight = 1.6f;
        public float BodyHeight = 1.8f;
        public float BodyRadius = 0.4f;

        public Vector3 Position;
        public List<ActionDefinition> Actions = new List<ActionDefinition>();
        public List<string> Passives = new List<string>();
        // From upgrades (UpgradeDefinition): modifiers on its stats (fixed ones are already baked into the fields above) and on
        // its abilities' numbers. Read through Stat / ActionStat.
        public List<Modifier> UpgradeModifiers = new List<Modifier>();
        public List<ActionModifier> UpgradeActionModifiers = new List<ActionModifier>();
        // From Etchings (UnitGrowth): their rules of their own (EtchingTraits), one per copy, and what to show for them.
        public List<UnitTrait> Traits = new List<UnitTrait>();
        /// <summary>Once-per-battle effects that have fired for this unit (Fractures Of Stress), by trait id.</summary>
        public HashSet<string> SpentOnce = new HashSet<string>();
        public List<EtchingNote> Etchings = new List<EtchingNote>();
        public string AIProfile = "";   // how the AI plays this unit (UnitAIs); empty = BasicEnemyAI, "auto" = picked from its abilities
        public AIProfileDefinition AI;  // a style with tuned numbers, over AIProfile (see AIRouter)

        // Runtime state
        public UnitPhase Phase = UnitPhase.Ready;
        public float PhaseEndsAt;
        public ActionInstance ActiveAction;
        // Out-of-range orders (UnitCommand.WaitForRange). Melee: walk at the target and strike once in reach (Chase).
        // Ranged: a standing order that fires once the target is in range while the unit moves or waits (Queued).
        public UnitCommand Chase;
        public float ChaseUntil, ChaseRepathAt;
        public UnitCommand Queued;
        public float QueuedUntil;
        public bool Waiting;                  // in the recovery of a Wait (Focus) order (a queued ranged ability may fire through it)
        public bool Idling;                   // ...and that Wait is an Idle pause: it doesn't count toward Focus
        public bool StoppableWait;            // ...and the player may stop it early (UnitCommand.Stoppable: a held Focus)
        public float FocusSince = -1f;        // sim time an unbroken run of Focus orders began (-1 = not focusing); see BattleSimulation.TickFocus

        // Dash / shove / pull in progress: the unit slides From -> To over [GlideStart, GlideEnd) and can't start anything.
        public Vector3 GlideFrom, GlideTo;
        public float GlideStart, GlideEnd = -1f;
        public string GlideFollowId;      // a dash to a unit: its end keeps to this unit as it moves (BattleSimulation.FollowDuringGlide)
        public Vector3 GlideFollowOffset; // where beside that unit it lands
        // Falling (shoved off a ledge, or knocked out of a jump): the glide above ends in a landing at FallLandAt that
        // deals FallDamage, credited to FallSourceId. -1 = not falling.
        public float FallLandAt = -1f;
        public float FallDamage;
        public string FallSourceId;
        // Jump in progress while walking across a height change: From -> To over [JumpStart, JumpEnd). -1 = not jumping.
        public Vector3 JumpFrom, JumpTo;
        public float JumpStart, JumpEnd = -1f;
        public float ChargeDecisionAt;       // charging: when the unit next has to choose (keep charging or release)

        // Special states (holding, held, lifted, hovering, slamming, channeling, a Mesmerize counter): see ControlState.
        public readonly List<ControlState> States = new List<ControlState>();

        /// <summary>Every ability it may show: its own, their other forms (the Forsaken's Diverged versions, and while Diverged
        /// its class's Composed ones) and what is cast for it (NEUROSIS, REGRESSION). For the views to know them all by id from
        /// the start. One may come twice.</summary>
        public IEnumerable<ActionDefinition> KnownActions()
        {
            foreach (var a in Actions) { if (a == null) continue; yield return a; if (a.DivergedVersion != null) yield return a.DivergedVersion; }
            if (Definition != null)
            {
                if (Definition.BasicAttack != null && Definition.BasicAttack.DivergedVersion != null) yield return Definition.BasicAttack;
                foreach (var c in Definition.Actions) if (c != null && c.DivergedVersion != null) yield return c;
            }
            if (Definition != null)
            {
                if (Definition.DivergeAction != null) yield return Definition.DivergeAction;
                if (Definition.RegressAction != null) yield return Definition.RegressAction;
                if (Definition.InsanityAction != null) yield return Definition.InsanityAction;
                if (Definition.ProximityAction != null) yield return Definition.ProximityAction;   // given to the squad near it (Overwrite)
                if (Definition.LastStandAction != null) yield return Definition.LastStandAction;   // cast instead of dying (ANAMNESIS)
            }
        }

        public T GetState<T>() where T : ControlState
        {
            for (int i = 0; i < States.Count; i++) { var s = States[i] as T; if (s != null) return s; }
            return null;
        }

        public T AddState<T>(T state) where T : ControlState { state.Unit = this; States.Add(state); return state; }
        public void RemoveState(ControlState state) { States.Remove(state); }
        public void RemoveState<T>() where T : ControlState { States.RemoveAll(s => s is T); }

        /// <summary>Does any of its states say so (ControlState.BlocksDodgeDash and the like)?</summary>
        public bool AnyState(System.Predicate<ControlState> rule) { return States.Exists(rule); }

        // The states, read by kind.
        /// <summary>What this unit is holding (Subjugate), or null.</summary>
        public GrappleState Grapple { get { return GetState<GrappleState>(); } }
        /// <summary>Who is holding this unit, or null.</summary>
        public string HeldById { get { var h = GetState<HeldState>(); return h != null ? h.HolderId : null; } }
        /// <summary>Lifted or hovering: its lift, or null.</summary>
        public LiftState Lift { get { return GetState<LiftState>(); } }
        public HoverState Hover { get { return GetState<HoverState>(); } }
        public bool Hovering { get { return Hover != null; } }
        /// <summary>Hovering in a flight that lets it move about up there (the Monarch's Ascension): moves fly straight, at its height.</summary>
        public bool CanFly { get { var h = Hover; return h != null && h.Flies; } }
        /// <summary>It can't walk: a Makina, or a unit whose definition says so (a map objective).</summary>
        public bool CannotMove { get { return (IsMakina && (Definition == null || !Definition.MakinaWalks)) || (Definition != null && Definition.CannotMove); } }
        /// <summary>It never dodges (UnitDefinition.CannotDodge).</summary>
        public bool CannotDodge { get { return Definition != null && Definition.CannotDodge; } }
        /// <summary>A map objective (UnitDefinition.MapObjective): it doesn't count toward victory.</summary>
        public bool IsMapObjective { get { return Definition != null && Definition.MapObjective; } }
        public bool HoverEndsAfterAction { get { var h = Hover; return h != null && h.EndsAfterAction; } }
        /// <summary>Channeling (UnitPhase.Channeling): its channel, or null.</summary>
        public ChannelState Channel { get { return GetState<ChannelState>(); } }
        /// <summary>The aerial slam this unit is carrying out, or null; and who is carrying this one up in one.</summary>
        public AerialSlamState Slam { get { return GetState<AerialSlamState>(); } }
        public string SlammedById { get { var s = GetState<SlamCarriedState>(); return s != null ? s.CarrierId : null; } }
        /// <summary>A Mesmerize counter: strikes left at MesmerTargetId (0 = none).</summary>
        public MesmerState Mesmer { get { return GetState<MesmerState>(); } }
        /// <summary>The chain holding this unit to another (You.), or null.</summary>
        public TetherState Tether { get { return GetState<TetherState>(); } }
        public int MesmerStrikesLeft { get { var m = Mesmer; return m != null ? m.StrikesLeft : 0; } }
        public string MesmerTargetId { get { var m = Mesmer; return m != null ? m.TargetId : null; } }
        public ActionDefinition MesmerStrike { get { var m = Mesmer; return m != null ? m.Strike : null; } }
        // The last ability this unit started (not moves or waits): a follow-up ability can be re-cast from it (see ActionDefinition.IsFollowup).
        public bool RedirectPending;         // channeling a redirectable ability (Soulseeker) that waits for its next target (DecisionKind.Redirect)
        public bool AIControlled;            // on the player's side but played by the AI (AIProfile): a summon with ActionDefinition.SummonAIStyle
        public bool IsBoss;                  // UnitDefinition.Boss: while any is in the battle, beating the bosses wins it (reinforcements or not)
        public UnitDefinition Definition;    // what it was made from (a ghost copies its maker's look)

        public List<Weakpoint> Weakpoints = new List<Weakpoint>();   // its open weakpoints (BattleSimulation, Weakpoints.cs)
        public Vector3 WeakpointBasis = Vector3.forward;             // the side its first one opened on: the others are quarter turns from it
        public HashSet<string> Imprinted = new HashSet<string>();   // ability ids it copied (Imprint Upon Itself): its passives' changes apply to these
        public Dictionary<string, float> Timers = new Dictionary<string, float>();   // passives' own clocks, by id (SEE BEFORE ITSELF's next stack)
        public bool IsGhost;                 // Alio's ghost: gone once its one cast's recovery ends
        public string LastActionId;
        public string LastActionTargetId;
        public Vector3 LastActionPos;
        public ActiveMove Move;
        public List<StatusEffect> Statuses = new List<StatusEffect>();
        public Dictionary<string, float> CooldownReadyAt = new Dictionary<string, float>();
        public string LastAttackerId;
        public ActionDefinition LastHitAction;   // what last damaged this unit (Killed triggers report it)
        public string LastHitTag;

        public bool IsAlive { get { return Health > 0f && Phase != UnitPhase.Dead; } }

        public StatusEffect GetStatus(string id) { return Statuses.Find(s => s.Id == id); }
        public bool HasStatus(string id) { return GetStatus(id) != null; }
        /// <summary>Does any status give this rule?</summary>
        public bool HasFlag(StatusFlags flag) { return Statuses.Exists(s => s.Has(flag)); }
        public bool IsRooted { get { return HasFlag(StatusFlags.Rooted); } }
        public bool IsHidden { get { return HasFlag(StatusFlags.Untargetable); } }
        /// <summary>Stuns don't land (Unravel still does: ApplyStun's piercesImmunity).</summary>
        public bool IsStunImmune { get { return HasFlag(StatusFlags.StunImmune | StatusFlags.Unstoppable); } }
        /// <summary>Nothing but Unravel interrupts what it is doing (StatusFlags.Unstoppable).</summary>
        public bool IsUnstoppable { get { return HasFlag(StatusFlags.Unstoppable); } }
        public bool IsJumping { get { return JumpEnd >= 0f; } }
        /// <summary>Out of its side's control (StatusFlags.Maddened): BattleSimulation.MaddenedAI plays it, whoever it belongs to.</summary>
        public bool IsMaddened { get { return HasFlag(StatusFlags.Maddened); } }
        /// <summary>Ordered by the player: on the squad's side, not played by the AI (an AI summon) and not Maddened.</summary>
        public bool PlayerOrdered { get { return Team == Team.Player && !AIControlled && !IsMaddened; } }
        /// <summary>Up in the air and held there: lifted (Amblivate), hovering (Skyward Demise) or in an aerial slam (ControlState.Airborne).</summary>
        public bool IsLifted { get { return AnyState(s => s.Airborne); } }
        public bool InAerialSlam { get { return Slam != null || SlammedById != null; } }

        // ------------------------------------------------------------------ stats

        /// <summary>
        /// A stat now: 'baseValue' with every modifier from the unit's upgrades (UpgradeModifiers) and statuses folded in, as
        /// (base + adds) x mults. The one place stats are worked out; the named helpers below just pick the base and the limits.
        /// </summary>
        public float Stat(StatId stat, float baseValue)
        {
            var f = StatFold.Start;
            f.Take(UpgradeModifiers, stat);
            foreach (var s in Statuses) f.Take(s.Modifiers, stat);
            return f.Of(baseValue);
        }

        /// <summary>The statuses' Multiply modifiers on 'stat' alone (action speed statuses also scale walking).</summary>
        public float StatusMultiplier(StatId stat)
        {
            var f = StatFold.Start;
            foreach (var s in Statuses) f.Take(s.Modifiers, stat);
            return f.MultProduct;
        }

        /// <summary>
        /// One of an ability's numbers for this unit: the definition's value (or 'baseValue', for behaviors that work it out
        /// themselves) with the unit's ability modifiers (from upgrades and statuses) folded in. Never below zero, except a
        /// strain cost (negative relieves strain).
        /// </summary>
        public float ActionStat(ActionDefinition def, ActionStat stat, float baseValue) { return ActionStat(def, stat, baseValue, null); }

        /// <param name="carried">For an ability under way (ActionInstance.Stat): the modifiers it took from the statuses it spent as it
        /// started (StatusFlags.SpentOnAbility); statuses of that kind still on the unit are left out (they wait for its next one).</param>
        public float ActionStat(ActionDefinition def, ActionStat stat, float baseValue, List<ActionModifier> carried)
        {
            var f = StatFold.Start;
            f.Take(UpgradeActionModifiers, def, stat);
            foreach (var s in Statuses) if (carried == null || !s.Has(StatusFlags.SpentOnAbility)) f.Take(s.ActionModifiers, def, stat);
            if (carried != null) f.Take(carried, def, stat);
            float v = f.Of(baseValue);
            return Stats.AllowsNegative(stat) ? v : Mathf.Max(0f, v);
        }

        public float ActionStat(ActionDefinition def, ActionStat stat) { return ActionStat(def, stat, Stats.Base(def, stat)); }

        /// <summary>What everything 'def' puts on units lasts for is scaled by (its Duration modifiers: Etching of Recurrence).</summary>
        public float DurationScale(ActionDefinition def) { return def == null ? 1f : ActionStat(def, Core.ActionStat.Duration, 1f); }

        /// <summary>Repetition Is Strength: when its current run of walking began, and when it last stopped (-1 = not).</summary>
        public float MovingSince = -1f, StillSince = -1f;

        /// <summary>Transcends its Etchings gave abilities that have none of their own (Body On Strings, Uncloud The Mind, Echo).</summary>
        public Dictionary<string, GrantedTranscend> GrantedTranscends = new Dictionary<string, GrantedTranscend>();
        /// <summary>Abilities (by id) whose latest use was Transcended: every hit that use makes, later ones too (a channel's,
        /// a projectile's, a redirect's), carries an Etching's granted Transcend (BattleSimulation.ApplyGrantedTranscend).</summary>
        public HashSet<string> TranscendedUses = new HashSet<string>();
        /// <summary>Abilities (by id) the unit has only for now, not from its class (Overwrite near an Obliterator:
        /// BattleSimulation.TickProximityGrants). The order panel shows them with the universal actions.</summary>
        public HashSet<string> TemporaryActions = new HashSet<string>();

        /// <summary>Follow-ups its Etchings gave abilities that have none of their own (Incessant), by ability id.</summary>
        public Dictionary<string, GrantedFollowup> GrantedFollowups = new Dictionary<string, GrantedFollowup>();

        /// <summary>Incessant: the recast it will be offered once the ability now running is over (Pending), and the one open
        /// now (Open, while StatusIds.Incessant lasts). See BattleSimulation.Recasts.cs.</summary>
        public UnitCommand RecastPending, RecastOpen;
        /// <summary>Linked abilities open now (ActionDefinition.LinkedAbilities, Related Concepts' partner), by id: usable as long as
        /// no other ability comes first (BattleSimulation.Recasts.cs). LinkDepth: how many linked uses in a row led here (0: the
        /// ability that opened them was used fresh).</summary>
        public List<string> LinkedOpen = new List<string>();
        public int LinkDepth;

        /// <summary>Can it Transcend 'def': the ability's own Transcend, or one an Etching gave it.</summary>
        public bool CanTranscend(ActionDefinition def) { return def != null && (def.CanTranscend || GrantedTranscends.ContainsKey(def.Id)); }

        /// <summary>The extra strain Transcending 'def' costs (its own price, or its granted one's).</summary>
        public float TranscendStrainOf(ActionDefinition def)
        {
            GrantedTranscend g;
            if (def.CanTranscend) return ActionStat(def, Core.ActionStat.TranscendStrain);   // with its modifiers (Stepweaver's cheaper Dash)
            return GrantedTranscends.TryGetValue(def.Id, out g) ? ActionStat(def, Core.ActionStat.TranscendStrain, g.Strain) : 0f;
        }

        /// <summary>One of the numbers of the Transcend an Etching gave 'def' (Flow State's dodge), or 'fallback'.</summary>
        public float GrantParam(ActionDefinition def, string key, float fallback)
        {
            GrantedTranscend g;
            return def != null && GrantedTranscends.TryGetValue(def.Id, out g) ? g.Param(key, fallback) : fallback;
        }

        /// <summary>The granted Transcend on 'def' (None: none, or the ability has its own).</summary>
        public TranscendGrant GrantOf(ActionDefinition def)
        {
            GrantedTranscend g;
            return def != null && !def.CanTranscend && GrantedTranscends.TryGetValue(def.Id, out g) ? g.Kind : TranscendGrant.None;
        }

        /// <summary>What this unit's strain on its enemies is scaled by (Despair and Panic).</summary>
        public float StrainDealtMult() { return Mathf.Max(0f, Stat(StatId.StrainDealt, 1f)); }

        /// <summary>How many copies of this Etching rule it has (EtchingTraits).</summary>
        public int TraitCount(string id) { int n = 0; foreach (var t in Traits) if (t.Id == id) n++; return n; }

        /// <summary>What this unit's attacks are scaled by (Wrath).</summary>
        public float DamageDealtMult() { return Mathf.Max(0f, Stat(StatId.DamageDealt, 1f)); }

        /// <summary>What this unit's strain costs are scaled by (Wrath: free).</summary>
        public float StrainCostMult() { return Mathf.Max(0f, Stat(StatId.StrainCost, 1f)); }

        /// <summary>Added to the hit chance of attacks on this unit (Marked).</summary>
        public float IncomingAccuracyBonus() { return Stat(StatId.IncomingAccuracy, 0f); }

        /// <summary>The status that forbids this action right now (ForbidsActions), or null.</summary>
        public StatusEffect StatusForbidding(string actionId)
        {
            foreach (var s in Statuses)
            {
                if (s.ForbidsActions != null && s.ForbidsActions.Contains(actionId)) return s;
                if (s.Has(StatusFlags.BasicAttackOnly) && actionId != BasicAttackId) return s;   // Flurry: the basic attack only
            }
            return null;
        }

        /// <summary>Stunned and mid-jump units cannot dodge.</summary>
        public float EffectiveDodge() { return Phase == UnitPhase.Stunned || IsJumping ? 0f : UnstunnedDodge(); }

        /// <summary>Dodge once any stun has worn off (previews of hits that land after the stun ends).</summary>
        public float UnstunnedDodge() { return Mathf.Clamp01(Stat(StatId.Dodge, BaseDodge)); }

        public float EffectiveBlock() { return Mathf.Clamp01(Stat(StatId.Block, Block)); }

        /// <summary>Base ActionSpeed with every haste and slow. Higher = shorter windup/recovery.</summary>
        public float EffectiveActionSpeed() { return Mathf.Max(0.1f, Stat(StatId.ActionSpeed, ActionSpeed)); }

        /// <summary>Walking speed: action speed statuses (Trance, Second Mind, Fatebreak, Chronosphere) scale walking too.</summary>
        public float EffectiveMoveSpeed() { return Mathf.Max(0.1f, Stat(StatId.MoveSpeed, MoveSpeed) * StatusMultiplier(StatId.ActionSpeed)); }

        public float DashDistanceNow() { return Mathf.Max(0f, Stat(StatId.DashDistance, DashDistance)); }

        /// <summary>All the damage its shields will still soak (every status's Shield: BattleSimulation.AbsorbWithShields).</summary>
        public float ShieldTotal()
        {
            float total = 0f;
            foreach (var s in Statuses) if (s.Shield > 0f) total += s.Shield;
            return total;
        }

        /// <summary>
        /// An ability's real range. The Dash ability's Range field is a placeholder ("any point": it only caps the aim), so its
        /// range is the unit's dash distance, with the Dash's Range modifiers folded on (The Mind's Reach, Complexity).
        /// </summary>
        public float RangeOf(ActionDefinition def)
        {
            return def != null && def.BehaviorId == "dash" ? ActionStat(def, Core.ActionStat.Range, DashDistanceNow()) : ActionStat(def, Core.ActionStat.Range);
        }

        /// <summary>The unit's Dash ability (BehaviorId "dash"), or null.</summary>
        public ActionDefinition DashAction() { return Actions.Find(a => a != null && a.BehaviorId == "dash"); }

        /// <summary>
        /// A unit for the battle from its definition. 'loadout': the class abilities it brings (null = all of them; the basic
        /// attack, Block and Dash always come). 'upgrades': its permanent improvements: abilities they grant are added, fixed
        /// stats (Stats.IsFixed) are baked in here, and every other modifier is kept on the unit (UpgradeModifiers,
        /// UpgradeActionModifiers) and read through Stat / ActionStat. The definition is never changed.
        /// </summary>
        /// 'growth': a squad member's Etchings (Progression.Growth): more modifiers of the same kinds, and their rules (Traits).
        public static Unit FromDefinition(UnitDefinition def, string id, Team team, Vector3 position,
                                          IList<ActionDefinition> loadout = null, IList<UpgradeDefinition> upgrades = null,
                                          UnitGrowth growth = null)
        {
            var actions = new List<ActionDefinition>(loadout ?? def.Actions);
            var unitMods = new List<Modifier>();
            var actionMods = new List<ActionModifier>();
            if (growth != null) { unitMods.AddRange(growth.UnitModifiers); actionMods.AddRange(growth.ActionModifiers); }
            if (upgrades != null)
                foreach (var up in upgrades)
                {
                    if (up == null) continue;
                    if (up.GrantsActions != null) foreach (var a in up.GrantsActions) if (a != null && !actions.Contains(a)) actions.Add(a);
                    if (up.UnitModifiers != null) unitMods.AddRange(up.UnitModifiers);
                    if (up.ActionModifiers != null) actionMods.AddRange(up.ActionModifiers);
                }
            if (growth != null && growth.LockedStats.Count > 0) unitMods.RemoveAll(m => growth.LockedStats.Contains(m.Stat));   // Perpetuated: kept at its base
            // Every unit can always fall back on its basic attack; it goes last so AI tries abilities first.
            if (def.BasicAttack != null && !actions.Contains(def.BasicAttack)) actions.Add(def.BasicAttack);
            if (def.Universal != null && !def.Makina && !def.CannotBlock && !actions.Contains(def.Universal)) actions.Add(def.Universal);   // Block (a Makina has none)
            if (def.Dash != null && !def.Makina && !def.CannotDash && !actions.Contains(def.Dash)) actions.Add(def.Dash);
            // Follow-up chains and linked abilities come with the ability that opens them (Destiny Closes In -> Fate Encumbers Its Prey -> ...).
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i] == null) continue;
                if (actions[i].FollowUps != null)
                    foreach (var f in actions[i].FollowUps) if (f != null && !actions.Contains(f)) actions.Add(f);
                if (actions[i].LinkedAbilities != null)
                    foreach (var f in actions[i].LinkedAbilities) if (f != null && !actions.Contains(f)) actions.Add(f);
            }
            actions.RemoveAll(a => a == null);
            if (growth != null && growth.RemovedBehaviors.Count > 0) actions.RemoveAll(a => growth.RemovedBehaviors.Contains(a.BehaviorId));   // Witless: no Block
            var transcends = growth != null ? new Dictionary<string, GrantedTranscend>(growth.Transcends) : new Dictionary<string, GrantedTranscend>();
            var followups = growth != null ? new Dictionary<string, GrantedFollowup>(growth.Followups) : new Dictionary<string, GrantedFollowup>();
            var notes = growth != null ? new List<EtchingNote>(growth.Notes) : new List<EtchingNote>();
            OnBothForms(actions, actionMods, transcends, followups);
            float maxHealth = Fixed(unitMods, StatId.MaxHealth, def.MaxHealth);
            return new Unit
            {
                Id = id,
                DisplayName = def.DisplayName,
                BasicAttackId = def.BasicAttack != null ? def.BasicAttack.Id : null,
                Team = team,
                IsMakina = def.Makina, StrainDrift = def.StrainPerSecond, StrainName = def.StrainName,
                MaxHealth = maxHealth,
                Health = maxHealth,
                BaseDodge = def.BaseDodge,
                ReactionSpeed = def.ReactionSpeed,
                Block = def.BaseBlock,
                MaxStrain = Fixed(unitMods, StatId.MaxStrain, def.MaxStrain),
                StrainRecoveryPerSecond = Fixed(unitMods, StatId.StrainRecovery, def.StrainRecoveryPerSecond),
                StrainRecoveryDelay = Fixed(unitMods, StatId.StrainRecoveryDelay, def.StrainRecoveryDelay),
                MaxEnergy = def.MaxEnergy,
                Energy = Mathf.Min(def.StartingEnergy, def.MaxEnergy),
                ActionSpeed = def.ActionSpeed,
                MoveSpeed = def.MoveSpeed,
                DashDistance = def.DashDistance,
                EyeHeight = def.EyeHeight,
                BodyHeight = def.BodyHeight,
                BodyRadius = def.BodyRadius,
                Position = position,
                Actions = actions,
                Passives = new List<string>(def.Passives),
                AIProfile = def.AIProfile ?? "", AI = def.AI, IsBoss = def.Boss, Definition = def,
                UpgradeModifiers = unitMods.FindAll(m => !Stats.IsFixed(m.Stat)),
                UpgradeActionModifiers = actionMods,
                Traits = growth != null ? new List<UnitTrait>(growth.Traits) : new List<UnitTrait>(),
                Etchings = notes,
                GrantedTranscends = transcends,
                GrantedFollowups = followups,
            };
        }

        /// <summary>
        /// The Forsaken: whatever is etched on one ability is etched on its other form too (Divulge's on Devour): its stat
        /// changes and a granted Transcend or follow-up (a Linked pair's partner as its own other form, where it has one).
        /// The Etching's note stays on the Composed ability only (listed once); the Diverged one's tip reads it from there.
        /// </summary>
        private static void OnBothForms(List<ActionDefinition> actions, List<ActionModifier> mods, Dictionary<string, GrantedTranscend> transcends,
                                        Dictionary<string, GrantedFollowup> followups)
        {
            var other = new Dictionary<string, string>();
            foreach (var a in actions) if (a.DivergedVersion != null && !other.ContainsKey(a.Id)) other[a.Id] = a.DivergedVersion.Id;
            if (other.Count == 0) return;
            foreach (var m in mods.ToArray())
                if (!string.IsNullOrEmpty(m.ActionId) && other.ContainsKey(m.ActionId)) mods.Add(new ActionModifier(other[m.ActionId], m.Stat, m.Op, m.Value));
            foreach (var kv in new List<KeyValuePair<string, GrantedTranscend>>(transcends))
                if (other.ContainsKey(kv.Key) && !transcends.ContainsKey(other[kv.Key])) transcends[other[kv.Key]] = kv.Value;
            foreach (var kv in new List<KeyValuePair<string, GrantedFollowup>>(followups))
            {
                if (!other.ContainsKey(kv.Key) || followups.ContainsKey(other[kv.Key])) continue;
                var g = kv.Value;
                if (!string.IsNullOrEmpty(g.PartnerId) && other.ContainsKey(g.PartnerId)) g.PartnerId = other[g.PartnerId];
                followups[other[kv.Key]] = g;
            }
        }

        private static float Fixed(List<Modifier> mods, StatId stat, float baseValue)
        {
            var f = StatFold.Start;
            f.Take(mods, stat);
            return Mathf.Max(0f, f.Of(baseValue));
        }

        /// <summary>Copies stats and position; transient combat state starts fresh.</summary>
        public Unit Snapshot()
        {
            return new Unit
            {
                Id = Id, DisplayName = DisplayName, Team = Team, BasicAttackId = BasicAttackId,
                MaxHealth = MaxHealth, Health = Health, Block = Block, BaseDodge = BaseDodge,
                Strain = Strain, MaxStrain = MaxStrain, StrainRecoveryPerSecond = StrainRecoveryPerSecond, StrainRecoveryDelay = StrainRecoveryDelay, LastStrainGainAt = LastStrainGainAt, Energy = Energy, MaxEnergy = MaxEnergy,
                ActionSpeed = ActionSpeed, MoveSpeed = MoveSpeed, DashDistance = DashDistance,
                EyeHeight = EyeHeight, BodyHeight = BodyHeight, BodyRadius = BodyRadius,
                Position = Position, Actions = Actions, Passives = Passives, AIProfile = AIProfile, AI = AI, AIControlled = AIControlled, IsBoss = IsBoss,
                Definition = Definition, Imprinted = Imprinted, IsGhost = IsGhost, StrainName = StrainName, IsMakina = IsMakina, StrainDrift = StrainDrift,
                UpgradeModifiers = UpgradeModifiers, UpgradeActionModifiers = UpgradeActionModifiers, Traits = Traits, Etchings = Etchings,
                GrantedTranscends = GrantedTranscends, GrantedFollowups = GrantedFollowups,
            };
        }
    }

    public class BattleState
    {
        public List<Unit> Units = new List<Unit>();
        public List<Occluder> Occluders = new List<Occluder>();   // deployables/smoke/walls that block sight
        public List<Trap> Traps = new List<Trap>();
        public TerrainMap Terrain = new TerrainMap();   // fixed for the whole battle: clones share it
        /// <summary>Abilities cast in this battle that no unit lists (Fifth Notion's BROKEN ASCENSION), for the views to know
        /// them by id. Clones share the list, so one added after the start still reaches the timeline's first state.</summary>
        public List<ActionDefinition> ExtraActions = new List<ActionDefinition>();

        public BattleState Clone()
        {
            var clone = new BattleState { Terrain = Terrain, ExtraActions = ExtraActions };
            foreach (var u in Units) clone.Units.Add(u.Snapshot());
            foreach (var o in Occluders) clone.Occluders.Add(o.Clone());
            foreach (var t in Traps) clone.Traps.Add(t.Clone());
            return clone;
        }

        public Unit GetUnit(string id) { return Units.Find(u => u.Id == id); }
    }
}
