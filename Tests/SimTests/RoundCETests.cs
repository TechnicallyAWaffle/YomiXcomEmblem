using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundCETests()
    {
        Console.WriteLine("\nRound CE: objective categories, the Totalizer, the Martyr and PURPOSE, Cooldown Reduction, strain per mission");
        Func<Unit, UnitCommand> waitAll = u => UnitCommand.Wait(u.Id, 0.2f);
        var purpose = enemies.Martyr.Actions[0];
        Func<UnitDefinition, int, UnitDefinition> costing = (d, points) => { d.PointCost = points; return d; };

        // --- The Totalizer: tied to an enemy of 4+ points, never a cheaper one; a quarter of the damage, 25% FORCE; its fall maddens it.
        {
            costing(enemies.Monarch, 8); costing(enemies.Caster, 2);
            var t = U(enemies.Totalizer, "t", Team.Enemy, 0, 20); var m = U(enemies.Monarch, "m", Team.Enemy, 5, 15); var c = U(enemies.Caster, "c", Team.Enemy, -5, 15);
            var p = U(squad.Tank, "p", Team.Player, 0, 0); p.MaxHealth = p.Health = 5000f;
            var sim = DSim(t, m, c, p);
            RunTo(sim, 0.3f, waitAll);
            m = sim.GetUnit("m"); t = sim.GetUnit("t"); p = sim.GetUnit("p");
            bool tied = m.HasStatus("totality") && !sim.GetUnit("c").HasStatus("totality") && m.Statuses.Find(s => s.Id == "totality").SourceId == "t";
            Check(tied && Math.Abs(m.DamageTakenMult() - 0.25f) < 1e-4f && Math.Abs(m.DamageDealtMult() - 1.25f) < 1e-4f,
                "Totalizer: ties itself to the Monarch, not the Caster: x" + m.DamageTakenMult().ToString("0.00") + " damage taken, x" + m.DamageDealtMult().ToString("0.00") + " dealt");
            float before = m.Health;
            sim.DealTickDamage(p, m, 40f, purpose);
            Check(Math.Abs(before - m.Health - 10f) < 0.01f, "Totalizer: 40 damage over time takes " + (before - m.Health).ToString("0.0") + " health");
            t.LastAttackerId = "p"; t.Health = 0f;
            RunTo(sim, sim.Now + 0.1f, waitAll);
            var mad = m.Statuses.Find(s => s.Id == StatusIds.Madness);
            Check(!t.IsAlive && !m.HasStatus("totality") && mad != null && Math.Abs(mad.ExpiresAt - sim.Now - 5f) < 0.2f && Math.Abs(m.DamageDealtMult() - 1f) < 1e-4f && m.EffectiveDodge() <= 0f,
                "Totalizer down: the tie is gone and the Monarch is Maddened for 5s, without Dodge");
            RunTo(sim, sim.Now + 5.2f, waitAll);
            Check(!m.HasStatus(StatusIds.Madness), "Totalizer down: the MADNESS ends");
        }

        // --- The Martyr killed early: it holds on, UNKILLABLE and UNSTOPPABLE, winds PURPOSE up, and takes its enemies with it.
        {
            var sim = MartyrBattle(purpose);
            var b = sim.GetUnit("b"); var near = sim.GetUnit("near"); var far = sim.GetUnit("far"); var ally = sim.GetUnit("ally");
            RunTo(sim, 3f, waitAll);
            bool secret = !b.HasStatus(MartyrRules.StatusId) && !Ev(sim, EventType.AbilityFx).Any(e => ((FxInfo)e.Payload).Kind.StartsWith("martyr"));
            b.LastAttackerId = "near"; b.Health = 0f;
            RunTo(sim, 3.2f, waitAll);
            bool held = b.IsAlive && b.ActiveAction != null && b.ActiveAction.Definition == purpose && b.IsUnstoppable && b.HasFlag(StatusFlags.Unkillable);
            Check(secret && held && Ev(sim, EventType.AbilityFx).Any(e => ((FxInfo)e.Payload).Kind == MartyrRules.CollapseFx), "Martyr: nothing tells on it; killed, it holds on and casts PURPOSE");
            b.Health = 0f;
            sim.UnravelUnit(b, near); sim.StunUnit(b, 3f, near);
            RunTo(sim, 4f, waitAll);
            Check(b.IsAlive && b.ActiveAction != null && b.ActiveAction.Definition == purpose, "PURPOSE: neither another killing blow, a stun nor an Unravel stops it");
            float allyHealth = ally.Health, farHealth = far.Health;
            RunTo(sim, 5.3f, waitAll);
            float hit = Ev(sim, EventType.Damage).Where(e => e.TargetId == "near" && ((DamageInfo)e.Payload).ActionId == "purpose").Select(e => ((DamageInfo)e.Payload).Amount).DefaultIfEmpty(0f).First();
            float stun = Ev(sim, EventType.Stun).Where(e => e.TargetId == "near").Select(e => ((StunInfo)e.Payload).Duration).DefaultIfEmpty(0f).Max();
            Check(!b.IsAlive && hit > 40f && Math.Abs(stun - 2f) < 0.05f && ally.Health == allyHealth && far.Health == farHealth,
                "PURPOSE: it dies; " + hit.ToString("0") + " damage and a " + stun.ToString("0.0") + "s stun at 10m, nothing at 35m, nothing to its allies");
            // The zone outlives it: 10 a second to who stands in it, for 20s, as wide as the blast.
            float h0 = near.Health;
            RunTo(sim, 15.3f, waitAll);
            float lost = h0 - near.Health;
            RunTo(sim, 24f, waitAll);
            bool still = near.Health < h0 - lost - 50f;
            RunTo(sim, 25.6f, waitAll);
            float h1 = near.Health;
            RunTo(sim, 27f, waitAll);
            var zone = Ev(sim, EventType.AuraStarted).Select(e => (AuraInfo)e.Payload).First(a => a.ActionId == "purpose");
            Check(Math.Abs(lost - 100f) < 5f && still && near.Health == h1 && far.Health == farHealth && ally.Health == allyHealth && Math.Abs(zone.Radius - 25f) < 0.01f,
                "PURPOSE's zone: " + (lost / 10f).ToString("0.0") + " damage a second within " + zone.Radius.ToString("0") + "m, over after 20s, the squad's side only");
        }

        // --- Left alone: it gives itself away at 15s, and casts it itself at 20s, twice as wide. Its killer's timing in between doesn't matter.
        {
            var sim = MartyrBattle(purpose);
            var b = sim.GetUnit("b"); var far = sim.GetUnit("far");
            RunTo(sim, 14.9f, waitAll);
            bool secret = !b.HasStatus(MartyrRules.StatusId);
            RunTo(sim, 15.2f, waitAll);
            bool revealed = b.HasStatus(MartyrRules.StatusId) && Ev(sim, EventType.AbilityFx).Any(e => ((FxInfo)e.Payload).Kind == MartyrRules.RevealFx);
            RunTo(sim, 19.8f, waitAll);
            bool notYet = b.ActiveAction == null || b.ActiveAction.Definition != purpose;
            RunTo(sim, 20.3f, waitAll);
            bool casts = b.ActiveAction != null && b.ActiveAction.Definition == purpose;
            float farHealth = far.Health;
            RunTo(sim, 22.4f, waitAll);
            var zone = Ev(sim, EventType.AuraStarted).Select(e => (AuraInfo)e.Payload).First(a => a.ActionId == "purpose");
            Check(secret && revealed && notYet && casts, "Martyr left alone: known at 15s, PURPOSE at 20s (" + secret + revealed + notYet + casts + ")");
            Check(!b.IsAlive && far.Health < farHealth - 40f && Math.Abs(zone.Radius - 50f) < 0.01f, "PURPOSE by itself: twice as wide (" + zone.Radius.ToString("0") + "m), and its zone too");

            var early = MartyrBattle(purpose);
            RunTo(early, 17f, waitAll);
            early.GetUnit("b").Health = 0f;
            RunTo(early, 19.6f, waitAll);
            var small = Ev(early, EventType.AuraStarted).Select(e => (AuraInfo)e.Payload).First(a => a.ActionId == "purpose");
            Check(!early.GetUnit("b").IsAlive && Math.Abs(small.Radius - 25f) < 0.01f, "Killed once it is known: PURPOSE as wide as usual (" + small.Radius.ToString("0") + "m)");
        }

        // --- The last enemy, a Martyr: not executed, PURPOSE goes off, and only then is the battle won. A prediction doesn't tell on it; a fork keeps it.
        {
            var sim = MartyrBattle(purpose, false);
            sim.HoldVictory = false;
            var b = sim.GetUnit("b");
            RunTo(sim, 1f, waitAll);
            bool noMark = sim.Executions.Threshold <= 0f;
            var fork = sim.Fork(); var predicted = sim.Fork(); predicted.NoExecutions = true;
            foreach (var s in new[] { sim, fork, predicted }) { s.GetUnit("b").LastAttackerId = "near"; s.GetUnit("b").Health = 0f; RunTo(s, 1.3f, waitAll); }
            Check(noMark && b.IsAlive && sim.Outcome == BattleOutcome.InProgress && fork.GetUnit("b").IsAlive && !predicted.GetUnit("b").IsAlive,
                "The last enemy a Martyr: no execution, it holds on (in a fork too); a prediction shows it simply falling");
            RunTo(sim, 4f, waitAll);
            Check(!b.IsAlive && sim.Outcome == BattleOutcome.PlayerVictory, "PURPOSE over, the battle is won (" + sim.Outcome + ")");
        }

        // --- The builder: two objectives are one of each category; the assigned ones take their enemy along, and the Totalizer a spawn point.
        {
            var omen = Opt(enemies.Omen, 3, 1, 3); var obl = Opt(enemies.Obliterator, 4, 1, 1); var tot = Opt(enemies.Totalizer, 3, 1, 1);
            var conv = Opt(enemies.Convergence, 7, 1, 1); var fifth = Opt(enemies.FifthNotion, 2, 1, 1); var martyr = Opt(enemies.Martyr, 4, 1, 1);
            var s = new MissionBuilderSettings { StartingPoints = 60, PointsPerMission = 0, ObjectivesMin = 2, ObjectivesMax = 2, MaxObjectives = 2, FirstWavePoints = 10,
                Enemies = new List<SpawnOption> { Opt(enemies.Caster, 2, 1, 4), Opt(enemies.Monarch, 6, 1, 1), Opt(enemies.Brutebeast, 3, 1, 3) },
                Objectives = new List<SpawnOption> { omen, obl, tot, conv, fifth, martyr } };
            var byId = s.Objectives.ToDictionary(o => o.UnitId, o => o.Unit);
            bool each = true, points = true, carriers = true; var seen = new HashSet<string>(); int spent = 0;
            for (int seed = 0; seed < 200; seed++)
            {
                var plan = MissionBuilder.Build(s, 3, new List<string> { "a" }, id => 4, new MissionRunState(), new System.Random(seed));
                each &= plan.Objectives.Count == 2 && plan.Objectives.Select(o => byId[o.UnitId].Category).Distinct().Count() == 2;
                foreach (var o in plan.Objectives)
                {
                    seen.Add(o.UnitId);
                    points &= byId[o.UnitId].Bodiless ? o.SpawnPoint == -1 : o.SpawnPoint >= 0;
                    if (byId[o.UnitId].CarrierMinCost > 0) carriers &= s.Enemies.First(e => e.UnitId == o.CarrierUnitId).Cost >= byId[o.UnitId].CarrierMinCost && plan.Enemies.Any(e => e.UnitId == o.CarrierUnitId && e.ArriveAfter == 0f);
                }
                if (plan.PointsSpent > plan.Points) spent++;
            }
            Check(each && seen.Count == 6, "Builder: two objectives are always an Objective and a Disruptor (all " + seen.Count + " come up)");
            Check(points && carriers && spent == 0, "Builder: a Totalizer stands on a spawn point, a Martyr on none, each with an enemy worth enough there from the start");
        }

        // --- Strain per mission; Cooldown Reduction.
        {
            var o = enemies.Obliterator; o.StrainPerMission = 7f;
            Check(o.ObjectiveStrainBonus(0) == 0f && o.ObjectiveStrainBonus(3) == 21f, "Strain Per Mission: +7 for each mission before");
            o.StrainPerMission = 0f;
            var u = U(squad.Tank, "u", Team.Player, 0, 0);
            var def = u.Actions.First(a => a != null && a.Cooldown > 1f);
            float full = u.ActionStat(def, ActionStat.Cooldown);
            u.Statuses.Add(new StatusEffect { Id = "x", ExpiresAt = float.MaxValue, Modifiers = new List<Modifier> { Modifier.Add(StatId.CooldownReduction, 0.2f) } });
            Check(Math.Abs(u.ActionStat(def, ActionStat.Cooldown) - full * 0.8f) < 1e-3f, "Cooldown Reduction: 20% makes " + full.ToString("0.0") + "s " + u.ActionStat(def, ActionStat.Cooldown).ToString("0.0") + "s");
        }
    }

    /// <summary>A Brutebeast that is the Martyr at the middle, a squad unit 10m and one 35m off, and (unless 'ally' is false) another enemy beside it.</summary>
    static BattleSimulation MartyrBattle(ActionDefinition purpose, bool ally = true)
    {
        var units = new List<Unit> { U(enemies.Brutebeast, "b", Team.Enemy, 0, 0), Dummy("near", Team.Player, 10, 0, 5000f), Dummy("far", Team.Player, 35, 0, 5000f) };
        if (ally) units.Add(Dummy("ally", Team.Enemy, 0, 5, 5000f));
        var sim = DSim(units.ToArray());
        MartyrRules.Start(sim, enemies.Brutebeast, purpose, 15f, 5f, 2f);
        return sim;
    }
}
