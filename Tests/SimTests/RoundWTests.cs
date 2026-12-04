using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundWTests()
    {
        Console.WriteLine("\nRound W: Split Apart The Sky centred on its target, Fractures Of Stress once per battle");

        // --- The smite's circle is on the target (8m away), not around the Exemplar that blinked off.
        {
            var x = U(enemies.Exemplar, "x", Team.Player, 0, 0);
            var t = Dummy("t", Team.Enemy, 0, 8f); t.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { x, t });
            var sim = new BattleSimulation(st, 9, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "split_apart_the_sky"), "t") : UnitCommand.Wait(u.Id, 0.5f), 6);
            var start = Ev(sim, EventType.ActionStarted).First(e => e.ActorId == "x" && ((ActionStartedInfo)e.Payload).ActionId == "split_apart_the_sky");
            var aimed = ((ActionStartedInfo)start.Payload).TargetPos;
            var blink = Ev(sim, EventType.Dash).First(e => e.ActorId == "x" && ((DashInfo)e.Payload).Teleport);
            float gap = Flat(((DashInfo)blink.Payload).To, t.Position);
            float dealt = DamageTo(sim, "t", "split_apart_the_sky");
            Check(Flat(aimed, new Vector3(0, 0, 8f)) < 0.05f && gap >= 4f - 0.05f && dealt > 0f,
                "Smite: aimed at the target (" + aimed.ToString("F1") + "), the Exemplar blinked to " + gap.ToString("0.0") + "m from it, and the target took " + dealt.ToString("0") + "");
        }

        // --- Fractures Of Stress fires once a battle, however often the unit drops back under 30%.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 0f;
            f.Traits.Add(new UnitTrait { Id = EtchingTraits.FracturesOfStress });
            f.Health = f.MaxHealth * 0.33f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, U(enemies.Wraith, "w", Team.Enemy, 0, 1.6f), U(enemies.Wraith, "w2", Team.Enemy, 1.6f, 0) });
            var sim = new BattleSimulation(st, 3) { HoldVictory = true, PlayerHealthFloor = 0.05f };
            float healed = 0f;
            Run(sim, u => { if (sim.Now > 4f && sim.Now < 4.6f && u.Health < u.MaxHealth * 0.5f) { u.Health = u.MaxHealth * 0.5f; healed++; } return UnitCommand.Wait(u.Id, 0.5f); }, 60);   // back over 30%, to fall under again
            int times = Ev(sim, EventType.StatusApplied).Count(x => (x.TargetId ?? x.ActorId) == "f" && (string)x.Payload == EtchingTraits.FracturedStatus);
            bool fellAgain = Ev(sim, EventType.Damage).Any(x => x.TargetId == "f" && x.SimTime > 4.6f && ((DamageInfo)x.Payload).RemainingHealth < f.MaxHealth * 0.3f);
            Check(times == 1 && fellAgain, "Fractures Of Stress: triggered " + times + " time(s) in " + sim.Now.ToString("0") + "s, though it fell under 30% again");
        }
    }
}
