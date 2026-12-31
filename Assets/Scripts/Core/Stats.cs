using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Unit stats that modifiers (statuses, growth) can change. Each is read as (base + every Add) x every Multiply; see
    /// Unit.Stat. New values go at the end: assets store the number.
    /// </summary>
    public enum StatId
    {
        MaxHealth,          // fixed for the battle: growth only (baked in when the unit is made)
        MaxStrain,          // fixed: growth only
        StrainRecovery,     // fixed: growth only (strain shed per second)
        StrainRecoveryDelay,// fixed: growth only
        Dodge,              // 0..1
        Block,              // 0..1 (hits never wear it down)
        ActionSpeed,        // scales windups and recoveries; a status's also scales walking
        MoveSpeed,
        DashDistance,
        IncomingAccuracy,   // added to the hit chance of attacks on the unit (Marked)
        DamageDealt,        // multiplier on the unit's attacks (Wrath), base 1
        StrainCost,         // multiplier on what its abilities cost in strain (Wrath: x0), base 1
        GuardBlock,         // multiplier on the Block its guard gives (Living Carapace), base 1
        FocusDelay,         // seconds of focusing before it enters Clear Mind; base BattleSimulation.FocusDelay (Mantra of Focus: Add -0.75)
        FocusStrainRelief,  // strain shed per second while in Clear Mind; base BattleSimulation.FocusStrainPerSecond
        StrainDealt,        // multiplier on the strain its abilities put on enemies (Despair and Panic), base 1
        StunTaken,          // multiplier on how long stuns that land on it last (Block: x0.5), base 1; Unravel and falls ignore it
        [UnityEngine.InspectorName("(retired: vault speed)")] RetiredVaultSpeed,   // keeps the numbers after it in place
        FlightHeight,       // how high it hovers while it flies, in m; base UnitDefinition.FlightHeight (Carapace: Add -4)
        Lifesteal,          // LIFESTEAL: the share of the damage it deals (after block and shields) that heals it, base 0 (Add)
        CooldownReduction,  // how much shorter every ability's cooldown is (0.2: 20%; negative: longer), base 0 (Add): Unit.CooldownMult
        DamageTaken,        // multiplier on the damage that lands on it, damage over time included (a Totalizer's tether: x0.25), base 1
    }

    /// <summary>
    /// An ability's numbers that modifiers can change, per unit (see Unit.ActionStat). New values go at the end.
    /// Duration scales how long everything the ability puts on units lasts (its statuses, a dome) and is read as a scale
    /// (Unit.DurationScale), so give it Multiply modifiers; its Base is the longest of those durations.
    /// </summary>
    public enum ActionStat
    {
        Damage, Windup, Recovery, Cooldown, Range, StunDuration, Accuracy, StrainOnSelf, StrainOnTarget,
        Heal, AreaRadius, BlockPierce, DisplaceDistance, HealthCost,
        [InspectorName("(retired: energy cost)")] RetiredEnergyCost,   // energy was retired; the slot stays because assets save ActionStat as a number
        Duration,
        TranscendStrain,   // the extra strain Transcending it costs (its own, or a granted one's): Stepweaver's Dash
        CritChance,        // its chance (0..1) to strike critically; 0 on every ability until something adds to it (Eye For Weakness)
        CritDamage,        // how much more a critical strike deals (0.75: +75%)
        Weakpoints,        // weakpoints its hits open on enemies (the ability's WeakpointsOnTarget, plus what Etchings add: Gaps In Their Mind)
        Haste,             // HASTE on this ability: its windup and recovery are that much faster; base 0, give it Add modifiers (0.5: +50%), each a source of HASTE (HasteFold)
        Lifesteal,         // the share of this ability's damage (after block and shields) that heals its user, on top of the unit's LIFESTEAL; base 0
        StrainHeal,        // the share of this ability's damage (after block and shields) its user sheds as strain (Strain Heal); base 0
    }

    public enum ModOp { Add, Multiply }

    /// <summary>On/off rules a status gives the unit holding it. New values go at the end (bit by bit).</summary>
    [System.Flags]
    public enum StatusFlags
    {
        None = 0,
        Rooted = 1 << 0,          // can't move or dash (Trap)
        Untargetable = 1 << 1,    // enemies can't target or hit it (Marking Shot's stealth)
        BreaksOnDamage = 1 << 2,  // removed the moment the unit takes damage
        StunImmune = 1 << 3,      // stuns don't land (Block); Unravel always does
        KeepsBlock = 1 << 4,      // no effect any more: hits never wear Block down (kept so assets that set it still load)
        NegatesDamage = 1 << 5,   // hits that land deal no damage and no strain (Transcended Block)
        RedirectsHits = 1 << 6,   // projectiles and single-target melee hits on it go to whoever applied the status (Sanctity)
        Unstoppable = 1 << 7,     // no stun lands and nothing interrupts it, Unravel aside; nothing else moves it (BattleSimulation.CanDisplace) (Subjugate's windup)
        InvertsStrainGain = 1 << 8,   // strain it would gain, from any source, it loses instead (True Inversion)
        BasicAttackOnly = 1 << 9,     // every ability but the unit's basic attack is locked while it lasts (Flurry)
        UnravelsOnExpire = 1 << 10,   // when it runs out, its holder Unravels, whatever its strain (Mark of the Unmaker's Fated)
        Unkillable = 1 << 11,         // its holder's health can't fall below 1 (Split The Minds' windup)
        Maddened = 1 << 12,           // out of its side's control: it keeps using its basic attack on the nearest enemy, or the one the status lends it without one (MADNESS; MaddenedAI)
        ArmsHits = 1 << 13,           // its holder's hits put the TargetStatusesOnHit of the ability that gave it on what they hit (Crippling Pursuit's rounds)
        NoDash = 1 << 14,             // it can't use dashes (abilities whose behavior Dashes: the Dash, Phantom Strike...); dodges still dash (CRIPPLED)
        ResistsKnockback = 1 << 15,   // nothing shoves it away from where the shove came from; pulls still move it (Transcended Block; BattleSimulation.Relocate)
        FollowupWindow = 1 << 16,     // a follow-up's window (a chain, an opener's mark): its clock stands still while its holder walks or dashes (BattleSimulation.ExpireTimers)
        EndsOnFocus = 1 << 17,        // gone the moment its holder Focuses (Scepter Of Tyranny's stage: Focus starts it over)
        StrikesOnExpire = 1 << 19,    // when it runs out, the ability that put it there lands its LinkedAction on its holder (RUPTURED: Delayed Crush; BattleSimulation.ExpireTimers)
        Counters = 1 << 18,           // a counter stance: attacks on its holder skip the dodge roll, so the counter meets them (Parry, Mesmerize; BattleSimulation.RollDodge)
        SpentOnAbility = 1 << 20,     // its holder's next abilities spend it, one use each (StatusSpec.Uses; a Dash doesn't): its ActionModifiers go with each one used (Clear and Steady, INTENTION)
        Taunted = 1 << 21,            // an AI-played holder goes after whoever put it there (its SourceId) while it lasts (BattleSimulation.TargetWeight: Appel's TAUNT)
        HeavyAbilities = 1 << 22,     // its holder's abilities that deal damage are Heavy impacts while it lasts (BattleSimulation.ImpactOf: DENSITY)
        HoldsAtMaxStrain = 1 << 23,   // a Makina holder doesn't break (or change sides) at max strain while it lasts (BattleSimulation.TickMakina: Collapsing Boundary's channel)
        OwnAbilitiesOnly = 1 << 24,   // every ability but those that need this status (their RequiredStatus names it) is locked while it lasts (Peer Across The Cosmos)
        DoublesSchemas = 1 << 25,     // each Schema its holder gains comes twice (Century Caliber; SchemaSystem.Gain)
    }

    /// <summary>A change to one unit stat: added to it, or multiplying it.</summary>
    [System.Serializable]
    public struct Modifier
    {
        public StatId Stat;
        public ModOp Op;
        public float Value;

        public Modifier(StatId stat, ModOp op, float value) { Stat = stat; Op = op; Value = value; }
        public static Modifier Add(StatId stat, float value) { return new Modifier(stat, ModOp.Add, value); }
        public static Modifier Mult(StatId stat, float value) { return new Modifier(stat, ModOp.Multiply, value); }
    }

    /// <summary>A change to one number of one ability (or of every ability, with ActionId empty).</summary>
    [System.Serializable]
    public struct ActionModifier
    {
        [Tooltip("The ActionDefinition.Id it changes; empty = every ability the unit has.")]
        public string ActionId;
        public ActionStat Stat;
        public ModOp Op;
        public float Value;

        public ActionModifier(string actionId, ActionStat stat, ModOp op, float value) { ActionId = actionId; Stat = stat; Op = op; Value = value; }
        public bool AppliesTo(ActionDefinition def) { return string.IsNullOrEmpty(ActionId) || (def != null && def.Id == ActionId); }
    }

    /// <summary>Folding modifiers into a value: (base + adds) x mults.</summary>
    public struct StatFold
    {
        public float AddSum, MultProduct;
        public static StatFold Start { get { return new StatFold { AddSum = 0f, MultProduct = 1f }; } }

        public void Take(ModOp op, float value)
        {
            if (op == ModOp.Add) AddSum += value;
            else MultProduct *= value;
        }

        public void Take(List<Modifier> mods, StatId stat)
        {
            if (mods == null) return;
            for (int i = 0; i < mods.Count; i++) if (mods[i].Stat == stat) Take(mods[i].Op, mods[i].Value);
        }

        public void Take(List<ActionModifier> mods, ActionDefinition def, ActionStat stat)
        {
            if (mods == null) return;
            for (int i = 0; i < mods.Count; i++) if (mods[i].Stat == stat && mods[i].AppliesTo(def)) Take(mods[i].Op, mods[i].Value);
        }

        /// <summary>Only the Multiply modifiers on 'stat' (an area radius following its ability's range).</summary>
        public void TakeMultiplies(List<ActionModifier> mods, ActionDefinition def, ActionStat stat)
        {
            if (mods == null) return;
            for (int i = 0; i < mods.Count; i++) if (mods[i].Stat == stat && mods[i].Op == ModOp.Multiply && mods[i].AppliesTo(def)) MultProduct *= mods[i].Value;
        }

        public float Of(float baseValue) { return (baseValue + AddSum) * MultProduct; }
    }

    /// <summary>
    /// How several sources of HASTE add up: they multiply with diminishing returns. The strongest counts in full, and each
    /// weaker one's bonus is worth 'falloff' (BattleRules.HasteFalloff) times what the one before it was (at 0.5: half, a
    /// quarter...). x2.5 and x1.5 make 2.5 x 1.25. Whichever came first makes no difference. Slows (below 1) multiply in full.
    /// </summary>
    public struct HasteFold
    {
        private float slows, strongest;   // 0 in both: nothing taken yet (HasteFold.Start)
        private List<float> weaker;
        public static HasteFold Start { get { return new HasteFold { slows = 1f, strongest = 1f }; } }

        /// <summary>One source: how many times as fast it makes things (1.5: +50%).</summary>
        public void Take(float speed)
        {
            if (speed <= 1f) { slows *= speed; return; }
            if (strongest <= 1f) { strongest = speed; return; }
            if (weaker == null) weaker = new List<float>();   // a second source: rare enough to be worth a list only then
            weaker.Add(Mathf.Min(speed, strongest));
            strongest = Mathf.Max(speed, strongest);
        }

        public float Of(float falloff)
        {
            float speed = slows * strongest, worth = 1f;
            if (weaker == null) return speed;
            weaker.Sort((a, b) => b.CompareTo(a));
            foreach (var w in weaker) { worth *= falloff; speed *= 1f + (w - 1f) * worth; }
            return speed;
        }
    }

    public static class Stats
    {
        /// <summary>Unit stats fixed for a battle: upgrades to them are baked into the unit when it is made, statuses can't change them.</summary>
        public static bool IsFixed(StatId stat) { return stat <= StatId.StrainRecoveryDelay; }

        /// <summary>An ability's own value for 'stat', before modifiers.</summary>
        public static float Base(ActionDefinition def, ActionStat stat)
        {
            switch (stat)
            {
                case ActionStat.Damage: return def.Damage;
                case ActionStat.Windup: return def.Windup;
                case ActionStat.Recovery: return def.Recovery;
                case ActionStat.Cooldown: return def.Cooldown;
                case ActionStat.Range: return def.Range;
                case ActionStat.StunDuration: return def.StunDuration;
                case ActionStat.Accuracy: return def.BaseAccuracy;
                case ActionStat.StrainOnSelf: return def.StrainOnSelf;
                case ActionStat.StrainOnTarget: return def.StrainOnTarget;
                case ActionStat.Heal: return def.Heal;
                case ActionStat.AreaRadius: return def.AreaRadius;
                case ActionStat.BlockPierce: return def.BlockPierce;
                case ActionStat.DisplaceDistance: return def.DisplaceDistance;
                case ActionStat.HealthCost: return def.HealthCost;
                case ActionStat.Duration: return LongestDuration(def);
                case ActionStat.TranscendStrain: return def.CanTranscend ? def.TranscendStrain : 0f;
                case ActionStat.Weakpoints: return def.WeakpointsOnTarget;
                case ActionStat.CritChance: return def.CritChance;
                case ActionStat.CritDamage: return def.CritDamage;
            }
            return 0f;
        }

        /// <summary>The longest-lasting thing the ability puts on units: a status it grants or inflicts, or its dome.</summary>
        public static float LongestDuration(ActionDefinition def)
        {
            float d = def.ChannelSeconds > 0f ? 0f : def.AuraSeconds;
            if (def.SelfStatuses != null) foreach (var s in def.SelfStatuses) if (s != null) d = Mathf.Max(d, s.Duration);
            if (def.TargetStatusesOnHit != null) foreach (var s in def.TargetStatusesOnHit) if (s != null) d = Mathf.Max(d, s.Duration);
            return d;
        }

        /// <summary>
        /// Does the ability really have this number (so changing it does something)? Its value is above zero, and it is used:
        /// a range needs something to aim at, a stun something that hits, a radius an area. Every ability carries the
        /// defaults (a 15m range, a 0.5s stun) whether it uses them or not. The numbers of what acts for it count too
        /// (ActionBehavior.ActsThrough: a summon's unit): an Etching on a summon is passed on to what it brings in
        /// (BattleSimulation.InheritEtchings).
        /// </summary>
        public static bool Has(ActionDefinition def, ActionStat stat)
        {
            if (def == null) return false;
            if (OwnHas(def, stat)) return true;
            foreach (var d in ActionBehaviors.Get(def.BehaviorId).ActsThrough(def))
                if (d != null && d != def && OwnHas(d, stat)) return true;
            return false;
        }

        /// <summary>Has, from the ability's own fields only.</summary>
        private static bool OwnHas(ActionDefinition def, ActionStat stat)
        {
            if (stat == ActionStat.Damage) return DealsOwnDamage(def);   // a hit, or a dome that hurts (Baneful Domain)
            if (stat == ActionStat.Weakpoints) return def.Damage > 0f;   // any ability that hits for damage can be made to open them
            if (stat == ActionStat.Haste) return def.Windup > 0f || def.Recovery > 0f;   // something to speed up
            if (stat == ActionStat.Lifesteal || stat == ActionStat.StrainHeal) return DealsOwnDamage(def);   // damage to draw on
            if (Base(def, stat) <= 0f) return false;
            switch (stat)
            {
                case ActionStat.Range: return def.Targeting != TargetType.Self && def.Targeting != TargetType.None;
                case ActionStat.StunDuration: return def.Damage > 0f || def.Targeting == TargetType.Enemy;
                case ActionStat.Accuracy: case ActionStat.BlockPierce: return def.Damage > 0f;
                case ActionStat.AreaRadius: return ActionBehaviors.Get(def.BehaviorId).UsesAreaRadius(def);
            }
            return true;
        }

        /// <summary>Does it deal damage itself: a hit (Damage), or a dome that hurts those inside (AuraDamagePerSecond, which
        /// its Damage modifiers scale: BattleSimulation.TickAuraEffects).</summary>
        public static bool DealsOwnDamage(ActionDefinition def) { return def != null && (def.Damage > 0f || def.AuraDamagePerSecond > 0f); }

        /// <summary>Does it deal damage, itself or through what acts for it (a summon's unit)?</summary>
        public static bool DealsDamage(ActionDefinition def) { return Has(def, ActionStat.Damage); }

        /// <summary>Does it hit for damage, itself or through what acts for it (what can strike critically, open or break weakpoints)?</summary>
        public static bool HitsForDamage(ActionDefinition def)
        {
            if (def == null) return false;
            if (def.Damage > 0f) return true;
            foreach (var d in ActionBehaviors.Get(def.BehaviorId).ActsThrough(def)) if (d != null && d != def && d.Damage > 0f) return true;
            return false;
        }


        /// <summary>Can this ability number go below zero? (Only a strain cost: negative relieves strain.)</summary>
        public static bool AllowsNegative(ActionStat stat) { return stat == ActionStat.StrainOnSelf || stat == ActionStat.StrainOnTarget; }   // negative: relief (Minutes Turn To Centuries)
    }
}
