using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void DevTests()
    {
        Console.WriteLine("\nDev menu cheats");
        var fighter = squad.Melee;
        Func<BattleSimulation> Make = () =>
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(fighter, "p", Team.Player, 0, 0), Dummy("e1", Team.Enemy, 0, 6), Dummy("e2", Team.Enemy, 3, 6) });
            return new BattleSimulation(st, 3, enemyAI: new WaitAI());
        };

        {   // Win mid-decision: every enemy dies now, the battle is over, and the next segment says so.
            var sim = Make();
            var seg = sim.RunUntilDecision();
            sim.DevKillTeam(Team.Enemy);
            var after = sim.RunUntilDecision();
            int deaths = Ev(sim, EventType.Death).Count();
            Check(seg.End == SegmentEnd.DecisionNeeded && sim.Outcome == BattleOutcome.PlayerVictory && after.End == SegmentEnd.BattleOver && deaths == 2
                  && Ev(sim, EventType.BattleEnd).Count() == 1, "Win: both enemies die (" + deaths + " deaths), PlayerVictory, next segment is BattleOver");
        }
        {   // Lose
            var sim = Make(); sim.RunUntilDecision();
            sim.DevKillTeam(Team.Player);
            Check(sim.Outcome == BattleOutcome.PlayerDefeat, "Lose: PlayerDefeat");
        }
        {   // God mode: the dummy-free fight still runs, the squad never loses health. One-hit kills: one swing kills.
            var st = new BattleState(); st.Units.AddRange(new[] { U(fighter, "p", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.5f) });
            var sim = new BattleSimulation(st, 3);
            sim.DevInvulnerablePlayers = true;
            Run(sim, u => UnitCommand.Wait(u.Id, 1f), 40);
            var p = sim.GetUnit("p");
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "p");
            Check(p.IsAlive && Math.Abs(p.Health - p.MaxHealth) < 1e-3f && hits > 0, "God mode: hit " + hits + " times, still at full health");

            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(fighter, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5000f) });
            var sim2 = new BattleSimulation(st2, 3, enemyAI: new WaitAI());
            sim2.DevOneHitKills = true;
            var basic = fighter.BasicAttack;
            Run(sim2, u => UnitCommand.UseAction(u.Id, A(u, basic.Id), "e"), 20);
            Check(sim2.Outcome == BattleOutcome.PlayerVictory, "One-hit kills: a 5000-health dummy dies to the basic attack");
        }
        {   // Heal: full health, no strain, cooldowns ready, with Heal and StrainChanged events for the HUD.
            var sim = Make(); sim.RunUntilDecision();
            var p = sim.GetUnit("p"); p.Health = 10f; p.Strain = 40f; p.CooldownReadyAt["x"] = 99f;
            sim.DevRestoreTeam(Team.Player);
            Check(p.Health == p.MaxHealth && p.Strain == 0f && p.CooldownReadyAt.Count == 0
                  && Ev(sim, EventType.Heal).Any(x => x.TargetId == "p") && Ev(sim, EventType.StrainChanged).Any(x => x.ActorId == "p"), "Heal squad: full health, no strain, cooldowns ready, events emitted");
            sim.DevWeakenTeam(Team.Enemy);
            Check(sim.EnemiesOf(p).All(e => e.Health == 1f) && sim.Outcome == BattleOutcome.InProgress, "Enemies to 1 health, battle goes on");
        }
    }
}
