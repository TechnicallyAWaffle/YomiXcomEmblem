using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>A running action: windup in progress (or a free reaction action).</summary>
    public class ActionInstance
    {
        public Unit Actor;
        public ActionDefinition Definition;
        public ActionBehavior Behavior;
        public string TargetUnitId;
        public Vector3 TargetPos;
        public float StartedAt;
        public float ResolveAt;
        public bool IsFree;     // reaction actions don't change the actor's phase
        public float DamageMultiplier = 1f;
        public string Tag;      // behavior bookkeeping, copied onto the hits it makes (e.g. Final Cut follow-ups)
        public float Charge;    // 0..1: how fully a charge ability was charged before release
        public float NextPulseAt;   // a channel that acts over time: when it next does (channel_barrage's next shot)
        // A charge builds at its user's action speed (BattleSimulation.ChargeLevel): the charge-seconds banked before the speed
        // last changed, and when it did.
        public float ChargeBanked;
        public float ChargeSince;
        public bool Transcended;   // ordered Transcended (and the definition allows it): the behavior's stronger version
        public bool MadeHeavy;     // a status makes its hits Heavy (StatusFlags.HeavyAbilities: DENSITY): its windup shows so
        public bool UnravelsActor; // its strain cost took the actor past max (ActionDefinition.UnravelsOverMaxStrain): it Unravels once this lands
        // Behavior bookkeeping for actions that keep going after they land (a channel's strikes, a pull): a count and a time.
        public int Steps;
        public float NextStepAt;
        public bool OwnsHover;               // it lifted its user into the air itself (the hover ends with it)
        public bool NoRecovery;              // Transcended through Uncloud The Mind: no recovery once it lands
        public float RecoveryScale = 1f;     // its recovery is scaled by this (Quickness And Lethargy's Transcend: longer)
        public List<Vector3> Points;         // points it has picked so far (Tear Apart Reality's explosions)
        public string SecondTargetId;        // the other unit of an ability used on two (UnitCommand.SecondTargetId)
        public bool FreeAimed;               // ordered toward a point (UnitCommand.FreeAim): its target is picked as it lands (BattleSimulation.FreeAim.cs)
        public Vector3? ApproachAim;         // where its target stood when its user last stepped toward it (BattleSimulation.StepIntoMelee)
        public float ApproachGlideEnd = -1f; // when that step lands (another glide since: a dodge, a shove; leave it be)
        public bool LinkedUse;               // used as a linked ability (BattleSimulation.Recasts.cs)
        public int LinkDepth;                // linked uses in a row up to and including this one (0: used fresh)
        public List<ActionModifier> Carried = new List<ActionModifier>();   // from the statuses it spent as it started (StatusFlags.SpentOnAbility: INTENTION's no recovery)
        public float Facing = float.NaN;     // which way what it places runs, in degrees (UnitCommand.Facing)
        public bool DodgesRolled;            // the units it is about to hit have rolled their dodges (BattleSimulation.RollIncomingDodges)
        public bool AimLocked;               // a hitscan shot stopped tracking its target then (ActionBehavior.IsHitscan) ...
        public Vector3 AimPoint;             // ... at this point: the target's chest as it stood
        public bool Channeled;               // its channel has run its course: it lands now (ActionDefinition.LandsAfterChannel)
        public bool FromFlight;              // started in the air on a Transcended Move: its reach is measured over the ground
        public SwingAim Swing;               // a melee strike: the cone it committed to then (BattleSimulation.LockSwing); null: not yet
        public string SettledOnId;           // the unit it picked as it started, to act on later (Dodging Shot); it isn't hit as the action resolves
        public List<SchemaDefinition> Schemas;   // a reaction: the Schemas its hits have (SchemaSystem); null: those of the ability's latest use

        /// <summary>One of this action's numbers for its actor, upgrades and statuses included (Unit.ActionStat), with what it carries.</summary>
        public float Stat(ActionStat stat) { return Actor.ActionStat(Definition, stat, Stats.Base(Definition, stat), Carried); }
    }

    /// <summary>Where a melee strike is going, from DodgeLead before it lands: a FreeAimCone toward where its target stood.
    /// OnTarget: the target was in it then (else the strike misses, and nobody has to dodge it).
    /// Leaping: begun in the air on a Transcended Move, its reach is measured over the ground.</summary>
    public class SwingAim { public Vector3 Direction; public bool OnTarget, Leaping; }

    /// <summary>
    /// What the ability popup says about an action's effect, as label / value cells. Its behavior fills it
    /// (ActionBehavior.Describe), so an ability with special rules words its own lines and the popup needs no list of
    /// ability types. Numbers come from V: the ordered unit's (upgrades and statuses in), or the ability's own.
    /// </summary>
    public class AbilityTip
    {
        public readonly ActionDefinition Def;
        public readonly Unit Who;
        public readonly BattleSimulation Sim;   // for battle rule numbers (null outside a battle)
        public readonly List<KeyValuePair<string, string>> Effect = new List<KeyValuePair<string, string>>();   // every line, as label / value
        /// <summary>The same lines as numbers of a kind (StatKinds): what the popups draw.</summary>
        public readonly List<TipStat> Lines = new List<TipStat>();
        /// <summary>Heading for the statuses it puts on what it hits (a trap's: "SPRUNG BY").</summary>
        public string TargetStatusesTitle = "TARGET";
        /// <summary>How hard its hit lands: the popup's name is in that colour. Null: it hits nothing.</summary>
        public ImpactType? Impact;

        public AbilityTip(ActionDefinition def, Unit who, BattleSimulation sim = null) { Def = def; Who = who; Sim = sim; }

        // ---- the numbers as they are right now

        // Who without what its statuses do (its numbers for good), and without its upgrades as well (the class's own): what
        // Who's are held against to tell what changed them (ChangeOf). Made when first asked for.
        private Unit settled, plain;
        private Unit Settled { get { return settled ?? (settled = Who.Statuses.Count == 0 ? Who : Who.Snapshot()); } }
        private Unit Plain { get { return plain ?? (plain = Who.WithoutGrowth()); } }

        /// <summary>One of the ability's numbers for its unit as it stands: upgrades, statuses and the unit's own speeds and
        /// multipliers in (the windup it would really have, the strain it would really cost).</summary>
        public float V(ActionStat stat) { return V(Def, stat); }

        /// <summary>The same for another ability this one uses (a linked attack, a projectile's).</summary>
        public float V(ActionDefinition def, ActionStat stat) { return Who != null ? Now(Who, def, stat, null) : Stats.Base(def, stat); }

        /// <param name="baseValue">The number's own value when it isn't the ability's field (a dome's damage per second).</param>
        private float Now(Unit u, ActionDefinition def, ActionStat stat, float? baseValue)
        {
            float v = baseValue.HasValue ? u.ActionStat(def, stat, baseValue.Value) : u.ActionStat(def, stat);
            switch (stat)
            {
                case ActionStat.Windup: return Sim != null && !baseValue.HasValue ? Sim.WindupOf(u, def) : v / u.EffectiveActionSpeed();
                case ActionStat.Recovery: return v / u.EffectiveActionSpeed();
                case ActionStat.Damage: return v * u.DamageDealtMult();
                case ActionStat.Range: return baseValue.HasValue ? v : u.RangeOf(def);
                case ActionStat.StrainOnTarget: return v > 0f ? v * u.StrainDealtMult() : v;   // relief isn't scaled
                case ActionStat.StrainOnSelf: return Sim != null && !baseValue.HasValue ? Sim.StrainCostOf(u, def) : v > 0f ? v * u.StrainCostMult() : v;
                case ActionStat.TranscendStrain: return u.TranscendStrainOf(def) * u.StrainCostMult();
                case ActionStat.Duration: return u.DurationScale(def);   // read as a scale
            }
            return v;
        }

        /// <summary>Is less of this number better for whoever uses the ability?</summary>
        private static bool LessIsBetter(ActionStat stat, float value)
        {
            switch (stat)
            {
                case ActionStat.Windup: case ActionStat.Recovery: case ActionStat.Cooldown:
                case ActionStat.StrainOnSelf: case ActionStat.HealthCost: case ActionStat.TranscendStrain: return true;
                case ActionStat.StrainOnTarget: return value < 0f;   // strain it relieves
            }
            return false;
        }

        /// <summary>What changed one of the unit's numbers ('of'): a status on it now (Better or Worse), else its upgrades.</summary>
        private TipChange ChangeOf(System.Func<Unit, float> of, System.Func<float, bool> lessIsBetter)
        {
            if (Who == null) return TipChange.None;
            float now = of(Who), usual = of(Settled);
            if (Mathf.Abs(now - usual) > 1e-3f) return (now < usual) == lessIsBetter(now) ? TipChange.Better : TipChange.Worse;
            return Mathf.Abs(usual - of(Plain)) > 1e-3f ? TipChange.Upgraded : TipChange.None;
        }

        /// <summary>What changed this number from the ability's own.</summary>
        public TipChange ChangeOf(ActionStat stat) { return ChangeOf(u => Now(u, Def, stat, null), v => LessIsBetter(stat, v)); }

        /// <summary>Would it have this number (above zero) if not for a status (Wrath's free abilities still show a cost: none)?</summary>
        public bool UsuallyHas(ActionStat stat) { return Who != null ? Now(Settled, Def, stat, null) > 0f : Stats.Base(Def, stat) > 0f; }

        /// <summary>
        /// A number of a standard kind (StatKinds: its label and how it is written), e.g. Stat("strikes", 3). 'subject' fills a
        /// {0} in the label ("{0} Summoned"). The ability's TipOverrides apply (by the label shown).
        /// </summary>
        public void Stat(string kind, float value, string subject = null, TipChange change = TipChange.None)
        {
            var k = StatKinds.Get(kind);
            Put(k, StatKinds.Label(k, subject), StatKinds.Format(k.Unit, value), value, change);
        }

        /// <summary>A number read off the ability, as its unit has it now (V), marked with what changed it.</summary>
        public void StatOf(string kind, ActionStat stat, float scale = 1f) { Stat(kind, V(stat) * scale, null, ChangeOf(stat)); }

        /// <summary>The same for another ability this one uses, or for a number that isn't a field of it ('baseValue': a dome's
        /// damage per second, which its Damage modifiers change).</summary>
        public void StatOf(string kind, ActionDefinition def, ActionStat stat, float? baseValue = null)
        {
            if (Who == null) Stat(kind, baseValue ?? Stats.Base(def, stat));
            else Stat(kind, Now(Who, def, stat, baseValue), null, ChangeOf(u => Now(u, def, stat, baseValue), v => LessIsBetter(stat, v)));
        }

        /// <summary>How long something the ability puts out lasts: 'seconds', scaled by its Duration modifiers.</summary>
        public void Lasting(string kind, float seconds, string subject = null)
        {
            Stat(kind, seconds * (Who != null ? Who.DurationScale(Def) : 1f), subject, ChangeOf(ActionStat.Duration));
        }

        /// <summary>A number of the unit itself ('of'; 'fallback' with no unit).</summary>
        public void UnitStat(string kind, System.Func<Unit, float> of, float fallback, bool lessIsBetter = false)
        {
            Stat(kind, Who != null ? of(Who) : fallback, null, ChangeOf(of, _ => lessIsBetter));
        }

        /// <summary>A kind whose value is a word (Impact: Heavy).</summary>
        public void Text(string kind, string value, string subject = null)
        {
            var k = StatKinds.Get(kind);
            Put(k, StatKinds.Label(k, subject), value, 0f, TipChange.None);
        }

        /// <summary>A free line outside the standard kinds (kept for lines no kind fits; prefer Stat).</summary>
        public void Add(string label, string value)
        {
            Put(new StatKind("custom", label, StatUnit.Text), label, value, 0f, TipChange.None);
        }

        private void Put(StatKind k, string label, string value, float number, TipChange change)
        {
            if (Def != null && !Def.ApplyTipOverride(ref label, ref value)) return;
            if (Lines.Exists(l => l.Label == label)) return;   // one line per label: a behavior and the shared helpers can both reach a number
            Lines.Add(new TipStat { Kind = k.Id, Label = label, Value = value, Number = number, Group = k.Group, Headline = k.Headline, Change = change });
            Effect.Add(new KeyValuePair<string, string>(label, value));
        }

        public static string Secs(float s) { return s <= 0f ? GameText.Get("tip.instant", "instant") : string.Format("{0:0.###}s", s); }
        public static string Metres(float m) { return string.Format("{0:0.#}m", m); }
        public static string Mult(float m) { return "x" + m.ToString("0.##"); }
    }

    // ---- Effects: behaviors return these; the simulation applies them together so
    // ---- actions resolving on the same tick are truly simultaneous.
    public abstract class SimEffect { public Unit Source; }

    public class AttackEffect : SimEffect
    {
        public string TargetId;
        public ActionDefinition Definition;
        public float DamageMultiplier = 1f;
        public float AccuracyBonus;
        public float BlockPierceBonus;   // added to the definition's BlockPierce (Steady Strikes' follow-up)
        public float StunMultiplier = 1f;
        public float CritChance = -1f;   // its chance to strike critically, set as its action resolves (Transcended or not); -1: the ability's own as it lands
        public float MinCritDamage;      // a critical strike of it deals at least this much more (a Schema's: 1, double)
        public float Effectiveness = 1f; // the share of its damage, its stun and the time its statuses last that it lands with (a ricochet's)
        public float StrainMultiplier = 1f;   // scales the strain it puts on, or takes off, its target
        public float Reach;              // how far it goes from where it is fired (0: its ability's Range)
        public bool CannotUnravel;       // it never Unravels its target, whatever its impact (one that helps an ally)
        public List<SchemaDefinition> Schemas;   // the Schemas on it (SchemaSystem); null: not looked up yet
        public bool Empowered;           // their numbers are in already (SchemaSystem.Empower)
        public bool Ricochet;            // it bounced off somebody else: it doesn't again
        public int BreakWeakpoints;      // it breaks this many of the target's weakpoints from any side (a Transcend an Etching gave: Brute Force)
        public int ExtraWeakpoints;      // it opens this many more on an enemy it hits, for ExtraWeakpointSeconds (Unwind Their Self's Transcend)
        public float ExtraWeakpointSeconds;
        public bool GrantApplied;        // an Etching's granted Transcend is on it already (BattleSimulation.ApplyGrantedTranscend)
        public float FlatDamage = -1f;   // 0 or more: the hit's damage before multipliers and block, in place of the ability's (a reflected share: Wrathful Reflection)
        public float FlatStun = -1f;     // 0 or more: its stun, in place of the ability's
        public ImpactType? ImpactOverride;   // lands with this impact whatever the ability's own (a reflected hit keeps the impact it came with)
        public bool HasPush;        // shove the target to PushTo if this hits (Bash)
        public Vector3 PushTo;
        public float? PushHeight;   // how high that leaves a unit that flies (none: what its direction from Source makes it)
        public bool HasLineOfFire;  // a hitscan shot fired at LineOfFire: it lands only if its target is on that line (ActionBehavior.IsHitscan)
        public Vector3 LineOfFire;
        public SwingAim Swing;      // a melee strike: it lands only if its target is still in this cone (ActionBehavior.IsMeleeStrike)
        public bool IgnoreRange;    // area hits: the target only needs to be in the area, not in the action's range
        public bool IgnoreCover;    // area hits land regardless of the target's exposure
        public bool Unerring;       // no hit roll and no dodge: it always connects (a chain snapping taut)
        public bool Heavy;          // lands as a Heavy impact whatever the ability's own (Praa's Hatred deep in its chain)
        public Vector3? From;       // where it comes from, for one whose Source has moved on by the time it lands (a dash through its targets)
        public bool PastShields;    // it goes round a shield whatever the ability's own hits do (Overload's shockwave, from its target)
        public bool NoStatuses;     // lands without the ability's TargetStatusesOnHit: they were put on already (Conjecture's slashes)
        public string Tag;
        /// <summary>Runs once the hit has landed (damage, statuses and stun applied) on a target that is still alive:
        /// for rules that follow a hit (Subjugate's grab, Amblivate's lift).</summary>
        public System.Action<BattleSimulation, Unit> OnLanded;
        /// <summary>Runs once the hit's damage is dealt (killing or not), with everything worked out about it: what it broke,
        /// whether it crit (A Duet's cooldown reset on a weakpoint).</summary>
        public System.Action<BattleSimulation, HitContext> AfterHit;

        /// <summary>The same hit again, to be changed and made on somebody else.</summary>
        public AttackEffect Copy() { return (AttackEffect)MemberwiseClone(); }
    }

    public class HealEffect : SimEffect { public string TargetId; public float Amount; }

    public class ApplyStatusEffect : SimEffect { public string TargetId; public StatusEffect Status; }

    /// <summary>Relocate a unit per the definition's DisplaceMode/DisplaceDistance (Reconstruct's reposition).</summary>
    public class DisplaceEffect : SimEffect { public string TargetId; public ActionDefinition Definition; }

    /// <summary>Place a sight-blocking object (smoke, shield, deployed cover). Set Occluder.ExpiresAt = sim.Now + duration.</summary>
    public class DeployEffect : SimEffect { public Occluder Occluder; }

    public class TrapEffect : SimEffect { public Trap Trap; }

    /// <summary>
    /// Special rules for an action. Stateless/shared: per-use data lives in ActionInstance.
    /// Subclass for abilities with unique rules and register under the action's BehaviorId.
    /// Generic data (statuses, cooldowns, interrupt flags) is handled by the simulation itself.
    /// </summary>
    public abstract class ActionBehavior
    {
        /// <summary>Called once per battle for each behavior any unit can use: subscribe reactions/stances to sim.Triggers here.</summary>
        public virtual void Attach(BattleSimulation sim) { }

        /// <summary>The specialist sections of ActionDefinition this behavior reads (the ability Inspector shows them; the common
        /// ones are always shown, and so is any section an asset has something set in). Subclasses add their own.</summary>
        public virtual ActionSection Sections { get { return ActionSection.None; } }

        /// <summary>Strain the user takes for starting it (negative relieves strain). Behaviors may discount it (Rapid Slices).</summary>
        /// <param name="targetId">The unit it would be aimed at, when known (follow-up discounts depend on it).</param>
        public virtual float StrainCost(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return actor.ActionStat(def, ActionStat.StrainOnSelf); }

        /// <summary>True if it may be used even when its strain cost would pass max strain (strain just stops at max).</summary>
        public virtual bool AllowsStrainOverflow { get { return false; } }

        /// <summary>True if it may be used now although it is on cooldown (a chain's follow-ups). targetId null = on anyone.</summary>
        public virtual bool IgnoresCooldown(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return false; }

        /// <summary>Is it a damaging ability, which uses up its user's Schemas (SchemaSystem)?</summary>
        public virtual bool UsesSchemas(ActionDefinition def) { return def.Damage > 0f; }

        /// <summary>Does it fire again on the same order, now that its user is ready (BattleSimulation.RepeatAction)?</summary>
        public virtual bool Repeats(BattleSimulation sim, Unit actor, UnitCommand order) { return false; }

        /// <summary>The share of its health an enemy it hits is killed under (0: none), marked on health bars while it is aimed.</summary>
        public virtual float ExecutesBelow(Unit actor, ActionDefinition def) { return 0f; }

        /// <summary>A grab's hold (GrappleSystem.Tick): what it strikes the held unit with every Grapples.HeadbuttSeconds
        /// (Subjugate's headbutt: its LinkedAction), or null for a hold that only holds.</summary>
        public virtual ActionDefinition GrappleHeadbutt(ActionDefinition def) { return def.LinkedAction; }

        /// <summary>A grab's throw: the ability that winds up and resolves it (Subjugate: itself, tagged ThrowTag).</summary>
        public virtual ActionDefinition GrappleThrow(ActionDefinition def) { return def; }

        /// <summary>How far around its user it takes units along (Stride In Unison: allies within AreaRadius), for the aiming
        /// preview's ring around the user. 0: it takes no one.</summary>
        public virtual float GatherRadius(Unit actor, ActionDefinition def) { return 0f; }

        /// <summary>
        /// The abilities that act for this one: a summon's are those of the unit it brings in (SummonUnit). Etchings on this
        /// ability carry over to them (BattleSimulation.InheritEtchings), and a number they have counts as this ability having
        /// it (Stats.Has): Summation can go on Termoul's Monolith because The Monolith's crash deals damage.
        /// </summary>
        public virtual IEnumerable<ActionDefinition> ActsThrough(ActionDefinition def)
        {
            var who = def != null ? def.SummonUnit : null;
            if (who == null) yield break;
            if (who.BasicAttack != null) yield return who.BasicAttack;
            if (who.Actions != null) foreach (var a in who.Actions) if (a != null && a != who.BasicAttack) yield return a;
        }

        /// <summary>Does it use its AreaRadius, so a radius Etching does something? An area (Shape), or a radius of its own
        /// (a trap's trigger, a dome, the allies a blink takes along: GatherRadius).</summary>
        public virtual bool UsesAreaRadius(ActionDefinition def) { return def.Shape != AreaShape.None; }

        /// <summary>Is its circle centred on its user rather than on what it aims at (the windup's telegraph and the tactical
        /// view)? One used on the user itself; and one aimed at a unit that reaches out around the user (Howling Lament).</summary>
        public virtual bool AreaAroundUser(ActionDefinition def) { return def.Targeting == TargetType.Self; }

        /// <summary>Do its hits come from its user, so that a shield held toward the user meets them (GuardSystem)? Not a circle
        /// set down anywhere else. One that takes its user to the middle of its circle says so.</summary>
        public virtual bool SpreadsFromUser(ActionDefinition def)
        {
            return def.Shape == AreaShape.Line || def.Shape == AreaShape.Cone || !UsesAreaRadius(def) || AreaAroundUser(def);
        }

        /// <summary>For one that MovesUser as it lands: are its hits held until the user reaches each target
        /// (BattleSimulation.HoldHitsForArrival)? False for those that time their own (Conjecture's slashes).</summary>
        public virtual bool HitsOnArrival(ActionDefinition def) { return true; }

        /// <summary>True for abilities that move the user (dashes, blinks, leaps): they can't be used while airborne.</summary>
        public virtual bool MovesUser { get { return false; } }

        /// <summary>True for dashes (the Dash, Phantom Strike's, Savior's): a CRIPPLED unit can't use them (StatusFlags.NoDash).</summary>
        public virtual bool Dashes { get { return false; } }
        /// <summary>Aimed at a point (TargetType.Position) only for the way there, however far it is (Block's side)?</summary>
        public virtual bool AimsDirection { get { return false; } }
        /// <summary>Is there something to aim about this use of it (Transcended or not)? False: it is used at once (a Transcended Block).</summary>
        public virtual bool NeedsAim(ActionDefinition def, bool transcended) { return true; }

        /// <summary>True for guards that can stand in a unit's Block slot (UnitDefinition.Universal): Block, and a class's own guard
        /// in its place (the Duelist's Unsigned Rebuttal). The editor keeps such an ability there instead of the shared Block.</summary>
        public virtual bool TakesBlockSlot { get { return false; } }

        /// <summary>Is its follow-up open for this unit right now, whatever it did last? Then ordering it needs no aiming: it goes
        /// at FollowupPoint and its button is framed as a follow-up (Baneful Domain, while its zone is up).</summary>
        public virtual bool FollowupOpen(BattleSimulation sim, Unit actor, ActionDefinition def) { return false; }

        /// <summary>Where an open follow-up (FollowupOpen) of a point-aimed ability is aimed, cast from 'from'.</summary>
        public virtual Vector3 FollowupPoint(BattleSimulation sim, Unit actor, ActionDefinition def, Vector3 from) { return actor.LastActionPos; }

        /// <summary>Using it leaves a queued ranged order waiting (UseActionWhenInRange) in place, instead of replacing it:
        /// a Dash to get into range for it.</summary>
        public virtual bool CountsAsMove { get { return false; } }

        /// <summary>Windup in seconds before action speed (Flowing Death gets faster with stacks). See BattleSimulation.WindupOf.</summary>
        public virtual float WindupSeconds(BattleSimulation sim, Unit actor, ActionDefinition def) { return actor.ActionStat(def, ActionStat.Windup); }

        /// <summary>Why this ability can't be used right now by its rules (no NEMESIS, not that target), or null. Checked by
        /// BattleSimulation.CanAfford, so it greys the button out (targetId null: only what doesn't depend on the target) and
        /// refuses orders, and by the default CanStart.</summary>
        public virtual string Unusable(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return null; }

        /// <summary>Extra validity checks beyond the built-in cooldown/resource/range/LOS ones (and Unusable).</summary>
        public virtual bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = cmd != null && cmd.Action != null ? Unusable(sim, actor, cmd.Action, cmd.TargetUnitId) : null;
            return reason == null;
        }

        public virtual void OnWindupStart(BattleSimulation sim, ActionInstance a) { }

        /// <summary>Called every tick during windup. Return false to cancel (e.g. Snipe when line of sight is lost).</summary>
        public virtual bool OnWindupTick(BattleSimulation sim, ActionInstance a) { return true; }

        /// <summary>Windup finished: add the effects this action produces.</summary>
        public abstract void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects);

        public virtual void OnInterrupted(BattleSimulation sim, ActionInstance a) { }

        // ------------------------------------------------------------------ its own numbers (ActionDefinition.Params)

        /// <summary>The numbers this behavior has of its own, with their defaults. Each ability using it can set any of them in its Params.</summary>
        public virtual IEnumerable<BehaviorParam> Parameters { get { yield break; } }

        private Dictionary<string, float> defaults;

        /// <summary>One of this behavior's numbers for 'def': the ability's Params entry for 'key', else the default declared in Parameters.</summary>
        public float Param(ActionDefinition def, string key)
        {
            if (def != null && def.Params != null)
                for (int i = 0; i < def.Params.Count; i++) if (def.Params[i].Key == key) return def.Params[i].Value;
            if (defaults == null)
            {
                defaults = new Dictionary<string, float>();
                foreach (var p in Parameters) defaults[p.Key] = p.Value;
            }
            float v;
            if (!defaults.TryGetValue(key, out v)) throw new System.ArgumentException(GetType().Name + " has no parameter '" + key + "' (declare it in Parameters)");
            return v;
        }

        // ------------------------------------------------------------------ what the AI uses it for

        /// <summary>
        /// Its roles when the definition sets none (AbilityRoles.Of). The base reads the data alone: marking someone (Mark),
        /// a damaging circle at a point (AreaBlast), a melee strike that needs a status first (Combo). Behaviors add theirs.
        /// </summary>
        /// <summary>Other abilities it casts in code, beyond its LinkedAction (Madness Spills Forth: 'user''s basic attack), for
        /// the popups beside its own (RelatedAbilities). 'user' may be null.</summary>
        public virtual IEnumerable<ActionDefinition> AlsoCasts(ActionDefinition def, UnitDefinition user) { yield break; }

        /// <summary>Statuses it puts on units in code rather than through the ability's StatusSpec lists (Countersign's
        /// COUNTERSIGN), so its popup can say what they do (StatusGlossary.For).</summary>
        public virtual IEnumerable<string> StatusesApplied(ActionDefinition def) { yield break; }

        /// <summary>The user's statuses it ends as it lands (Fatebreak: Trance or Wrath), after the hit has taken their bonus,
        /// where a consumed required status goes. Not for a free use.</summary>
        public virtual IEnumerable<string> StatusesSpentOnResolve(ActionDefinition def) { yield break; }

        public virtual AbilityRole DefaultRoles(ActionDefinition def)
        {
            var r = AbilityRole.None;
            if (def.Targeting == TargetType.Enemy && def.TargetStatusesOnHit != null && def.TargetStatusesOnHit.Exists(s => s != null && s.Id == StatusIds.Marked)) r |= AbilityRole.Mark;
            if (def.Targeting == TargetType.Position && def.Shape == AreaShape.Circle && def.Damage > 0f) r |= AbilityRole.AreaBlast;
            if (def.Targeting == TargetType.Enemy && !string.IsNullOrEmpty(def.RequiredStatus) && def.Damage > 0f && !def.IsRanged) r |= AbilityRole.Combo;
            return r;
        }

        // ------------------------------------------------------------------ how it reads (the ability popup)

        /// <summary>Does it roll to hit its targets (damage, accuracy and stun lines)? Single-target attacks do; area attacks say so.</summary>
        public virtual bool RollsToHit(ActionDefinition def) { return def.Targeting == TargetType.Enemy; }

        /// <summary>Do its hits always connect (Unerring: no accuracy roll)? Dodges against it are then rolled whatever
        /// the hit roll would have been (BattleSimulation.RollDodgeAgainst).</summary>
        public virtual bool AlwaysConnects(ActionDefinition def) { return false; }

        /// <summary>
        /// A hitscan shot: a ranged attack on one enemy that lands the moment it fires (no projectile, no channel). It stops
        /// tracking its target DodgeLead before it fires and is then a line toward where the target was: a target that has
        /// left it by then (a dodge, a blink, a dash) is missed (BattleSimulation.LineOfFireCatches).
        /// </summary>
        public virtual bool IsHitscan(ActionDefinition def)
        {
            return def.IsRanged && def.Shape == AreaShape.None && def.Targeting == TargetType.Enemy && (def.ChannelSeconds <= 0f || def.LandsAfterChannel) && RollsToHit(def);
        }

        /// <summary>
        /// A melee strike at one enemy, from where its user stands. It commits to a direction DodgeLead before it lands
        /// (BattleSimulation.LockSwing): a target that has left the cone by the time it lands is missed.
        /// </summary>
        public virtual bool IsMeleeStrike(ActionDefinition def)
        {
            return !def.IsRanged && def.Shape == AreaShape.None && def.Targeting == TargetType.Enemy && (def.ChannelSeconds <= 0f || def.LandsAfterChannel) && !MovesUser && RollsToHit(def);
        }

        /// <summary>Hit chance the targeting preview should add for this use (Transcended Steady Strikes always hits).</summary>
        public virtual float PreviewAccuracyBonus(ActionDefinition def, bool transcended) { return 0f; }

        /// <summary>
        /// The popup's EFFECT lines. The default covers hits (damage, accuracy, stun, strain), heals, pushes and pulls, and
        /// charge bonuses; override to add or reword lines for the behavior's own rules.
        /// </summary>
        public virtual void Describe(AbilityTip tip)
        {
            var def = tip.Def;
            if (RollsToHit(def)) DescribeHit(tip);
            DescribeHealAndCharge(tip, false);
            DescribeMovement(tip);
            DescribeHealAndCharge(tip, true);
        }

        /// <summary>The heal line (before the movement) or the charge bonus lines (after), shared by Describe and DescribeNumbers.</summary>
        private static void DescribeHealAndCharge(AbilityTip tip, bool charge)
        {
            var def = tip.Def;
            if (!charge) { if (tip.V(ActionStat.Heal) > 0f) tip.StatOf("heal", ActionStat.Heal); return; }
            if (def.IsCharge && def.ChargeDamageMultiplier > 1f) tip.Stat("full_charge_damage", def.ChargeDamageMultiplier);
            if (def.IsCharge && def.ChargeHealMultiplier > 1f) tip.Stat("full_charge_heal", def.ChargeHealMultiplier);
            if (def.IsCharge && def.ChargeStunMultiplier > 1f) tip.Stat("full_charge_stun", def.ChargeStunMultiplier);
            if (def.ChainFollowups > 0) { tip.Stat("follow_ups", def.ChainFollowups); if (Mathf.Abs(def.ChainCostMultiplier - 1f) > 1e-3f) tip.Stat("follow_up_cost", def.ChainCostMultiplier); tip.Stat("follow_up_window", def.ChainWindow); }
        }

        /// <summary>
        /// Every number of the ability, as typed stat lines: what its behavior describes (Describe), then its weakpoints. The
        /// popups draw these (AbilityTipView); what an ability does in words is its Description.
        /// </summary>
        public static void DescribeNumbers(AbilityTip tip) { DescribeNumbers(tip, ActionBehaviors.Get(tip.Def.BehaviorId)); }

        public static void DescribeNumbers(AbilityTip tip, ActionBehavior behavior)
        {
            behavior.Describe(tip);
            DescribeWeakpoints(tip);
        }

        /// <summary>The hit's numbers: damage, its impact (AbilityTip.Impact), accuracy, crits, stun, strain dealt, the bonus on a stunned target.
        /// 'damageKind' / 'stunKind': the StatKinds they show as (damage_per_hit for a volley's projectiles...).</summary>
        protected static void DescribeHit(AbilityTip tip, string damageKind = "damage", string stunKind = "stun", bool accuracy = true)
        {
            var def = tip.Def;
            float damage = tip.V(ActionStat.Damage);
            if (damage > 0f) tip.StatOf(damageKind, ActionStat.Damage);
            if (damage > 0f || tip.V(ActionStat.StunDuration) > 0f || def.Impact == ImpactType.Heavy)
                tip.Impact = tip.Sim != null ? tip.Sim.ImpactOf(tip.Who, def) : def.Impact;
            if (accuracy && tip.V(ActionStat.Accuracy) < 0.995f) tip.StatOf("accuracy", ActionStat.Accuracy);
            if (tip.V(ActionStat.CritChance) > 0f) { tip.StatOf("crit_chance", ActionStat.CritChance); tip.StatOf("crit_damage", ActionStat.CritDamage); }
            if (tip.V(ActionStat.StunDuration) > 0f) tip.StatOf(stunKind, ActionStat.StunDuration);
            if (tip.V(ActionStat.StrainOnTarget) > 0f) tip.StatOf("strain_dealt", ActionStat.StrainOnTarget);
            if (tip.V(ActionStat.BlockPierce) > 0f) tip.StatOf("block_pierce", ActionStat.BlockPierce);
            if (def.StunnedDamageMultiplier > 1f) tip.Stat("damage_vs_stunned", def.StunnedDamageMultiplier);
        }

        /// <summary>Is its follow-up aimed afresh (true: a new target is picked each time, Scepter Of Tyranny), rather than
        /// re-cast at the last one (false: Space repeats it on the same target)?</summary>
        public virtual bool FollowupRetargets(ActionDefinition def) { return false; }

        /// <summary>The status that holds this ability's own follow-up window on its user (a chain's), if it has one: using the
        /// ability again keeps it, while anything else but a walk or a dash ends it (BattleSimulation.BreakFollowups).</summary>
        public virtual string FollowupStatusOf(ActionDefinition def) { return null; }

        /// <summary>Is the follow-up of 'def' at 'targetId' still open for 'actor' (its window running)? An ability that keeps no
        /// window of its own (Block) can always be repeated.</summary>
        public virtual bool FollowupStillOpen(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return true; }

        /// <summary>The name 'def' goes by for 'actor' right now: its DisplayName, or a StageNames entry at a later stage of a
        /// staged follow-up (Scepter Of Tyranny).</summary>
        public virtual string NameFor(Unit actor, ActionDefinition def) { return def.DisplayName; }

        /// <summary>After its target unit, is a point picked for it (where the unit is sent: within DestinationRange of it)?
        /// By default whenever the ability has a DestinationRange; Scepter Of Tyranny only on its first stage.</summary>
        public virtual bool PicksDestination(BattleSimulation sim, Unit actor, ActionDefinition def) { return def.DestinationRange > 0f; }

        /// <summary>After its target unit, is a second unit picked for it (UnitCommand.SecondTargetId: Supersede's swap)?</summary>
        public virtual bool PicksSecondUnit(ActionDefinition def) { return false; }
        /// <summary>The player turns what it places before placing it (hold R: UnitCommand.Facing): Obstruction's wall.</summary>
        public virtual bool Rotatable(ActionDefinition def) { return false; }

        /// <summary>Do its WeakpointsOnTarget open on what its hits land on (true), or, for an ability with no hit of its own
        /// (a status spell, a teleport, a pull), on the unit it was used on as it resolves (false)?</summary>
        public virtual bool WeakpointsOnHit(ActionDefinition def) { return true; }

        /// <summary>Its weakpoint lines for the ability popup (after Describe).</summary>
        public static void DescribeWeakpoints(AbilityTip tip)
        {
            var def = tip.Def;
            if (tip.V(ActionStat.Weakpoints) > 0f) tip.StatOf("weakpoints", ActionStat.Weakpoints);
            if (def.WeakpointsOnSelfDuringWindup > 0 || def.WeakpointsOnSelf > 0) tip.Stat("self_weakpoints", Mathf.Max(def.WeakpointsOnSelfDuringWindup, def.WeakpointsOnSelf));
            if ((tip.V(ActionStat.Weakpoints) > 0f || def.WeakpointsOnSelf > 0) && def.WeakpointSeconds > 0f) tip.Stat("weakpoint_duration", def.WeakpointSeconds);
            if (def.BreaksWeakpoints > 0) tip.Stat("weakpoints_broken", def.BreaksWeakpoints);
        }

        /// <summary>Does its user close in on the target while it winds up (BattleSimulation.StepIntoMelee)? Melee abilities
        /// aimed at a unit, unless the behavior moves its user itself.</summary>
        public virtual bool ApproachesTarget(ActionDefinition def)
        {
            return !def.IsRanged && !MovesUser && (def.Targeting == TargetType.Enemy || def.Targeting == TargetType.AnyUnit);
        }

        /// <summary>Does it move what it hits by itself, beyond its Displace (a line push, a charge carrying them ahead)? Then a
        /// raised Block isn't also knocked back by its hits (BattleSimulation.GuardKnockback): the ability's own push is all.</summary>
        public virtual bool MovesTargets(ActionDefinition def) { return false; }

        /// <summary>What DisplaceDistance does: a pull, a reposition or a knockback by default; behaviors that use it as a
        /// height (lifts, leaps, slams) say that instead.</summary>
        protected virtual void DescribeMovement(AbilityTip tip)
        {
            float d = tip.V(ActionStat.DisplaceDistance);
            if (d <= 0f) return;
            var mode = tip.Def.Displace;
            tip.StatOf(mode == DisplaceMode.TowardSource ? "pull" : mode == DisplaceMode.AwayFromEnemies ? "shove" : "knockback", ActionStat.DisplaceDistance);
        }

        /// <summary>An always-on ability (ActionDefinition.InnatePassive): called every tick its owner is alive and not VOIDED
        /// (BattleSimulation.TickInnatePassives). Imperfect Apotheosis catches what touches The Infinite.</summary>
        public virtual void OnInnateTick(BattleSimulation sim, Unit owner, ActionDefinition def) { }

        /// <summary>A charged ability whose reach grows as it charges (Howling End): what its Range is multiplied by at 'charge'
        /// (0..1, ActionInstance.Charge / BattleSimulation.ChargeLevel). 1: the same at any charge.</summary>
        public virtual float ChargeRangeScale(ActionDefinition def, float charge) { return 1f; }

        /// <summary>A channel aimed at another unit links the two while it lasts (the view draws a tether between them). False for
        /// one that only keeps attacking its target (a flurry of blows, a barrage of projectiles).</summary>
        public virtual bool ChannelLinks { get { return true; } }

        /// <summary>Does its channel, run to its end, finish with the ability's hit? A Heavy one is shown like a Heavy windup.</summary>
        public virtual bool ChannelEndsInHit(ActionDefinition def) { return def.LandsAfterChannel; }

        /// <summary>The ability's StrainOnTarget on 'target' as it lands, for abilities that don't hit: negative relieves strain,
        /// positive adds it (as a hit's would).</summary>
        protected static void StrainTarget(BattleSimulation sim, ActionInstance a, Unit target)
        {
            float strain = a.Stat(ActionStat.StrainOnTarget);
            if (strain > 0f && target.Team != a.Actor.Team) strain *= a.Actor.StrainDealtMult();   // as a hit's strain (Despair and Panic)
            if (Mathf.Abs(strain) > 1e-4f) sim.AddStrain(target, strain);
        }

        protected static void DescribeStrainOnTarget(AbilityTip tip)
        {
            float strain = tip.V(ActionStat.StrainOnTarget);
            if (strain < 0f) tip.StatOf("strain_relief", ActionStat.StrainOnTarget, -1f);
            else if (strain > 0f) tip.StatOf("strain_dealt", ActionStat.StrainOnTarget);
        }

        /// <summary>How long this use's channel runs, at most, as it starts: ChannelSeconds, or more for a behavior whose channel
        /// grows (Collapsing Boundary, per MASS ACCUMULATION).</summary>
        public virtual float ChannelSecondsFor(BattleSimulation sim, ActionInstance a) { return a.Definition.ChannelSeconds; }

        /// <summary>Channeled actions (ActionDefinition.ChannelSeconds): called every tick of the channel. Return false to break it.</summary>
        public virtual bool OnChannelTick(BattleSimulation sim, ActionInstance a) { return true; }

        /// <summary>The channel is over: ran its course (broken false) or was broken.</summary>
        public virtual void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken) { }
    }

    /// <summary>Default: one attack against the chosen target.</summary>
    public class BasicAttackBehavior : ActionBehavior
    {
        // A plain attack is a Strike; behaviors built on this one (Snipe, Flowing Death...) are something more and say so.
        public override AbilityRole DefaultRoles(ActionDefinition def)
        {
            var r = base.DefaultRoles(def);
            if (GetType() == typeof(BasicAttackBehavior) && def.Targeting == TargetType.Enemy && def.Damage > 0f) r |= AbilityRole.Strike;
            return r;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;   // target already gone: action fizzles
            effects.Add(new AttackEffect
            {
                Source = a.Actor,
                TargetId = target.Id,
                Definition = a.Definition,
                DamageMultiplier = a.DamageMultiplier,
                Tag = a.Tag,
            });
        }
    }

    /// <summary>No direct effect: everything comes from the definition's SelfStatuses (Brace, Battle Trance).</summary>
    public class SelfBuffBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def)
        {
            var r = base.DefaultRoles(def);
            if (def.Targeting == TargetType.Self && def.SelfStatuses != null && def.SelfStatuses.Exists(s => s != null && s.Total(StatId.Dodge, false) > 0f)) r |= AbilityRole.DodgeBuff;
            return r;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects) { }
    }

    /// <summary>
    /// Hits every enemy in the definition's area: a Circle around the target point (or the actor, for Self
    /// targeting), or a Line of length Range from the actor toward the target point. Area hits ignore cover.
    /// </summary>
    public class AreaAttackBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            foreach (var target in sim.UnitsInArea(a.Actor, a.Definition, a.TargetPos))
            {
                effects.Add(new AttackEffect
                {
                    Source = a.Actor, TargetId = target.Id, Definition = a.Definition,
                    DamageMultiplier = a.DamageMultiplier, IgnoreRange = true, IgnoreCover = true, Tag = a.Tag,
                });
            }
        }
    }

    /// <summary>
    /// A dome around the user (Sanctity, Chronosphere): AreaRadius wide and AreaHeight tall, moving with it; everyone inside
    /// holds the AuraStatuses (allies or enemies, per each one's AppliesTo). It lasts AuraSeconds, or, for a channeled
    /// action (ChannelSeconds), as long as the channel does (BattleSimulation.StartAura).
    /// </summary>
    public class AuraBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area | ActionSection.Aura; } }
        public override bool UsesAreaRadius(ActionDefinition def) { return true; }   // the dome

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var def = a.Definition;
            bool channeled = def.ChannelSeconds > 0f;
            sim.StartAura(a.Actor, def, channeled ? def.ChannelSeconds : def.AuraSeconds * a.Actor.DurationScale(def), channeled, def.AuraAtTarget ? a.TargetPos : (Vector3?)null);
        }
    }

    /// <summary>Heal an ally, relieve its strain (a negative StrainOnTarget) and relocate it (Reconstruct).</summary>
    public class HealDisplaceBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Support; } }
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Heal; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            DescribeStrainOnTarget(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            StrainTarget(sim, a, target);
            if (a.Definition.Heal > 0f) effects.Add(new HealEffect { Source = a.Actor, TargetId = target.Id, Amount = a.Stat(ActionStat.Heal) });
            if (a.Definition.Displace != DisplaceMode.None) effects.Add(new DisplaceEffect { Source = a.Actor, TargetId = target.Id, Definition = a.Definition });
        }
    }

    public static class ActionBehaviors
    {
        private static readonly Dictionary<string, ActionBehavior> map = new Dictionary<string, ActionBehavior>
        {
            { "basic_attack", new BasicAttackBehavior() },
            // Executions (ExecutionSystem): starters, followups, finishers
            { "exec_uppercut", new ExecutionUppercutBehavior() },
            { "exec_power_shot", new ExecutionPowerShotBehavior() },
            { "exec_lift", new ExecutionLiftBehavior() },
            { "exec_leap_slam", new ExecutionLeapSlamBehavior() },
            { "exec_slashes", new ExecutionSlashesBehavior() },
            { "exec_fractal", new ExecutionFractalBehavior() },
            { "exec_ground_slam", new ExecutionGroundSlamBehavior() },
            { "exec_flurry", new ExecutionFlurryBehavior() },
            { "exec_skirmish", new ExecutionSkirmishBehavior() },
            { "exec_barrage", new ExecutionBarrageBehavior() },
            { "exec_toss", new ExecutionTossBehavior() },
            { "exec_dash_flurry", new ExecutionDashFlurryBehavior() },
            { "exec_warp_back", new ExecutionWarpBackBehavior() },
            { "exec_maul", new ExecutionMaulBehavior() },
            { "exec_wall_strike", new ExecutionWallStrikeBehavior() },
            { "exec_sky_shot", new ExecutionSkyShotBehavior() },
            { "exec_cataclysm", new ExecutionCataclysmBehavior() },
            { "exec_ascent", new ExecutionAscentBehavior() },
            { "exec_pass", new ExecutionPassBehavior() },
            { "exec_monolith", new ExecutionMonolithBehavior() },
            { "exec_rend", new ExecutionRendBehavior() },
            { "self_buff", new SelfBuffBehavior() },
            { "area_attack", new AreaAttackBehavior() },
            { "heal_displace", new HealDisplaceBehavior() },
            // Sharpshooter
            { "snipe", new SnipeBehavior() },
            { "take_aim", new TakeAimBehavior() },
            { "retaliate", new RetaliateBehavior() },
            { "trap", new TrapBehavior() },
            // Melee
            { "rapid_slices", new RapidSlicesBehavior() },
            { "steady_strikes", new SteadyStrikesBehavior() },
            { "final_cut", new FinalCutBehavior() },
            // Universal
            { "block", new BlockBehavior() },
            { "dash", new DashBehavior() },
            { "suppress", new SuppressBehavior() },   // the Suppress Etching's guard (Block slot)
            // Duelist and Strategist additions
            { "vindication", new VindicationBehavior() },
            { "quell", new QuellBehavior() },
            { "mindmeld", new MindmeldBehavior() },
            { "displacement", new DisplacementBehavior() },
            // Tank, Fighter, Paradigm additions
            { "bash", new BashBehavior() },
            { "phantom_strike", new PhantomStrikeBehavior() },
            { "mesmerize", new MesmerizeBehavior() },
            { "stutter", new StutterBehavior() },
            { "lance", new LanceBehavior() },
            { "subjugate", new SubjugateBehavior() },
            { "fatebreak", new FatebreakBehavior() },
            { "status_spell", new StatusSpellBehavior() },
            { "teleport", new TeleportBehavior() },
            { "levitate", new LevitateBehavior() },
            // Enemy types
            { "blink", new BlinkBehavior() },
            { "flowing_death", new FlowingDeathBehavior() },
            { "repel", new RepelBehavior() },
            { "charged_heal", new ChargedHealBehavior() },
            { "charge", new ChargeBehavior() },
            // Shared (any class)
            { "chain_attack", new ChainAttackBehavior() },
            { "leap", new LeapBehavior() },
            { "arrival", new ArrivalBehavior() },
            { "aura", new AuraBehavior() },
            { "aerial_slam", new AerialSlamBehavior() },
            { "strain_burden", new StrainBurdenBehavior() },
            { "telekinetic_pull", new TelekineticPullBehavior() },
            { "flurry", new FlurryBehavior() },
            { "hunt", new HuntBehavior() },
            { "channeled_status", new ChanneledStatusBehavior() },
            { "recoil_shot", new RecoilShotBehavior() },
            { "unmaker", new UnmakerBehavior() },
            // Wraith, Monarch, Zola, Primavaeran
            { "summon", new SummonBehavior() },
            { "beam", new BeamBehavior() },
            { "area_lift", new AreaLiftBehavior() },
            { "distortion", new DistortionBehavior() },
            { "reality_tear", new RealityTearBehavior() },
            { "retreat_strike", new RetreatStrikeBehavior() },
            { "sky_smite", new SkySmiteBehavior() },
            { "soulseeker", new SoulseekerBehavior() },
            { "sky_shot", new SkyShotBehavior() },
            { "chain_tether", new ChainTetherBehavior() },
            // Duelist's tempo kit, Strategist's fourth round
            { "feint", new FeintBehavior() },
            { "contempt", new ContemptBehavior() },
            { "countersign", new CountersignBehavior() },
            { "reflect_shield", new ReflectShieldBehavior() },
            { "wall", new WallBehavior() },
            // the Forsaken
            { "forsaken_form", new FormShiftBehavior() },
            { "shattered_mind", new ShatteredMindBehavior() },
            { "projectile_shot", new ProjectileShotBehavior() },
            { "fray", new FrayBehavior() },
            { "rampage", new RampageBehavior() },
            { "burst_volley", new BurstVolleyBehavior() },
            { "channel_barrage", new ChannelBarrageBehavior() },
            { "howling_end", new HowlingEndBehavior() },
            { "berserk", new BerserkBehavior() },
            { "blind_rampage", new BlindRampageBehavior() },
            { "withdrawal", new WithdrawalBehavior() },
            { "strain_siphon", new StrainSiphonBehavior() },
            { "madness_spills", new MadnessSpillsBehavior() },
            { "feast", new FeastBehavior() },
            { "shatter_foundations", new ShatterFoundationsBehavior() },
            { "cacophony", new CacophonyBehavior() },
            { "wretched_visions", new WretchedVisionsBehavior() },
            // Matriarch, Howler (and any kit that fires projectiles: ProjectileBehavior)
            { "volley", new VolleyBehavior() },
            { "volley_stream", new VolleyStreamBehavior() },
            { "reel", new ReelBehavior() },
            { "howl", new HowlBehavior() },
            // Healer, Monarch, Commune, Sapentia, Abalith
            { "soul_link_heal", new SoulLinkHealBehavior() },
            { "take_flight", new TakeFlightBehavior() },
            { "schism", new SchismBehavior() },
            { "seek", new SeekBehavior() },
            { "stratum", new StratumBehavior() },
            { "line_dash", new LineDashBehavior() },
            { "subduction", new SubductionBehavior() },
            // Deliverance
            { "perplexity_step", new PerplexityStepBehavior() },
            { "praas_hatred", new PraasHatredBehavior() },
            { "joyous_dance", new JoyousDanceBehavior() },
            { "close_the_loop", new CloseTheLoopBehavior() },
            { "stitch", new StitchBehavior() },
            { "split_the_minds", new SplitTheMindsBehavior() },
            { "imprint", new ImprintBehavior() },
            { "equipose", new EquiposeBehavior() },
            { "savior", new SaviorBehavior() },
            // Paradigm User and Sharpshooter, round AF (Madness and Dreadful Fixation are status_spell)
            { "withering_end", new WitheringEndBehavior() },
            // Strategist
            { "scepter", new ScepterBehavior() },
            { "chrysalis", new ChrysalisBehavior() },
            { "threshold", new ThresholdBehavior() },
            { "stride", new StrideBehavior() },
            { "supersede", new SupersedeBehavior() },
            // Duelist
            { "gouge", new GougeBehavior() },
            { "recursive_severance", new RecursiveSeveranceBehavior() },
            { "graze", new GrazeBehavior() },
            { "parry", new ParryBehavior() },
            { "summation", new SummationBehavior() },
            { "quick_dash", new QuickDashBehavior() },
            { "duet", new DuetBehavior() },
            { "opening_theorem", new OpeningTheoremBehavior() },
            { "conjecture", new ConjectureBehavior() },
            // Duelist's fate kit (DuelistAbilities.cs)
            { "redirected_hostility", new RedirectedHostilityBehavior() },
            { "absence_of_blades", new AbsenceOfBladesBehavior() },
            { "appel", new AppelBehavior() },
            { "delusion_of_victory", new DelusionOfVictoryBehavior() },
            { "carved_into_memory", new CarvedIntoMemoryBehavior() },
            { "predestination", new PredestinationBehavior() },
            { "lead", new LeadBehavior() },
            { "follow", new FollowBehavior() },
            // Strategist's directives (StrategistAbilities.cs) and The Fractal (MakinaAbilities.cs)
            { "actualize", new ActualizeBehavior() },
            { "locus", new LocusBehavior() },
            { "grant_dash", new GrantDashBehavior() },
            { "unstable_axis", new UnstableAxisBehavior() },
            { "dictation", new DictationBehavior() },
            { "suppress_reality", new SuppressRealityBehavior() },
            { "compression", new CompressionBehavior() },
            { "warp", new WarpBehavior() },
            { "iterate", new IterateBehavior() },
            { "collapsing_boundary", new CollapsingBoundaryBehavior() },
            // Makina (the Strategist's constructs)
            { "summon_makina", new SummonMakinaBehavior() },
            { "crash_down", new CrashDownBehavior() },
            { "massacre", new MassacreBehavior() },
            { "omen", new OmenBehavior() },
            // Map objectives
            { "converge_realities", new ConvergeRealitiesBehavior() },
            { "broken_ascension", new BrokenAscensionBehavior() },
            { "purge_minds", new PurgeMindsBehavior() },
            { "totality", new TotalityBehavior() },
            { "purpose", new PurposeBehavior() },
            { "overwrite", new OverwriteBehavior() },
            { "anamnesis", new AnamnesisBehavior() },
            { "outburst", new OutburstBehavior() },
            { "grasp", new GraspBehavior() },
            { "impel", new ImpelBehavior() },
            { "fissure", new FissureBehavior() },
            { "apotheosis", new ApotheosisBehavior() },
            { "beckon", new BeckonBehavior() },
            { "splinter", new SplinterBehavior() },
            { "baneful_domain", new BanefulDomainBehavior() },
            { "mindshatter", new MindshatterBehavior() },
            { "gain_schema", new GainSchemaBehavior() },
            { "random_schemas", new RandomSchemasBehavior() },
            { "relief_shot", new ReliefShotBehavior() },
            { "dodging_shot", new DodgingShotBehavior() },
            { "execution_shot", new ExecutionShotBehavior() },
            { "banish", new BanishBehavior() },
            { "mental_weapon", new MentalWeaponBehavior() },
            { "unleashed_impact", new UnleashedImpactBehavior() },
            { "axe", new AxeBehavior() },
            { "auto_strikes", new AutoStrikeBehavior() },
            { "ruin", new RuinBehavior() },
            { "mindscorch", new MindscorchBehavior() },
            { "glimpse", new GlimpseBehavior() },
            { "overload", new OverloadBehavior() },
            { "area_status", new AreaStatusBehavior() },
            { "ordnance", new OrdnanceBehavior() },
            { "divinity", new DivinityBehavior() },
            { "lucidity", new LucidityBehavior() },
            { "grant_sparks", new GrantSparksBehavior() },
        };

        public static void Register(string id, ActionBehavior behavior) { map[id] = behavior; }

        /// <summary>The behavior registered under 'id'. Null or empty: the basic attack. An unknown id is a content mistake
        /// (a typo in an ability's BehaviorId): it is reported once (CoreLog) and plays as the basic attack.</summary>
        public static ActionBehavior Get(string id)
        {
            ActionBehavior b;
            if (id != null && map.TryGetValue(id, out b)) return b;
            if (!string.IsNullOrEmpty(id)) CoreLog.ErrorOnce("behavior:" + id, "Unknown ability behavior id '" + id + "': it plays as basic_attack. Check the ability's BehaviorId (Tools > Combat Test > Validate Content).");
            return map["basic_attack"];
        }

        /// <summary>Is a behavior registered under 'id'?</summary>
        public static bool Has(string id) { return id != null && map.ContainsKey(id); }

        /// <summary>Every registered behavior id (for editors and the content validator).</summary>
        public static IEnumerable<string> Ids { get { return map.Keys; } }
    }
}
