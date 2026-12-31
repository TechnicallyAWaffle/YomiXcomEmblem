using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundLTests()
    {
        Console.WriteLine("\nRound L: melee orders on airborne targets");

        // --- A slash ordered at a lifted enemy: the Fighter waits half its reach from where it will land, and strikes once it is down.
        {
            Vector3 waitedAt = Vector3.zero; float orderedAt = -1f;
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState();
                st.Units.AddRange(new[] { U(squad.Paradigm, "p", Team.Player, -3, 0), U(squad.Melee, "f", Team.Player, 0, -8), Dummy("e", Team.Enemy, 0, 4, 500f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                bool lifted = false, ordered = false;
                Run(s, u =>
                {
                    if (u.Id == "p") return !lifted ? UnitCommand.UseAction(u.Id, A(u, "amblivate"), "e") : UnitCommand.Wait(u.Id, 5f);
                    var e = s.GetUnit("e");
                    if (!lifted && e.IsHeldAloft) lifted = true;
                    if (lifted && !ordered) { ordered = true; orderedAt = s.Now; return UnitCommand.UseActionWhenInRange(u.Id, A(u, "slash"), "e"); }
                    return UnitCommand.Wait(u.Id, 0.1f);
                }, 300);
                return s;
            }, s => Ev(s, EventType.ActionStarted).Any(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "slash"));
            var lift = Ev(sim, EventType.Lift).FirstOrDefault(x => x.TargetId == "e");
            var land = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fall");
            var slash = Ev(sim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "slash");
            var walks = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "f" && x.SimTime < (land.Type == EventType.Damage ? land.SimTime : 999f)).ToList();
            if (walks.Count > 0) { var path = ((MoveInfo)walks.Last().Payload).Path; waitedAt = path[path.Count - 1]; }
            Vector3 landing = lift.Type == EventType.Lift ? ((LiftInfo)lift.Payload).From : Vector3.zero;
            float reach = squad.Melee.BasicAttack.Range;
            float want = Mathf.Max(reach * 0.5f, 0.4f + 0.4f + BattleSimulation.StandingGap);   // half its reach, but never inside the target's body
            var hitE = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "slash");
            bool missed = Ev(sim, EventType.Miss).Any(x => x.ActorId == "f") || Ev(sim, EventType.Dodge).Any(x => x.ActorId == "f");
            float d = Vector3.Distance(new Vector3(waitedAt.x, 0f, waitedAt.z), new Vector3(landing.x, 0f, landing.z));
            Check(lift.Type == EventType.Lift && land.Type == EventType.Damage && slash.Type == EventType.ActionStarted && orderedAt >= 0f
                  && Math.Abs(d - want) < 0.2f && slash.SimTime >= lift.SimTime + 0.5f && (missed || (hitE.Type == EventType.Damage && hitE.SimTime >= land.SimTime)),
                "Chase: a slash at a lifted enemy waits " + d.ToString("0.0") + "m from its landing (half of " + reach.ToString("0.0") + "m, bodies apart) and strikes as it comes into reach, landing after it is down ("
                + (slash.Type == EventType.ActionStarted ? (slash.SimTime - land.SimTime).ToString("0.00") : "?") + "s after)");
        }
    }
}
