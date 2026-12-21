using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static UnitGrowth Growth(params string[] traits)
    {
        var g = new UnitGrowth();
        foreach (var t in traits) g.Traits.Add(new UnitTrait { Id = t });
        return g;
    }

    static void RoundNTests()
    {
        Console.WriteLine("\nRound N: Etchings (the upgrade draft, their effects), focus drain steps");
        var classes = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm };
        foreach (var c in classes) c.Id = c.DisplayName;
        var catalog = Fake.Make<ContentCatalog>();
        catalog.Units = classes.ToList();
        var config = TestProgression(classes);
        config.Etchings = TestEtchings.All(); config.EtchingsOffered = 6;
        Func<string, EtchingDefinition> E = config.Etching;
        var fighter = squad.Melee;
        var block = fighter.Universal;
        var trance = fighter.Actions.First(a => a.Id == "battle_trance");
        var withCooldown = fighter.Actions.First(a => a.Cooldown > 0f && a.Damage > 0f);

        // --- What a One Ability Etching can go on: only abilities with the number it changes.
        Check(!E("etching_of_complexity").CanEtch(block) && !E("etching_of_summation").CanEtch(block) && E("etching_of_summation").CanEtch(fighter.BasicAttack)
              && E("etching_of_recurrence").CanEtch(trance) && E("etching_of_efficiency").CanEtch(withCooldown) && (fighter.BasicAttack.Cooldown > 0f || !E("etching_of_efficiency").CanEtch(fighter.BasicAttack))
              && !E("minds_reach").CanEtch(fighter.BasicAttack),
            "Etchable: no range or damage Etching on Block, Recurrence on Battle Trance, Efficiency only with a cooldown");

        // --- The draft: 6 different Etchings each (the same again for the same seed and mission); taking one draws afresh.
        {
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 5);
            roster.MissionIndex = 1;
            Progression.BeginUpgrades(roster, config, catalog);
            var first = roster.Members.Select(m => string.Join(",", m.Offer)).ToList();
            Progression.BeginUpgrades(roster, config, catalog);
            bool same = roster.Members.Select(m => string.Join(",", m.Offer)).SequenceEqual(first);
            bool ok = roster.Members.All(m => m.Offer.Count == 6 && m.Offer.Distinct().Count() == 6
                && m.Offer.All(id => E(id).Scope == EtchingScope.Unit || Progression.Etchable(m, catalog.Unit(m.Class), E(id)).Count > 0));
            roster.MissionIndex = 2; Progression.BeginUpgrades(roster, config, catalog);
            bool differs = !roster.Members.Select(m => string.Join(",", m.Offer)).SequenceEqual(first);
            Check(ok && same && differs, "Draft: each member is offered 6 different Etchings; same seed and mission, same offer (" + first[1] + ")");

            var m1 = roster.Members[1];
            m1.Offer = new List<string> { "etching_of_summation", "minds_reach" };
            bool noAbility = !Progression.TakeEtching(roster, m1, fighter, E("etching_of_summation"), config) && !Progression.TakeEtching(roster, m1, fighter, E("etching_of_summation"), config, block.Id);
            bool onBasic = Progression.TakeEtching(roster, m1, fighter, E("etching_of_summation"), config, fighter.BasicAttack.Id);
            bool redrawn = m1.Offer.Count == 6 && !m1.Offer.Contains("etching_of_summation") && !m1.Offer.Contains("minds_reach");
            bool notOffered = !Progression.TakeEtching(roster, m1, fighter, E("minds_reach"), config);
            Check(config.Etching("symbols_of_memory") == null && noAbility && onBasic && redrawn && notOffered && m1.Etchings.Count == 1 && m1.Etchings[0].ActionId == fighter.BasicAttack.Id && m1.Etchings[0].Grasp == 20,
                "Taking: Summation needs an ability it can go on (not Block), uses 20 Grasp, and a fresh 6 are drawn (Symbols of Memory is gone)");
        }

        // --- Growth in battle: stats, every ability's range, one ability's numbers (stacking multiplicatively).
        {
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 1);
            var m = roster.Members[1];
            if (!m.Unlocked.Contains(withCooldown.Id)) m.Unlocked.Add(withCooldown.Id);
            foreach (var p in new[] { "minds_reach", "senses_of_space", "living_carapace" }) m.Etchings.Add(new EtchingPick { Id = p });
            m.Etchings.Add(new EtchingPick { Id = "etching_of_summation", ActionId = fighter.BasicAttack.Id });
            m.Etchings.Add(new EtchingPick { Id = "etching_of_summation", ActionId = fighter.BasicAttack.Id });
            m.Etchings.Add(new EtchingPick { Id = "etching_of_efficiency", ActionId = withCooldown.Id });
            var slot = Campaign.Squad(roster, catalog, config).First(s => s.Member == m);
            var u = Campaign.MakeUnit(slot, "f", Vector3.zero);
            var basic = fighter.BasicAttack;
            bool stats = u.MaxStrain == fighter.MaxStrain + 30f && u.MaxHealth == fighter.MaxHealth + 30f
                         && Math.Abs(u.EffectiveMoveSpeed() - (fighter.MoveSpeed + 2f)) < 1e-3f && Math.Abs(u.DashDistanceNow() - fighter.DashDistance * 1.5f) < 1e-3f;
            bool range = Math.Abs(u.ActionStat(basic, ActionStat.Range) - basic.Range * 1.3f) < 1e-3f && Math.Abs(u.ActionStat(withCooldown, ActionStat.Range) - withCooldown.Range * 1.3f) < 1e-3f;
            bool damage = Math.Abs(u.ActionStat(basic, ActionStat.Damage) - basic.Damage * 1.69f) < 1e-3f && Math.Abs(u.ActionStat(withCooldown, ActionStat.Damage) - withCooldown.Damage) < 1e-3f;
            bool cooldown = Math.Abs(u.ActionStat(withCooldown, ActionStat.Cooldown) - withCooldown.Cooldown * 0.7f) < 1e-3f && basic.Damage == fighter.BasicAttack.Damage;
            Check(stats && range && damage && cooldown && u.Etchings.Count == 6 && u.Etchings.Count(n => n.ActionId == basic.Id) == 2,
                "Growth: +30 strain and health, +2 m/s, x1.5 dash, every range x1.3, Summation twice x1.69 on " + basic.DisplayName + " only, Efficiency x0.7 cooldown; assets untouched");
        }

        // --- Etching of Recurrence: what the ability puts on units lasts 40% longer (Battle Trance: 6s -> 8.4s).
        {
            var g = new UnitGrowth(); g.ActionModifiers.Add(new ActionModifier(trance.Id, ActionStat.Duration, ModOp.Multiply, 1.4f));
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, g); p.Strain = 50f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, trance.Id), u.Id) : UnitCommand.Wait(u.Id, 1f), 6);
            var timer = Ev(sim, EventType.StatusTimer).Where(x => x.TargetId == "p" && ((StatusTimerInfo)x.Payload).Id == trance.SelfStatuses[0].Id).Select(x => (StatusTimerInfo)x.Payload).FirstOrDefault();
            Check(Math.Abs(timer.Duration - trance.SelfStatuses[0].Duration * 1.4f) < 0.01f, "Recurrence: Battle Trance's trance lasts " + timer.Duration.ToString("0.0") + "s (x1.4)");
        }

        // --- Living Carapace: the guard's Block is 25% more.
        {
            var g = new UnitGrowth(); g.UnitModifiers.Add(Modifier.Mult(StatId.GuardBlock, 1.25f));
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, g);
            var plain = U(fighter, "q", Team.Player, 4, 0);
            var st = new BattleState(); st.Units.AddRange(new[] { p, plain, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            float guarded = -1f, plainGuard = -1f;
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>   // the guard is up as the windup starts
            {
                if (ctx.Action != block) return;
                float held = ctx.Subject.EffectiveBlock() + sim.Guards.Of(ctx.Subject).Block;
                if (ctx.Subject.Id == "p") guarded = held; else plainGuard = held;
            });
            var used = new HashSet<string>();
            Run(sim, u => used.Add(u.Id) ? UnitCommand.UseAction(u.Id, A(u, block.Id), u.Id) : UnitCommand.Wait(u.Id, 1f), 4);
            float spec = block.SelfStatuses[0].Total(StatId.Block, false);
            Check(Math.Abs(guarded - Mathf.Clamp01(fighter.BaseBlock + spec * 1.25f)) < 1e-3f && Math.Abs(plainGuard - Mathf.Clamp01(fighter.BaseBlock + spec)) < 1e-3f,
                "Living Carapace: guarding gives " + guarded.ToString("0.00") + " block (plain " + plainGuard.ToString("0.00") + ")");
        }

        // --- Focus: strain drains in 0.1s steps at the same rate; Mantra of Focus focuses 0.75s sooner and sheds 5/s more.
        foreach (bool mantra in new[] { false, true })
        {
            var g = new UnitGrowth();
            if (mantra) { g.UnitModifiers.Add(Modifier.Add(StatId.FocusDelay, -0.75f)); g.UnitModifiers.Add(Modifier.Add(StatId.FocusStrainRelief, 5f)); }
            var p = Unit.FromDefinition(gunner, "p", Team.Player, Vector3.zero, null, g); p.StrainRecoveryPerSecond = 0f; p.Strain = 90f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 92, enemyAI: new WaitAI());
            Run(sim, u => UnitCommand.Wait(u.Id, 0.25f), 20);
            var started = Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "p");
            var focused = Ev(sim, EventType.StatusApplied).First(x => x.TargetId == "p" && (string)x.Payload == StatusIds.ClearMind);
            var drains = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "p" && ((StrainInfo)x.Payload).Amount < 0f).Take(6).ToList();
            float rate = mantra ? sim.Rules.FocusStrainPerSecond + 5f : sim.Rules.FocusStrainPerSecond;
            bool steps = drains.Count == 6 && Enumerable.Range(1, 5).All(i => Math.Abs(drains[i].SimTime - drains[i - 1].SimTime - BattleSimulation.RateStepSeconds) < 1e-3f)
                         && drains.All(x => Math.Abs(((StrainInfo)x.Payload).Amount + rate * BattleSimulation.RateStepSeconds) < 1e-3f);
            float delay = focused.SimTime - started.SimTime;
            Check(steps && Math.Abs(delay - (mantra ? sim.Rules.FocusDelay - 0.75f : sim.Rules.FocusDelay)) < 0.03f,
                (mantra ? "Mantra of Focus: " : "Focus: ") + "Focused after " + delay.ToString("0.00") + "s, then -" + (rate * BattleSimulation.RateStepSeconds).ToString("0.0#") + " strain every " + BattleSimulation.RateStepSeconds + "s (" + rate + "/s)");
        }

        // --- Senses of Closure: point-blank, the windup is half; at the edge of range, unchanged.
        {
            float Windup(float dist)
            {
                var p = Unit.FromDefinition(gunner, "p", Team.Player, Vector3.zero, null, Growth(EtchingTraits.ClosingWindup));
                var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, dist) });
                var sim = new BattleSimulation(st, 4, enemyAI: new WaitAI());
                int n = 0;
                Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, rifle, "e") : UnitCommand.Wait(u.Id, 1f), 3);
                return ((ActionStartedInfo)Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "p").Payload).Windup;
            }
            float baseWindup = rifle.Windup / gunner.ActionSpeed, near = Windup(rifle.Range * 0.1f), far = Windup(rifle.Range - 0.01f);
            Check(Math.Abs(near - baseWindup * (1f - 0.5f * 0.9f)) < 1e-3f && Math.Abs(far - baseWindup) < 0.01f,
                "Senses of Closure: windup " + near.ToString("0.00") + "s at 10% of range, " + far.ToString("0.00") + "s at its edge (" + baseWindup.ToString("0.00") + "s plain)");
        }

        // --- Persistent Algorithms: each strain spent adds a Compiled stack (1s); each stack is 10% off strain costs.
        {
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Growth(EtchingTraits.Compiled));
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            float cost = block.StrainOnSelf, after = -1f;
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx => { if (ctx.Subject.Id == "p" && after < 0f) after = sim.StrainCostOf(ctx.Subject, block); });
            Run(sim, u => UnitCommand.UseAction(u.Id, A(u, block.Id), u.Id), 2);
            var paid = Ev(sim, EventType.StrainChanged).First(x => x.ActorId == "p" && ((StrainInfo)x.Payload).Amount > 0f);
            var unit = sim.GetUnit("p");
            for (int i = 0; i < 6; i++) sim.Triggers.Fire(new TriggerContext { Type = TriggerType.StrainSpent, Sim = sim, Subject = unit, Amount = 1f });
            var compiled = unit.GetStatus(EtchingTraits.CompiledStatus);
            Check(Math.Abs(((StrainInfo)paid.Payload).Amount - cost) < 1e-3f && Math.Abs(after - cost * 0.9f) < 1e-3f && compiled != null && compiled.Stacks == 5
                  && Math.Abs(sim.StrainCostOf(unit, block) - cost * 0.5f) < 1e-3f,
                "Persistent Algorithms: Block costs " + cost + ", then " + after.ToString("0") + " with a Compiled stack; at most 5 stacks, half price (" + sim.StrainCostOf(unit, block).ToString("0") + ")");
            var later = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int k = 0;
            Run(later, u => k++ == 0 ? UnitCommand.UseAction(u.Id, A(u, block.Id), u.Id) : UnitCommand.Wait(u.Id, 2f), 3);
            Check(!later.GetUnit("p").HasStatus(EtchingTraits.CompiledStatus), "Persistent Algorithms: Compiled wears off after 1s");
        }
    }
}
