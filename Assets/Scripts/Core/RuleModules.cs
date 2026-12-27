using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// A set of combat rules that aren't one ability's (passives, Etching traits, a boss's parts, a class's rules): it attaches
    /// to a battle once, subscribing to events (BattleSimulation.Triggers), hit rules (AddHitRule) and hook points
    /// (BattleSimulation.Hooks). It holds no state of its own (that lives in the battle), so one instance serves every battle.
    /// The core simulation never names a module's content: it only runs the hooks (DesignPrinciples.md).
    /// </summary>
    public abstract class RuleModule
    {
        public abstract void Attach(BattleSimulation sim);
    }

    /// <summary>Every rule module, in the order they attach to a battle. The order is part of the rules: handlers on the same
    /// hook run in it (a windup scale or an Unravel's stun multiplied in another order can round differently).</summary>
    public static class RuleModules
    {
        public static readonly IReadOnlyList<RuleModule> All = new RuleModule[]
        {
            new PassivesModule(),
            new EtchingModule(),
            new DeliverancePartsModule(),
            new ForsakenModule(),
            new StrategistModule(),
            new DeliverancePassivesModule(),
            new DuelistModule(),
            new TerritoryModule(),
            new MartyrModule(),
        };
    }

    /// <summary>The classes' always-on passives (Passives: strain relief on dodge, Ascension, Karranos Sigil).</summary>
    public class PassivesModule : RuleModule
    {
        public override void Attach(BattleSimulation sim) { Passives.Attach(sim); }
    }

    /// <summary>Units that guard the ground around a map objective (TerritoryRules).</summary>
    public class TerritoryModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            TerritoryRules.Tick(sim);   // whoever is here already picks what it guards before its first decision
            sim.Hooks.PassivesTick.Add((s, _) => TerritoryRules.Tick(s));
        }
    }

    /// <summary>The Martyr hiding among the enemies (MartyrRules).</summary>
    public class MartyrModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            var h = sim.Hooks;
            h.HoldingOn.Add((s, c) => { if (!c.Result && MartyrRules.Collapse(s, c.Unit)) c.Result = true; });
            h.Inviolable.Add((s, c) => { if (!c.Result && MartyrRules.IsCasting(s, c.Unit)) c.Result = true; });
            h.NotExecuted.Add((s, c) => { if (!c.Result && MartyrRules.IsMartyr(s, c.Unit)) c.Result = true; });
            h.DevKilling.Add((s, u) => MartyrRules.Spend(s, u));   // no PURPOSE after a dev kill
            h.Tick.Add((s, _) => MartyrRules.Tick(s));
        }
    }

    /// <summary>The Etchings' rules of their own (EtchingTraits).</summary>
    public class EtchingModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            EtchingTraits.Attach(sim);
            EtchingCombat.Attach(sim);   // the content pass's (LIFESTEAL, EMPOWERED, Break, Commitment, Transcended walks...)
            var h = sim.Hooks;
            h.WindupScale.Add((s, c) =>
            {
                if (!c.FreeAim)   // freely aimed, it has no target to read: only Revenge Maxim, which doesn't look at one
                {
                    if (c.Cmd.TargetUnitId != c.Actor.Id) c.Scale *= EtchingTraits.WindupScale(c.Actor, c.Def, c.Target != null ? c.Target.Position : c.Cmd.TargetPos);   // Senses of Closure
                    if (c.Target != null && c.Target.Team != c.Actor.Team) c.Scale *= EtchingTraits.PerceptionScale(c.Actor, c.Target);   // Perception for Violence
                }
                c.Scale *= EtchingTraits.RevengeScale(c.Actor);   // Revenge Maxim
            });
            h.AbilityWindupSet.Add((s, c) => EtchingTraits.SpendRevenge(s, c.Unit));   // spent by the next ability, whatever it is
            h.StrainLimit.Add((s, c) => { if (EtchingTraits.SuffersPastMax(c.Unit)) c.PastMaxAllowed = true; });   // Suffer Beyond
            h.StrainSpending.Add((s, c) => EtchingTraits.SufferPastMax(s, c.Unit, c.Def, c.Cost));
            h.Blocked.Add((s, c) => EtchingTraits.Dissipate(s, c.Target, c.Amount));   // Dissipation
            h.UnravelScale.Add((s, c) => c.Scale *= EtchingTraits.UnravelStunScale(c.Target));   // Untethered To Sanity
            h.UnravelStun.Add((s, c) => { if (!c.StunHandled && EtchingTraits.Desecrate(s, c.Target, c.Stun)) c.StunHandled = true; });   // Desecrate Your Being
            h.Dodging.Add((s, c) =>
            {
                if (c.Handled || !EtchingTraits.DodgesOnInstinct(c.Unit)) return;   // Instinct Overtakes Methods
                s.DodgeTo(c.Unit, s.InstinctDodgeSpot(c.Unit, c.Attacker));
                c.Handled = true;
            });
            h.Dashing.Add((s, c) =>
            {
                if (c.Transcended && EtchingTraits.DashBlinks(c.Unit)) c.Blink = true;   // Acceleration Bypass
                c.Speedup = EtchingTraits.DashSpeedup(c.Unit);
            });
            h.WalkStarting.Add((s, u) => EtchingTraits.BeginMarch(s, u));   // Avidous March's burst
            h.TranscendedGuardRaised.Add((s, u) => EtchingTraits.PrimeRevenge(s, u));   // Revenge Maxim
            h.Tick.Add((s, _) => EtchingTraits.Tick(s));
            h.Tick.Add((s, _) => EtchingCombat.Tick(s));
        }
    }

    /// <summary>Deliverance's parts (DeliveranceParts: Syne, Alio, Revl, Wex).</summary>
    public class DeliverancePartsModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            DeliveranceParts.Attach(sim);
            var h = sim.Hooks;
            // Plight Upon Structure (Alio): an imprinted ability that costs strain, Transcended, is cast again by a ghost instead.
            h.AbilityStarting.Add((s, c) =>
            {
                if (c.Cmd.Transcend && c.Unit.Passives.Contains(DeliveranceParts.PlightUponStructure) && c.Unit.Imprinted.Contains(c.Def.Id)
                    && s.StrainCostOf(c.Unit, c.Def, c.Cmd.TargetUnitId) > 0f) { c.Ghost = true; c.Transcend = false; }
            });
            h.AbilityStarted.Add((s, c) => { if (c.Ghost) DeliveranceParts.SummonGhost(s, c.Unit, c.Cmd); });
            // Single-Minded Perfection (Revl): never Unravels; EQUIPOSE instead.
            h.UnravelPrevent.Add((s, c) =>
            {
                if (!c.Prevented && c.Target.Passives.Contains(DeliveranceParts.SingleMindedPerfection) && DeliveranceParts.CastEquipose(s, c.Target)) c.Prevented = true;
            });
            // Last Attachments (Wex): its guard is cheaper from the moment it is on the field.
            h.PassivesTick.Add((s, _) => DeliveranceParts.Tick(s));
            h.UnitArriving.Add(LastAttachments);
            foreach (var u in sim.State.Units) LastAttachments(sim, u);   // the ones already there
        }

        private static void LastAttachments(BattleSimulation s, Unit u)
        {
            if (u.Passives.Contains(DeliveranceParts.LastAttachments) && !u.SpentOnce.Contains(DeliveranceParts.LastAttachments)) DeliveranceParts.CheapenGuard(s, u);
        }
    }

    /// <summary>The Forsaken's rules (ForsakenRules: Entropy Beast, its forms; ForsakenPsyche: its abilities between casts).</summary>
    public class ForsakenModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            var h = sim.Hooks;
            h.StrainLimit.Add((s, c) =>
            {
                if (ForsakenRules.HeldToLimit(c.Unit)) c.Overflows = false;           // Diverged: not even Block goes past max
                if (ForsakenRules.CapsEntropy(c.Unit)) c.PastMaxAllowed = true;        // Composed: anything may
            });
            h.StrainSpending.Add((s, c) => ForsakenRules.NoteSpending(c.Unit, c.Cost));
            h.CanUnravel.Add((s, c) => { if (c.Target.Passives.Contains(ForsakenRules.EntropyBeast)) c.Unravels = false; });   // it turns Diverged instead
            h.TimersExpired.Add((s, _) => ForsakenRules.Tick(s));   // NEUROSIS, HYSTERIA, REGRESSION (and its abilities between casts)
            h.CostsPaid.Add((s, c) => { if (c.Def.HysteriaOnUse > 0) ForsakenRules.AddHysteria(s, c.Unit, c.Def.HysteriaOnUse); });   // Devour
        }
    }

    /// <summary>The Strategist's rules (StrategistPassives: Conscience Flows Into A Shell).</summary>
    public class StrategistModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            sim.Hooks.CooldownScale.Add((s, c) => c.Scale *= StrategistPassives.CooldownScale(c.Unit, c.Target));
            sim.Hooks.PassivesTick.Add((s, _) => ForceSystem.ShareWithSummons(s));   // Conscience Flows Into A Shell
        }
    }

    /// <summary>The Duelist's rules (Countersign: a marked attacker's hit goes to the Duelist instead).</summary>
    public class DuelistModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            sim.Hooks.HitIntercepting.Add((s, c) => { if (c.By == null) c.By = Countersign.Intercept(s, c.Source, c.Target, c.Def, c.Effect); });
        }
    }

    /// <summary>Deliverance's own passives (DeliverancePassives: unravel_resistance).</summary>
    public class DeliverancePassivesModule : RuleModule
    {
        public override void Attach(BattleSimulation sim)
        {
            sim.Hooks.DevKilling.Add((s, u) => u.SpentOnce.Add(DeliverancePassives.SplitTheMinds));   // no next phase after a dev kill
            sim.Hooks.Inviolable.Add((s, c) => { if (!c.Result && DeliverancePassives.IsSplitting(c.Unit)) c.Result = true; });
            sim.Hooks.HoldingOn.Add((s, c) => { if (!c.Result && DeliverancePassives.SplitAtDeath(s, c.Unit)) c.Result = true; });   // its next phase starts   // Split The Minds: nothing stops it
            sim.Hooks.UnravelScale.Add((s, c) =>
            {
                if (c.Target.Passives.Contains(DeliverancePassives.UnravelResistance)) c.Scale *= Mathf.Clamp01(s.Rules.Deliverance.UnravelResistanceScale);
            });
        }
    }
}
