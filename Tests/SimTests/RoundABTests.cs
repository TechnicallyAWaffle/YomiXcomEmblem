using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundABTests()
    {
        Console.WriteLine("\nRound AB: Assassin saves strain on the approach, Dash keeps a queued shot");

        // --- The Assassin walks in: no Dash until one dash puts its prey in reach, and it arrives with strain to spare.
        {
            int dashesFar = 0, dashes = 0, runs = 0; float worstStrainAtStrike = 0f; int strikes = 0;
            for (int seed = 0; seed < 6; seed++)
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Assassin, "a", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 22, 2000f) });
                var sim = new BattleSimulation(st, 40 + seed);
                var a = sim.GetUnit("a"); var p = sim.GetUnit("p");
                var strike = a.Actions.First(x => x.Id == "assassin_strike");
                float reach = a.ActionStat(strike, ActionStat.Range), dashReach = sim.DashReach(a);
                sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
                {
                    if (ctx.Subject.Id != "a") return;
                    if (ctx.Action.BehaviorId == "dash") { dashes++; if (Flat(a.Position, p.Position) > dashReach + reach + 0.3f) dashesFar++; }
                    if (ctx.Action.Id == "assassin_strike" && strikes++ >= 0) worstStrainAtStrike = Mathf.Max(worstStrainAtStrike, a.Strain / a.MaxStrain);
                });
                Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 40);
                runs++;
            }
            Check(dashesFar == 0 && strikes > 0 && worstStrainAtStrike <= 0.36f,
                "Assassin: " + dashes + " dashes over " + runs + " approaches from 22m, none from beyond one dash of reach; " + strikes + " strikes, strain at most " + (worstStrainAtStrike * 100f).ToString("0") + "% when striking");
        }

        // --- A ranged shot queued at an out-of-range target survives a Dash, and fires once the dash puts it in range.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var shot = A(s, "rifle_shot");
            float range = s.ActionStat(shot, ActionStat.Range);
            var st = new BattleState(); st.Units.AddRange(new[] { s, Dummy("e", Team.Enemy, 0, range + 2f, 2000f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u =>
            {
                n++;
                if (n == 1) return UnitCommand.UseActionWhenInRange(u.Id, shot, "e");
                if (n == 2) return UnitCommand.UseActionAt(u.Id, A(u, "dash"), new Vector3(0, 0, 10));
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 12);
            var dashAt = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "s" && ((ActionStartedInfo)x.Payload).ActionId == "dash").Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            var shotAt = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "s" && ((ActionStartedInfo)x.Payload).ActionId == "rifle_shot").Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            bool cleared = Ev(sim, EventType.QueuedActionChanged).Any(x => x.ActorId == "s" && x.SimTime >= dashAt && x.SimTime < shotAt - 1e-4f && ((QueuedActionInfo)x.Payload).ActionId == null);
            Check(dashAt >= 0f && shotAt > dashAt && !cleared, "Queued shot: dashed at " + dashAt.ToString("0.00") + "s, the queued Rifle Shot still fired at " + shotAt.ToString("0.00") + "s");
        }
    }
}
