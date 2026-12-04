using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Where the squad Fighter (P_f) was at 'time': the end of its last move started by then (or where it began).</summary>
    static Vector3 BrawlerAt(BattleSimulation sim, float time)
    {
        Vector3 at = Vector3.zero;
        foreach (var e in sim.Timeline.Events)
        {
            if (e.SimTime > time) break;
            if (e.ActorId != "P_f") continue;
            if (e.Type == EventType.MoveEnded) at = ((MoveEndedInfo)e.Payload).Position;
            else if (e.Type == EventType.Dash) at = ((DashInfo)e.Payload).To;
        }
        return at;
    }

    static void RoundBFTests()
    {
        Console.WriteLine("\nRound BF: ranged enemy AI (engage quickly, keep distance by time, no futile running)");

        // A Caster (the real enemy AI) against one squad Fighter (BasicEnemyAI's melee play) with the given speed; or an
        // idle one ('chase' false). What the Caster did over 'seconds'.
        Func<float, bool, float, float, BattleSimulation> fight = (speed, chase, startGap, seconds) =>
        {
            var st = new BattleState();
            st.Units.Add(U(enemies.Caster, "E_c", Team.Enemy, 0f, startGap));
            var f = U(squad.Melee, "P_f", Team.Player, 0f, 0f);
            f.MoveSpeed = speed; f.MaxHealth = f.Health = 5000f;
            st.Units.Add(f);
            var sim = new BattleSimulation(st, 21);
            var brain = new BasicEnemyAI();
            for (int i = 0; i < 4000 && sim.Now < seconds && sim.Outcome == BattleOutcome.InProgress; i++)
            {
                var seg = sim.RunUntilDecision(0.25f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions)
                {
                    var unit = sim.GetUnit(d.UnitId);
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(unit.Id, 0); continue; }
                    sim.SubmitCommand(chase ? brain.Decide(sim, unit) : UnitCommand.Wait(unit.Id, 1f));
                }
            }
            return sim;
        };
        Func<BattleSimulation, int> attacks = sim => Ev(sim, EventType.ActionStarted).Count(e => e.ActorId == "E_c" && ((ActionStartedInfo)e.Payload).ActionId != "block" && ((ActionStartedInfo)e.Payload).ActionId != "dash");
        Func<BattleSimulation, float> firstAttack = sim => Ev(sim, EventType.ActionStarted).Where(e => e.ActorId == "E_c" && ((ActionStartedInfo)e.Payload).ActionId != "block" && ((ActionStartedInfo)e.Payload).ActionId != "dash").Select(e => e.SimTime).DefaultIfEmpty(99f).First();
        Func<BattleSimulation, int> struck = sim => Ev(sim, EventType.Damage).Count(e => e.TargetId == "E_c" && e.ActorId == "P_f");

        // --- Engage: from 30m out, it closes in by steps and opens fire once in reach (range 14, 6 m/s: ~2.7s of walking).
        {
            var sim = fight(8f, false, 30f, 8f);
            float first = firstAttack(sim);
            var moves = Ev(sim, EventType.MoveStarted).Where(e => e.ActorId == "E_c").Select(e => ((MoveInfo)e.Payload).Path).ToList();
            bool steps = moves.All(p => p.Count < 2 || Vector3.Distance(p.First(), p.Last()) <= 5.5f);
            Check(first < 4.5f && steps, "Engage: closes in a step (5m) at a time and attacks by " + first.ToString("0.0") + "s from 30m out");
        }

        // --- A brawler slower than it: kept at a distance (it shoots, steps away when needed); hardly ever struck.
        {
            var sim = fight(3f, true, 12f, 15f);
            int hits = struck(sim), n = attacks(sim);
            Check(hits <= 1 && n >= 8, "Slow brawler (3 m/s): kept off (" + hits + " hits taken) while it attacks " + n + " times in 15s");
        }

        // --- A brawler faster than it: no futile running; it stands and fights (plenty of attacks, little walking).
        {
            var sim = fight(8f, true, 12f, 12f);
            int n = attacks(sim);
            // Running = walks that take it further from the brawler (following one that breaks off to rest isn't running).
            float walked = 0f;
            foreach (var e in Ev(sim, EventType.MoveStarted).Where(e => e.ActorId == "E_c"))
            {
                var p = ((MoveInfo)e.Payload).Path;
                Vector3 from = BrawlerAt(sim, e.SimTime);
                if (Flat(p.Last(), from) <= Flat(p.First(), from)) continue;
                for (int i = 1; i < p.Count; i++) walked += Vector3.Distance(p[i - 1], p[i]);
            }
            Check(n >= 6 && walked < 25f, "Fast brawler (8 m/s): it fights rather than runs (" + n + " attacks, " + walked.ToString("0") + "m walked away in 12s)");
        }

        // --- The time rule itself: a brawler 10m off at 8 m/s strikes in about 1s; stunned for 3s, in about 4s.
        {
            var c = U(enemies.Caster, "c", Team.Enemy, 0f, 10f);
            var f = U(squad.Melee, "f", Team.Player, 0f, 0f); f.MoveSpeed = 8f;
            var sim = DSim(c, f);
            var ff = sim.GetUnit("f");
            foreach (var a in ff.Actions) if (a != ff.Actions.FirstOrDefault(x => x.Targeting == TargetType.Enemy && !x.IsRanged && x.Cooldown <= 0f)) ff.CooldownReadyAt[a.Id] = 999f;   // only its plain strike ready
            var ai = new ProbeAI();
            float t0 = ai.Struck(sim, sim.GetUnit("c"));
            sim.StunUnit(sim.GetUnit("f"), 3f, null);
            float t1 = ai.Struck(sim, sim.GetUnit("c"));
            Check(t0 > 0.6f && t0 < 1.3f && Mathf.Abs(t1 - t0 - 3f) < 0.1f, "Seconds until struck (only its plain strike ready): " + t0.ToString("0.00") + "s, stunned 3s: " + t1.ToString("0.00") + "s");
        }
    }

    class ProbeAI : BasicEnemyAI
    {
        public float Struck(BattleSimulation sim, Unit u) { return SecondsUntilStruck(sim, u, u.Position); }
    }
}
