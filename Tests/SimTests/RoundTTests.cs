using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundTTests()
    {
        Console.WriteLine("\nRound T: accuracy 1, the melee approach, Trammels, Minutes Turn To Centuries");
        var para = squad.Paradigm;

        // --- Every squad and enemy ability defaults to 100% accuracy.
        {
            var all = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, enemies.Sniper, enemies.Assassin, enemies.Skirmisher, enemies.Healer, enemies.Caster, enemies.Brutebeast, enemies.Monarch, enemies.Zola, enemies.Primavaeran, enemies.Wraith }
                .SelectMany(u => u.Actions.Concat(new[] { u.BasicAttack })).Where(a => a != null).ToList();
            var off = all.Where(a => a.BaseAccuracy != 1f).Select(a => a.Id).Distinct().ToList();
            Check(off.Count == 0, "Accuracy: all " + all.Count + " abilities at 1" + (off.Count > 0 ? " (not: " + string.Join(", ", off) + ")" : ""));
        }

        // --- Melee chase: strikes only once within 25% of its range.
        Check(new BattleSimulation(new BattleState(), 1).Rules.ChaseStrikeFraction == 0.25f, "Melee chase: closes to 25% of the range before striking");

        // --- Trammels: 14 damage and a 2s root on every enemy in 4m of the point.
        {
            Check(para.Actions.Any(a => a.Id == "trammels") && para.Actions.Any(a => a.Id == "minutes_turn_to_centuries"), "Trammels and Minutes Turn To Centuries are on the Paradigm User");
            var st = new BattleState(); st.Units.AddRange(new[] { U(para, "p", Team.Player, 0, 0), Dummy("e1", Team.Enemy, 0, 10), Dummy("e2", Team.Enemy, 2.5f, 10), Dummy("far", Team.Enemy, 0, 16) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "trammels"), new Vector3(0, 0, 10)) : UnitCommand.Wait(u.Id, 0.5f), 12);
            var roots = Ev(sim, EventType.StatusApplied).Where(x => (string)x.Payload == StatusIds.Rooted).ToList();
            var gone = Ev(sim, EventType.StatusExpired).Where(x => (string)x.Payload == StatusIds.Rooted && (x.TargetId ?? x.ActorId) == "e1").Select(x => x.SimTime).FirstOrDefault();
            float lasted = gone - roots.Where(x => x.TargetId == "e1").Select(x => x.SimTime).FirstOrDefault();
            Check(DamageTo(sim, "e1", "trammels") == 14f && DamageTo(sim, "e2", "trammels") == 14f && DamageTo(sim, "far", "trammels") == 0f
                  && roots.Select(x => x.TargetId).OrderBy(x => x).SequenceEqual(new[] { "e1", "e2" }) && Math.Abs(lasted - 2f) < 0.05f,
                "Trammels: 14 damage to both enemies in the area, rooted for " + lasted.ToString("0.00") + "s; the one outside untouched");
        }

        // --- Minutes Turn To Centuries: the ally acts at half speed through the 0.9s windup, then sheds 50 strain.
        {
            var p = U(para, "p", Team.Player, 0, 0);
            var ally = U(squad.Melee, "f", Team.Player, 0, 8); ally.Strain = 70f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, ally, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            float speedDuring = -1f;
            Run(sim, u =>
            {
                if (u.Id == "p" && n++ == 0) return UnitCommand.UseAction(u.Id, A(u, "minutes_turn_to_centuries"), "f");
                return UnitCommand.Wait(u.Id, 0.3f);
            }, 12);
            var applied = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "f" && (string)x.Payload == StatusIds.TimeSlowed);
            var speed = Ev(sim, EventType.SpeedChanged).Where(x => x.ActorId == "f").Select(x => (SpeedInfo)x.Payload).FirstOrDefault();
            speedDuring = speed.ActionSpeed;
            var relief = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "f").Select(x => (StrainInfo)x.Payload).FirstOrDefault(x => x.Amount < -20f);
            var resolved = Ev(sim, EventType.ActionResolved).First(x => x.ActorId == "p");
            bool offAfter = !sim.GetUnit("f").HasStatus(StatusIds.TimeSlowed);
            Check(applied.Type == EventType.StatusApplied && Math.Abs(speedDuring - 0.5f * ally.ActionSpeed) < 1e-3f && Math.Abs(relief.Amount + 50f) < 0.01f && offAfter && Math.Abs(resolved.SimTime - 0.9f) < 0.01f,
                "Minutes Turn To Centuries: the ally at " + speedDuring.ToString("0.00") + "x action speed through the windup, then " + relief.Amount.ToString("0") + " strain at " + resolved.SimTime.ToString("0.00") + "s; slow gone");
        }
    }
}
