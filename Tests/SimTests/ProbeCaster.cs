using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>One Caster battle: every order the first Caster starts (moves with their length, abilities, waits), with
    /// its strain and the nearest squad member's distance at that moment.</summary>
    static void ProbeCaster()
    {
        var type = Environment.GetEnvironmentVariable("RTYPE") == "monarch" ? enemies.Monarch : enemies.Caster;
        var st = new BattleState();
        st.Units.Add(U(type, "E_a", Team.Enemy, -3f, 22f));
        st.Units.Add(U(squad.Melee, "P_f", Team.Player, -3f, -20f));
        st.Units.Add(U(squad.Tank, "P_t", Team.Player, 3f, -20f));
        st.Units.Add(U(squad.Sharpshooter, "P_s", Team.Player, 0f, -23f));
        foreach (var u in st.Units) if (u.Team == Team.Player) { u.MaxHealth = u.Health = 4000f; }
        var sim = new BattleSimulation(st, 101);
        var brain = new BasicEnemyAI();
        int shown = 0;
        int seen = 0;
        for (int i = 0; i < 4000 && sim.Now < 25f && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(0.25f);
            var evs = sim.Timeline.Events;
            for (; seen < evs.Count; seen++)
            {
                var e = evs[seen];
                if (e.ActorId != "E_a" || shown > 60) continue;
                var c = sim.GetUnit("E_a");
                float near = sim.EnemiesOf(c).Select(x => Flat0(x.Position - c.Position).magnitude).DefaultIfEmpty(99f).Min();
                string what = null;
                if (e.Type == EventType.MoveStarted) { var m = (MoveInfo)e.Payload; what = "MOVE to " + Flat0(m.Path.Last() - c.Position).magnitude.ToString("0.0") + "m"; }
                else if (e.Type == EventType.ActionStarted) what = "ACT " + ((ActionStartedInfo)e.Payload).ActionId;
                else if (e.Type == EventType.StatusApplied && (string)e.Payload == "focus") what = "FOCUS";
                if (what == null) continue;
                Console.WriteLine(string.Format("CASTER t={0,5:0.00} {1,-28} strain {2,3:0} nearest {3,4:0.0}m", e.SimTime, what, c.Strain, near));
                shown++;
            }
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                var unit = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(unit.Id, 0); continue; }
                sim.SubmitCommand(brain.Decide(sim, unit) ?? UnitCommand.Wait(unit.Id, 0.5f));
            }
        }
    }
}
