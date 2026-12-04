using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;
static partial class Program
{
    static void DumpEvents(BattleSimulation sim, string id, float until)
    {
        foreach (var e in sim.Timeline.Events.Where(x => (x.ActorId == id || x.TargetId == id) && x.SimTime <= until && x.Type != EventType.UnitReady && !(x.Payload is ActionStartedInfo ai && ai.ActionId == "idle")))
        {
            string extra = "";
            if (e.Payload is ActionStartedInfo a) extra = a.ActionId + " w" + a.Windup.ToString("0.00");
            else if (e.Payload is DashInfo d) extra = d.From.ToString("0.0") + "->" + d.To.ToString("0.0") + " " + d.Duration;
            else if (e.Payload is DamageInfo dm) extra = dm.ActionId + " " + dm.Amount.ToString("0");
            else if (e.Payload is MoveInfo mv) extra = mv.Path.Last().ToString("0.0");
            else if (e.Payload is InterruptInfo ii) extra = ii.Reason;
            Console.WriteLine("    " + e.SimTime.ToString("0.000") + " " + e.Type + " " + e.ActorId + "->" + e.TargetId + " " + extra);
        }
    }
}
static partial class Program
{
    static void ProbeBK()
    {
        var st = new BattleState();
        st.Units.Add(U(enemies.Caster, "E_c", Team.Enemy, 0f, 12f));
        var f = U(squad.Melee, "P_f", Team.Player, 0f, 0f);
        f.MoveSpeed = 8f; f.MaxHealth = f.Health = 5000f;
        st.Units.Add(f);
        var sim = new BattleSimulation(st, 21);
        var brain = new BasicEnemyAI();
        int evades = 0;
        var router = new AIRouter();
        sim.EnemyAI = new FuncAI((s2, u) => router.Decide(s2, u));   // no IHazardEvader: evasion off
        if (Environment.GetEnvironmentVariable("EVADE") == "1") sim.EnemyAI = router;
        for (int i = 0; i < 4000 && sim.Now < 12f && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(0.25f);
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                var unit = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(unit.Id, 0); continue; }
                sim.SubmitCommand(brain.Decide(sim, unit));
            }
            var ec = sim.GetUnit("E_c"); var pf = sim.GetUnit("P_f");
            if (sim.Now > 4f && sim.Now < 6f) Console.WriteLine("  t " + sim.Now.ToString("0.00") + " Ec " + ec.Phase + " strain " + ec.Strain.ToString("0") + "/" + ec.MaxStrain + " focus " + ec.FocusSince.ToString("0.0") + " Pf " + pf.Phase + " at " + pf.Position.ToString("0.0") + " strain " + pf.Strain.ToString("0") + " d " + Vector3.Distance(ec.Position, pf.Position).ToString("0.0"));
            {
            }
        }
        float walked = 0f; int n = 0;
        foreach (var e in Ev(sim, EventType.MoveStarted).Where(e => e.ActorId == "E_c")) { var p = ((MoveInfo)e.Payload).Path; for (int i = 1; i < p.Count; i++) walked += Vector3.Distance(p[i - 1], p[i]); }
        n = Ev(sim, EventType.ActionStarted).Count(e => e.ActorId == "E_c" && ((ActionStartedInfo)e.Payload).ActionId != "block" && ((ActionStartedInfo)e.Payload).ActionId != "dash");
        Console.WriteLine("walked " + walked + " attacks " + n);
        if (true) return;
        foreach (var e in sim.Timeline.Events.Where(x => (x.ActorId == "E_c" && (x.Type == EventType.MoveStarted || x.Type == EventType.ActionStarted)) || (x.ActorId == "P_f" && x.Type == EventType.ActionStarted)))
        {
            string extra = e.Payload is ActionStartedInfo a ? a.ActionId + " w" + a.Windup.ToString("0.00") + " ->" + e.TargetId : e.Payload is MoveInfo mv ? mv.Path.First().ToString("0.0") + "->" + mv.Path.Last().ToString("0.0") : "";
            Console.WriteLine("    " + e.SimTime.ToString("0.000") + " " + e.Type + " " + e.ActorId + " " + extra);
        }
    }
}
