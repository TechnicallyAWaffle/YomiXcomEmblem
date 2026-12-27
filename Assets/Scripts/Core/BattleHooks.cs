using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// One point where rules change a value or step in while the battle works something out (the HitRule model, for things
    /// other than hits): a context object handed to every handler in the order they were added. Rule modules (RuleModule)
    /// add handlers when a battle starts; the core runs the hook and reads the context back. Handlers change the fields
    /// their context names, nothing else; the order they run in is part of the rules (a scale multiplied in another order
    /// can round differently), so modules attach in a fixed order (RuleModules.All).
    /// </summary>
    public class Hook<T>
    {
        private readonly List<System.Action<BattleSimulation, T>> handlers = new List<System.Action<BattleSimulation, T>>();

        public void Add(System.Action<BattleSimulation, T> handler) { handlers.Add(handler); }

        public T Run(BattleSimulation sim, T context)
        {
            for (int i = 0; i < handlers.Count; i++) handlers[i](sim, context);
            return context;
        }

        public int Count { get { return handlers.Count; } }
    }

    // ---- the contexts: what each hook point hands its handlers

    /// <summary>An order's windup about to be set: Scale multiplies it (1: unchanged).</summary>
    public class WindupScaling
    {
        public Unit Actor; public ActionDefinition Def; public UnitCommand Cmd;
        public Unit Target;     // the unit it is aimed at, if any (null for a point)
        public bool FreeAim;    // aimed toward a point with no target yet (UnitCommand.FreeAim)
        public float Scale = 1f;
    }

    /// <summary>An ability starting (not resuming): Transcend says whether it goes Transcended; a rule may have it cast by a
    /// ghost instead (Ghost). Handed to AbilityStarting, AbilityWindupSet and AbilityStarted in turn.</summary>
    public class AbilityStart
    {
        public Unit Unit; public ActionDefinition Def; public UnitCommand Cmd;
        public bool Transcend;
        public bool Ghost;      // Plight Upon Structure: a ghost casts it again (AbilityStarted summons it)
    }

    /// <summary>What a Transcended Move costs the unit: rules add to Strain.</summary>
    public class TranscendedMoveCosting { public Unit Unit; public float Strain; }

    /// <summary>Can this cost of strain take the unit past its maximum? Overflows: its behavior lets it (Block); PastMaxAllowed:
    /// a rule lets it anyway. Def: null for a Transcended Move.</summary>
    public class StrainLimit
    {
        public Unit Unit; public ActionDefinition Def; public float Cost;
        public bool Overflows;
        public bool PastMaxAllowed;
    }

    /// <summary>Strain about to be paid for starting an ability, or a Transcended Move (Def null), before it lands on the unit.</summary>
    public class StrainSpend { public Unit Unit; public ActionDefinition Def; public float Cost; }

    /// <summary>What Block stopped of a hit (its damage before block, less after).</summary>
    public class BlockedDamage { public Unit Target; public float Amount; }

    /// <summary>A Heavy hit on a unit at max strain: does it Unravel?</summary>
    public class UnravelCheck { public Unit Target; public Unit Source; public bool Unravels = true; }

    /// <summary>A unit Unravelling (BattleSimulation.UnravelUnit): a rule may prevent it (UnravelPrevent), scale its stun
    /// (UnravelScale: Scale) or take the stun's place (UnravelStun: StunHandled).</summary>
    public class Unravelling
    {
        public Unit Target; public Unit Source;
        public bool Prevented;
        public float Scale = 1f;
        public float Stun;
        public bool StunHandled;
    }

    /// <summary>A unit dodged and is about to be asked where to dash: a rule may dash it itself (Handled).</summary>
    public class Dodging { public Unit Unit; public Unit Attacker; public bool Handled; }

    /// <summary>A Dash about to move its user: how much faster it goes (Speedup), or whether it is a blink instead.</summary>
    public class Dashing
    {
        public Unit Unit; public Vector3 To; public bool Transcended;
        public float Speedup = 1f;
        public bool Blink;
    }

    /// <summary>An ability's cooldown as it is paid: Scale multiplies it.</summary>
    public class CooldownScaling { public Unit Unit; public ActionDefinition Def; public Unit Target; public float Scale = 1f; }

    /// <summary>A hit about to reach its target: a rule may have another unit step in and take it (By).</summary>
    public class Intercepting { public Unit Source; public Unit Target; public ActionDefinition Def; public AttackEffect Effect; public Unit By; }

    /// <summary>An ability's costs just paid as it starts (its on-windup self statuses still to come).</summary>
    public class PaidCosts { public Unit Unit; public ActionDefinition Def; }

    /// <summary>A question about one unit that rules may answer yes to (Result).</summary>
    public class UnitCheck { public Unit Unit; public bool Result; }

    /// <summary>Every hook point the battle runs (see Hook). Rule modules add to them; the core only runs them.</summary>
    public class BattleHooks
    {
        public readonly Hook<WindupScaling> WindupScale = new Hook<WindupScaling>();
        public readonly Hook<AbilityStart> AbilityStarting = new Hook<AbilityStart>();    // before its windup is worked out
        public readonly Hook<AbilityStart> AbilityWindupSet = new Hook<AbilityStart>();   // its windup is set
        public readonly Hook<AbilityStart> AbilityStarted = new Hook<AbilityStart>();     // it has started (ActionStarted fired)
        public readonly Hook<StrainLimit> StrainLimit = new Hook<StrainLimit>();
        public readonly Hook<StrainSpend> StrainSpending = new Hook<StrainSpend>();
        public readonly Hook<BlockedDamage> Blocked = new Hook<BlockedDamage>();
        public readonly Hook<UnravelCheck> CanUnravel = new Hook<UnravelCheck>();
        public readonly Hook<Unravelling> UnravelPrevent = new Hook<Unravelling>();
        public readonly Hook<Unravelling> UnravelScale = new Hook<Unravelling>();
        public readonly Hook<Unravelling> UnravelStun = new Hook<Unravelling>();
        public readonly Hook<Dodging> Dodging = new Hook<Dodging>();
        public readonly Hook<Dashing> Dashing = new Hook<Dashing>();
        public readonly Hook<CooldownScaling> CooldownScale = new Hook<CooldownScaling>();
        public readonly Hook<Unit> WalkStarting = new Hook<Unit>();     // a new walk (or chase) is about to start
        public readonly Hook<TranscendedMoveCosting> TranscendedMoveCost = new Hook<TranscendedMoveCosting>();
        public readonly Hook<Unit> TranscendedMoveReady = new Hook<Unit>();   // a Transcended Move's windup is over
        public readonly Hook<Unit> TranscendedMoveEnded = new Hook<Unit>();   // one is over, wherever that leaves its unit
        public readonly Hook<Unit> UnitArriving = new Hook<Unit>();     // a unit takes the field (a summon arriving; units already there when a module attaches are its own to see to)
        public readonly Hook<BattleSimulation> Tick = new Hook<BattleSimulation>();   // the end of every tick
        public readonly Hook<BattleSimulation> TimersExpired = new Hook<BattleSimulation>();   // each tick, once timers ran out and before strain recovers
        public readonly Hook<PaidCosts> CostsPaid = new Hook<PaidCosts>();   // an ability's costs are paid as it starts
        public readonly Hook<Unit> DevKilling = new Hook<Unit>();      // the dev menu kills a unit outright
        public readonly Hook<Unit> TranscendedGuardRaised = new Hook<Unit>();   // a Transcended Block goes up
        public readonly Hook<Intercepting> HitIntercepting = new Hook<Intercepting>();   // a hit is about to reach its target (COUNTERSIGN)
        public readonly Hook<UnitCheck> Inviolable = new Hook<UnitCheck>();
        public readonly Hook<UnitCheck> NotExecuted = new Hook<UnitCheck>();   // the last enemy: does a rule keep it from being executed (a Martyr, which dies its own way)?
        public readonly Hook<UnitCheck> HoldingOn = new Hook<UnitCheck>();   // a unit at 0 health: does a rule keep it at 1 (Split The Minds)?
        public readonly Hook<BattleSimulation> PassivesTick = new Hook<BattleSimulation>();   // each tick, after units settle, before the AI watches (Deliverance's parts)   // nothing may stun, void or break it open now (Split The Minds)
    }
}
