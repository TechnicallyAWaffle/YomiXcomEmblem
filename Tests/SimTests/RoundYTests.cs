using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundYTests()
    {
        Console.WriteLine("\nRound Y: AI-played Wraith summons, Win Battle with reinforcements pending");

        // --- Recollections of Self's Wraiths decide for themselves: the nearest enemy, Rend.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
            var near = Dummy("near", Team.Enemy, 0, 7); var far = Dummy("far", Team.Enemy, 0, 25);
            var st = new BattleState(); st.Units.AddRange(new[] { p, near, far });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var asked = new HashSet<string>();
            int n = 0;
            for (int i = 0; i < 80 && sim.Now < 10f; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) break;
                foreach (var d in seg.Decisions)
                {
                    asked.Add(d.UnitId);
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(d.UnitId, 0); continue; }
                    var u = sim.GetUnit(d.UnitId);
                    sim.SubmitCommand(u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "recollections_of_self"), u.Id) : UnitCommand.Wait(u.Id, 0.5f));
                }
            }
            var wraiths = sim.State.Units.Where(u => u.DisplayName == enemies.Wraith.DisplayName).ToList();
            bool aiPlayed = wraiths.Count == 2 && wraiths.All(w => w.AIControlled && w.Team == Team.Player && !asked.Contains(w.Id));
            float onNear = Ev(sim, EventType.Damage).Where(x => x.TargetId == "near" && wraiths.Any(w => w.Id == x.ActorId)).Sum(x => ((DamageInfo)x.Payload).Amount);
            float onFar = Ev(sim, EventType.Damage).Where(x => x.TargetId == "far").Sum(x => ((DamageInfo)x.Payload).Amount);
            Check(aiPlayed && onNear > 0f && onFar == 0f, "Wraith summons: AI-played (never asked for orders), " + onNear.ToString("0") + " Rend damage on the nearest enemy, none on the far one");
        }

        // --- Win Battle (DevKillTeam) wins even with reinforcements still to drop in.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 30f);
            sim.RunUntilDecision(5f);
            sim.DevKillTeam(Team.Enemy);
            Check(sim.Outcome == BattleOutcome.PlayerVictory && sim.Reinforcements.Pending.Count == 0, "Win Battle: won at once, the pending reinforcement called off");
        }
    }
}
