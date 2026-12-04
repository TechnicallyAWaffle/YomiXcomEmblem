using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBBTests()
    {
        Console.WriteLine("\nRound BB: linked abilities (no window, any target, broken only by another ability)");

        // --- Fate Encumbers Its Prey needs the link: refused fresh.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var sim = DSim(s, Dummy("t", Team.Enemy, 0, 10f, 5000f));
            s = sim.GetUnit("s");
            string why;
            Check(!sim.CanUse(s, A(s, "fate_encumbers_its_prey"), sim.GetUnit("t"), out why) && why.Contains("linking"), "RequiresLink: Fate Encumbers Its Prey refused without Destiny before it (" + why + ")");
        }

        // --- Sever: a run on two targets, through a walk and a dash, keeps growing; another ability resets it.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e1", Team.Enemy, 0, 1.4f, 50000f), Dummy("e2", Team.Enemy, 1.4f, 0, 50000f));
            var d = sim.GetUnit("d"); var sev = A(d, "recursive_severance");
            var other = d.Actions.First(a => a.Targeting == TargetType.Enemy && a.Damage > 0f && a.Id != "recursive_severance" && !a.RequiresLink && a.Cooldown <= 0f && !a.IsRanged);
            var dash = d.Actions.First(a => a.BehaviorId == "dash");
            var plan = new Queue<UnitCommand>(new[]
            {
                UnitCommand.UseActionWhenInRange("d", sev, "e1"),
                UnitCommand.MoveTo("d", new Vector3(-0.6f, 0, 0.2f)),
                UnitCommand.UseActionAt("d", dash, new Vector3(-0.8f, 0, 0.6f)),
                UnitCommand.UseActionWhenInRange("d", sev, "e2"),
                UnitCommand.Wait("d", 1.5f),
                UnitCommand.UseActionWhenInRange("d", sev, "e1"),
                UnitCommand.UseActionWhenInRange("d", other, "e1"),
                UnitCommand.UseActionWhenInRange("d", sev, "e2"),
            });
            RunTo(sim, 12f, u => u.Id == "d" && plan.Count > 0 ? plan.Dequeue() : UnitCommand.Wait(u.Id, 0.3f));
            var hits = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "d" && ((DamageInfo)x.Payload).ActionId == "recursive_severance")
                .Select(x => { var i = (DamageInfo)x.Payload; return i.Amount + i.BlockedAmount; }).ToList();
            bool ok = hits.Count == 4 && Mathf.Abs(hits[1] / hits[0] - 1.25f) < 0.02f && Mathf.Abs(hits[2] / hits[0] - 1.5f) < 0.02f && Mathf.Abs(hits[3] / hits[0] - 1f) < 0.02f;
            Check(ok, "Sever: x1, then x1.25 on another target after a walk and a dash, x1.5 after a wait, x1 again after another ability [" + string.Join(", ", hits.Select(h => h.ToString("0.0"))) + "]");
            Check(sim.LinkedOpenFor(d, sev), "Sever: its own link stays open with no time limit");
        }

        // --- An interrupted ability opens nothing.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 50000f));
            var d = sim.GetUnit("d"); var sev = A(d, "recursive_severance");
            RunTo(sim, 0.1f, ThenIdle(UnitCommand.UseAction("d", sev, "e")));
            sim.InterruptUnit(d, "test");
            RunTo(sim, 1f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!sim.LinkedOpenFor(d, sev) && !d.HasStatus(StatusIds.Linked), "Interrupted: no link opens");
        }
    }
}
