namespace TacticsGame.Core
{
    /// <summary>When a hit rule runs, in the order an attack resolves (BattleSimulation.ApplyAttack).</summary>
    public enum HitStage
    {
        Aiming,   // before the hit roll: change AccuracyBonus
        Damage,   // the hit landed and wasn't dodged, before block: change DamageMultiplier
        Landed,   // damage, strain and the Damage event are done, before reactions (interrupts, statuses, stun); the target is alive
        Resolved, // the attack is over, however it ended (missed, dodged, killed, or landed with its reactions and stun): tidy up
    }

    /// <summary>A rule that reads or changes a hit as it resolves (see BattleSimulation.AddHitRule).</summary>
    public delegate void HitRule(BattleSimulation sim, HitContext hit);

    /// <summary>
    /// One attack on one unit as it resolves, passed through the hit steps and to every HitRule: who hit whom with what,
    /// and the numbers worked out so far. Rules change the fields their stage names; the steps after read them.
    /// </summary>
    public class HitContext
    {
        public Unit Source, Target;
        public ActionDefinition Definition;
        public AttackEffect Effect;

        // Aiming
        public float Exposure = 1f;        // how much of the target is open to a ranged shot (cover)
        public float AccuracyBonus;        // added to the hit chance
        public float HitChance;

        // Damage
        public float Dodge, Block;         // the target's, as the tick began (simultaneous hits all see the same)
        public float DamageMultiplier = 1f;// rules multiply this (Lethal Prescience on a stunned target)
        public float Raw, Dealt;           // before and after block (and shields)
        public float Shielded;             // what shields on the target soaked up of it (AbsorbWithShields)
        public bool Negated;               // a Transcended Block: no damage, no strain, no wear
        public bool Guarded;               // a shield held toward it met it (GuardSystem): Block and StunScale already count it
        public bool Connected;             // it was struck for real: past the hit roll and any counter, its damage worked out
        public bool Critical;              // it struck critically (BattleSimulation.CritChanceFor): DamageMultiplier already counts it
        public int WeakpointsBroken;       // weakpoints this hit broke (WeakpointSystem.BreakOnHit): DamageMultiplier counts them, and its stun and strain will
        /// <summary>The target's shields soaked all of it: it doesn't knock anyone out of the air or break a channel.</summary>
        public bool Soaked { get { return Shielded > 0f && Dealt <= 1e-4f; } }

        // Landed
        public bool Unravel;               // a Heavy hit at max strain: unravels, whatever the target is immune to
        public float StunFor;              // seconds of stun this hit gives (0 = none)
        public float StunScale = 1f;       // rules multiply this, and StunFor follows it (Break)
        public bool WillStun { get { return Unravel || StunFor > 0f; } }
        /// <summary>How it lands: the ability's impact, or Heavy if the attack says so (AttackEffect.Heavy).</summary>
        public ImpactType Impact { get { return Effect != null && Effect.ImpactOverride.HasValue ? Effect.ImpactOverride.Value : Effect != null && Effect.Heavy ? ImpactType.Heavy : Definition.Impact; } }
        /// <summary>Where it comes from: AttackEffect.From, else where Source is.</summary>
        public UnityEngine.Vector3 Origin { get { return Effect != null && Effect.From.HasValue ? Effect.From.Value : Source.Position; } }
        /// <summary>A reflecting status its target held as the hit came in (StatusEffect.ReflectShare: Wrathful Reflection).</summary>
        public StatusEffect Reflector;
    }
}
