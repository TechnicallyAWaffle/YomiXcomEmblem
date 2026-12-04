using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static BattleSimulation Plain(params Unit[] units)
    {
        var st = new BattleState(); st.Units.AddRange(units);
        return new BattleSimulation(st, 11, enemyAI: new ScriptAI());
    }

    static void RoundAHTests()
    {
        Console.WriteLine("\nRound AH: every enemy down before the reinforcements arrive wins at once");

        // --- The field cleared with a drop still to come: won now, and it never arrives.
        {
            var sim = Plain(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10));
            sim.Reinforcements.ScheduleDrop(gunner, Team.Enemy, 30f);
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 40f);
            sim.DevKillUnit(sim.GetUnit("e"));
            sim.RunUntilDecision(0.2f);
            Check(sim.Outcome == BattleOutcome.PlayerVictory && sim.Now < 1f && !EvAF(sim, EventType.UnitSpawned).Any(), "Reinforcements pending: the last enemy's death wins at once (t=" + sim.Now.ToString("0.00") + "), nothing drops in");
        }

        // --- A reinforcement already on the field (or on its way down) still has to be beaten.
        {
            var sim = Plain(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10));
            sim.Reinforcements.ScheduleDrop(gunner, Team.Enemy, 0.5f);
            sim.Reinforcements.ScheduleDrop(gunner, Team.Enemy, 30f);
            RunTo(sim, 1f, u => UnitCommand.Wait(u.Id, 0.2f));
            sim.DevKillUnit(sim.GetUnit("e"));
            sim.RunUntilDecision(0.1f);
            bool held = sim.Outcome == BattleOutcome.InProgress;
            var dropped = sim.State.Units.First(u => u.Team == Team.Enemy && u.IsAlive);
            sim.DevKillUnit(dropped);
            sim.RunUntilDecision(0.1f);
            Check(held && sim.Outcome == BattleOutcome.PlayerVictory, "A reinforcement that has arrived must fall too; then the one still to come doesn't matter");
        }

        // --- No enemy fielded yet: an encounter made only of later waves doesn't end at the start.
        {
            var sim = Plain(U(squad.Melee, "f", Team.Player, 0, 0));
            sim.Reinforcements.ScheduleDrop(gunner, Team.Enemy, 1f);
            RunTo(sim, 0.5f, u => UnitCommand.Wait(u.Id, 0.2f));
            bool waits = sim.Outcome == BattleOutcome.InProgress;
            RunTo(sim, 1.5f, u => UnitCommand.Wait(u.Id, 0.2f));
            Check(waits && sim.Outcome == BattleOutcome.InProgress && sim.State.Units.Any(u => u.Team == Team.Enemy && u.IsAlive), "Only later waves: the battle waits for them instead of winning at the start");
        }

        // --- A boss still on its way isn't skipped.
        {
            var sim = Plain(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10));
            sim.Reinforcements.ScheduleDrop(enemies.Deliverance, Team.Rogue, 30f);
            sim.DevKillUnit(sim.GetUnit("e"));
            sim.RunUntilDecision(0.1f);
            Check(sim.Outcome == BattleOutcome.InProgress, "A boss due to drop in still has to be beaten");
        }
    }
}
