using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Run 'sim' (everyone but "p" idling) until "p" is asked for orders; that request, or null by 'until'.</summary>
    static DecisionRequest RunToAsk(BattleSimulation sim, string id, float until)
    {
        sim.EnemyAI = new ScriptAI { F = u => UnitCommand.Idle(u.Id, 0.1f) };
        for (int i = 0; i < 20000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(Mathf.Min(0.05f, until - sim.Now + 0.001f));
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions) if (d.UnitId == id) return d;
            foreach (var d in seg.Decisions) sim.SubmitCommand(UnitCommand.Idle(d.UnitId, 0.1f));
        }
        return null;
    }

    /// <summary>
    /// "p" has 'plan' queued; squadmate "b" idles in 0.1s steps. On b's first turn at or after 'stopAt', stop p's plan
    /// (PlanSystem.Stop). Runs until p is asked for orders again: when it was asked, whether CanStop said yes, and the battle.
    /// </summary>
    static BattleSimulation StopPlanAt(float stopAt, IEnumerable<UnitCommand> plan, ActionDefinition strike, out float askedAt, out bool couldStop, out bool stopped)
    {
        var sim = DSim(Grown("p", 0, 0, new UnitGrowth(), strike), Grown("b", 3f, 0, new UnitGrowth(), TestStrike()), Dummy("e", Team.Enemy, 0, 5f, 5000f));
        sim.EnemyAI = new ScriptAI { F = u => UnitCommand.Idle(u.Id, 0.1f) };
        foreach (var c in plan) sim.SubmitCommand(c);
        askedAt = -1f; couldStop = false; stopped = false; bool tried = false;
        for (int i = 0; i < 20000 && sim.Now < 6f && askedAt < 0f; i++)
        {
            var seg = sim.RunUntilDecision(0.05f);
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                if (d.UnitId == "p") { askedAt = sim.Now; break; }
                if (d.UnitId == "b" && !tried && sim.Now >= stopAt)
                {
                    tried = true;
                    string why;
                    couldStop = sim.Plans.CanStop("p", out why);
                    stopped = sim.Plans.Stop("p");
                }
                sim.SubmitCommand(UnitCommand.Idle(d.UnitId, 0.1f));
            }
        }
        return sim;
    }

    static void RoundPlanTests()
    {
        Console.WriteLine("\nRound Plan: plans queued in Planning Mode (the re-check as each order comes up, the ghost's preview, stopping a plan)");

        // --- A plan of two abilities gets no HASTE of its own: each winds up in its usual time.
        {
            var strike = TestStrike(0.6f); strike.Recovery = 0f;
            var sim = DSim(Grown("p", 0, 0, new UnitGrowth(), strike), Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            for (int i = 0; i < 2; i++) sim.SubmitCommand(UnitCommand.UseAction("p", strike, "e"));
            RunToAsk(sim, "p", 3f);
            var ws = Enumerable.Range(0, 2).Select(i => WindupOfStart(sim, "p", strike.Id, i)).ToList();
            Check(ws.All(w => Mathf.Abs(w - 0.6f) < 0.02f), "A plan of 2: no plan HASTE, windups " + string.Join(", ", ws.Select(w => w.ToString("0.00"))));
        }

        // --- An order that can't be carried out as it comes up (on cooldown by then): the rest of the plan is dropped and the
        //     unit is asked for orders at once, the order named.
        {
            var strike = TestStrike(0.6f); strike.Recovery = 0f; strike.Cooldown = 5f;
            var sim = DSim(Grown("p", 0, 0, new UnitGrowth(), strike), Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            for (int i = 0; i < 3; i++) sim.SubmitCommand(UnitCommand.UseAction("p", strike, "e"));
            var asked = RunToAsk(sim, "p", 3f);
            int started = Starts(sim, "p").Count();
            Check(asked != null && asked.Reason != null && asked.Failed != null && asked.Failed.Action == strike && sim.Plans.Count("p") == 0 && started == 1
                  && Mathf.Abs(sim.Now - 0.6f) < 0.05f,
                  "A plan's second strike, on cooldown when it comes up: dropped with the third, asked at once (" + sim.Now.ToString("0.00") + "s, '" + (asked != null ? asked.Reason : "-") + "')");
        }

        // --- The ghost's preview: the plan played out in a fork. It ends where the plan leaves the unit, and the battle itself
        //     is untouched.
        {
            var strike = TestStrike(0.6f); strike.Recovery = 0f;
            var sim = DSim(Grown("p", 0, 0, new UnitGrowth(), strike), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var first = RunToAsk(sim, "p", 1f);
            float now = sim.Now; int events = sim.Timeline.Events.Count; var at = sim.GetUnit("p").Position;
            var plan = new List<UnitCommand> { UnitCommand.MoveTo("p", new Vector3(0, 0, 3.8f)), UnitCommand.UseAction("p", strike, "e") };
            var preview = sim.PredictPlan(plan, new List<DecisionRequest> { first });
            bool struck = preview != null && preview.Branch.Timeline.Events.Skip(preview.FirstEvent).Any(e => e.Type == EventType.ActionStarted && e.ActorId == "p");
            Check(preview != null && preview.Finished && preview.Failed == null && preview.Ghost != null && preview.Ghost.Position.z > 3f && struck && preview.EndsAt > now,
                  "Ghost: the plan plays out in a fork, ends at z=" + (preview != null && preview.Ghost != null ? preview.Ghost.Position.z.ToString("0.0") : "-") + " and strikes");
            Check(sim.Now == now && sim.Timeline.Events.Count == events && sim.GetUnit("p").Position == at && sim.Plans.Count("p") == 0,
                  "Ghost: the battle itself is untouched by the preview");

            strike.Cooldown = 5f;
            var failing = sim.PredictPlan(new List<UnitCommand> { UnitCommand.UseAction("p", strike, "e"), UnitCommand.UseAction("p", strike, "e") }, new List<DecisionRequest> { first });
            Check(failing != null && failing.Failed != null && failing.FailedReason != null, "Ghost: a plan's order that would fail is reported ('" + (failing != null ? failing.FailedReason : "-") + "')");
        }

        // --- The order trail (PlanTrail): the ghost's route, and where its abilities are used. A walk to z 3.8, a strike there,
        //     a walk back to z 1: the route goes out and back, the strike at the far end.
        {
            var strike = TestStrike(0.6f); strike.Recovery = 0f;
            var sim = DSim(Grown("p", 0, 0, new UnitGrowth(), strike), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var first = RunToAsk(sim, "p", 1f);
            var plan = new List<UnitCommand> { UnitCommand.MoveTo("p", new Vector3(0, 0, 3.8f)), UnitCommand.UseAction("p", strike, "e"), UnitCommand.MoveTo("p", new Vector3(0, 0, 1f)) };
            var trail = TacticsGame.Presentation.PlanTrail.From(sim.PredictPlan(plan, new List<DecisionRequest> { first }), sim.GetUnit("p"));
            float far = trail.Route.Max(p => p.z), end = trail.Route.Last().z;
            Check(trail.AbilitiesAt.Count == 1 && Mathf.Abs(trail.AbilitiesAt[0].z - 3.8f) < 0.2f && Mathf.Abs(far - 3.8f) < 0.2f && Mathf.Abs(end - 1f) < 0.2f
                  && Mathf.Abs(trail.Route[0].z - sim.GetUnit("p").Position.z) < 0.01f,
                  "Trail: out to z=" + far.ToString("0.0") + ", strike at z=" + (trail.AbilitiesAt.Count > 0 ? trail.AbilitiesAt[0].z.ToString("0.0") : "-") + ", back to z=" + end.ToString("0.0"));
        }

        // --- Stopping a plan from another squad unit's turn (Tab): mid-strike, the strike plays out and the rest is dropped.
        {
            var strike = TestStrike(0.6f, 10f); strike.Recovery = 0f;
            float askedAt; bool could, stopped;
            var sim = StopPlanAt(0.25f, Enumerable.Range(0, 3).Select(i => UnitCommand.UseAction("p", strike, "e")), strike, out askedAt, out could, out stopped);
            Check(could && stopped && Starts(sim, "p").Count() == 1 && Mathf.Abs(askedAt - 0.6f) < 0.06f && sim.Plans.Count("p") == 0
                  && sim.Journal.Any(c => c.Kind == BattleCallKind.StopPlan),
                  "Stop mid-strike: the strike plays out, the 2 queued after it go, asked at " + askedAt.ToString("0.00") + "s (journaled)");
        }

        // --- Stopping a plan on its walk: the walk ends where it is, at once, and its strike never starts.
        {
            var strike = TestStrike(0.6f); strike.Recovery = 0f;
            float askedAt; bool could, stopped;
            var plan = new[] { UnitCommand.MoveTo("p", new Vector3(0, 0, 3.8f)), UnitCommand.UseAction("p", strike, "e") };
            var sim = StopPlanAt(0.25f, plan, strike, out askedAt, out could, out stopped);
            var p = sim.GetUnit("p");
            Check(could && stopped && Starts(sim, "p").Count() == 0 && askedAt >= 0f && askedAt < 0.4f && p.Position.z < 2f,
                  "Stop on the walk: cut short at z=" + p.Position.z.ToString("0.0") + ", asked at " + askedAt.ToString("0.00") + "s, no strike");
        }

        // --- Mid-action with nothing queued: nothing to stop (it is only looked at).
        {
            var strike = TestStrike(0.6f, 10f); strike.Recovery = 0f;
            float askedAt; bool could, stopped;
            var sim = StopPlanAt(0.25f, new[] { UnitCommand.UseAction("p", strike, "e") }, strike, out askedAt, out could, out stopped);
            Check(!could && !stopped && Starts(sim, "p").Count() == 1, "Mid-action, nothing queued: can't be stopped");
        }
    }
}
