using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundANTests()
    {
        Console.WriteLine("\nRound AN: melee windups step in; follow-ups survive moving and dashing");

        // --- A melee windup carries its user to 0.5m from the target; a rooted one, or a ranged shot, stays put.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.75f, 5000f));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            RunTo(sim, 0.6f, Script(UnitCommand.UseAction("f", A(f, "slash"), "e")));
            float gap = FlatD(f.Position, e.Position) - f.BodyRadius - e.BodyRadius;
            var steps = EvAF(sim, EventType.Dash).Where(x => x.ActorId == "f").Select(x => (DashInfo)x.Payload).ToList();
            bool hit = EvAF(sim, EventType.Damage).Any(x => x.ActorId == "f" && x.TargetId == "e");
            Check(steps.Count >= 1 && steps.All(s => s.Step && !s.Forced) && Mathf.Abs(gap - sim.Rules.MeleeApproachGap) < 0.08f && hit,
                "Slash from 1.75m: the Fighter steps in during the windup and strikes from " + gap.ToString("0.00") + "m off");

            var sim2 = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.75f, 5000f));
            var f2 = sim2.GetUnit("f");
            sim2.ApplyStatus(f2, new StatusEffect { Id = "rooted_test", SourceId = "e", ExpiresAt = 99f, Flags = StatusFlags.Rooted }, f2);
            RunTo(sim2, 0.6f, Script(UnitCommand.UseAction("f", A(f2, "slash"), "e")));
            Check(!EvAF(sim2, EventType.Dash).Any(x => x.ActorId == "f") && FlatD(f2.Position, Vector3.zero) < 0.01f, "Rooted: it winds up where it stands");

            var sim3 = DSim(U(squad.Sharpshooter, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8f, 5000f));
            var s3 = sim3.GetUnit("s");
            RunTo(sim3, 1.5f, Script(UnitCommand.UseAction("s", A(s3, s3.BasicAttackId), "e")));
            Check(!EvAF(sim3, EventType.Dash).Any(x => x.ActorId == "s"), "A ranged shot: no step");
        }

        // --- The target backs off mid-windup: the step follows it.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.75f));
            var t = sim.GetUnit("t"); var e = sim.GetUnit("e");
            var strike = t.Actions.First(a => a.Id == t.BasicAttackId);
            int n = 0;
            RunAll(sim, u => u.Id == "t" ? (n++ == 0 ? UnitCommand.UseAction("t", strike, "e") : UnitCommand.Wait("t", 0.3f)) : UnitCommand.MoveTo("e", new Vector3(0, 0, 2.4f)), 6);
            var steps = EvAF(sim, EventType.Dash).Where(x => x.ActorId == "t" && ((DashInfo)x.Payload).Step).ToList();
            Check(steps.Count >= 2, "A target that walks off mid-windup is followed (" + steps.Count + " steps)");
        }

        // --- Follow-ups: a walk or a Dash between uses doesn't lose the chain; a wait past its window does.
        {
            Func<string, bool[]> run = between =>
            {
                var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 5000f));
                var f = sim.GetUnit("f");
                var slices = A(f, "rapid_slices");
                var chain = (ChainAttackBehavior)ActionBehaviors.Get(slices.BehaviorId);
                var dash = f.DashAction();
                int n = 0; bool[] seen = null; int last = between == "dash" ? 4 : 3;
                RunTo(sim, 5f, u =>
                {
                    if (u.Id != "f") return UnitCommand.Wait(u.Id, 0.5f);
                    n++;
                    if (n == last && seen == null) seen = new[] { chain.InChain(u, slices, "e"), u.LastActionId == "rapid_slices" };   // the first moment it is free again
                    if (n == 1) return UnitCommand.UseAction("f", slices, "e");
                    if (n == 2) return between == "walk" ? UnitCommand.MoveTo("f", new Vector3(6, 0, -6)) : between == "dash" ? UnitCommand.UseActionAt("f", dash, new Vector3(2.5f, 0, 0)) : UnitCommand.Wait("f", 2.5f);
                    if (n == 3 && between == "dash") return UnitCommand.MoveTo("f", new Vector3(5, 0, -4));
                    return UnitCommand.Wait("f", 0.5f);
                });
                return seen ?? new[] { false, false };
            };
            var walk = run("walk"); var dashed = run("dash"); var waited = run("wait");
            Check(walk[0] && walk[1], "Rapid Slices, then a 2s walk: the follow-up is still open");
            Check(dashed[0] && dashed[1], "Rapid Slices, then a Dash and a walk: the follow-up is still open");
            Check(!waited[0] && !waited[1], "Rapid Slices, then a 2.5s wait: the follow-up is gone");
        }
    }
}
