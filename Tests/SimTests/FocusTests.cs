using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void FocusTests()
    {
        Console.WriteLine("\nClear Mind (Focus has no Transcend)");
        var gunner = squad.Sharpshooter;
        // Held Space: short Focus steps add up to Clear Mind at FocusDelay.
        var q = U(gunner, "q", Team.Player, 0, 0);
        var st = new BattleState(); st.Units.AddRange(new[] { q, Dummy("e", Team.Enemy, 0, 40) });
        var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
        Run(sim, u => UnitCommand.Wait(u.Id, 0.1f), 30);
        var plain = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "q" && (string)x.Payload == StatusIds.ClearMind);
        Check(StatusIds.ClearMind == "clear_mind" && Math.Abs(plain.SimTime - sim.Rules.FocusDelay) < 0.03f, "0.1s Focus steps: Clear Mind at " + plain.SimTime.ToString("0.00") + "s (1.5)");

        // A Wait marked Transcended is an ordinary one: it lasts its own seconds.
        var p = U(gunner, "p", Team.Player, 0, 0);
        var st2 = new BattleState(); st2.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 40) });
        var sim2 = new BattleSimulation(st2, 3, enemyAI: new WaitAI());
        int n = 0; float readyAt = -1f;
        Run(sim2, u => { if (n++ == 0) return UnitCommand.Wait(u.Id, 0.25f).Transcended(true); if (readyAt < 0f) readyAt = sim2.Now; return UnitCommand.Wait(u.Id, 5f); }, 4);
        Check(Math.Abs(readyAt - 0.25f) < 0.03f, "No Transcended Focus: a Transcended wait still ends after 0.25s (" + readyAt.ToString("0.00") + ")");

        // Two Mantras of Focus (-0.75s each) no longer make Clear Mind instant: it never comes sooner than MinFocusDelay.
        var g2 = new UnitGrowth(); g2.UnitModifiers.Add(Modifier.Add(StatId.FocusDelay, -0.75f)); g2.UnitModifiers.Add(Modifier.Add(StatId.FocusDelay, -0.75f));
        var m2 = Unit.FromDefinition(gunner, "m", Team.Player, Vector3.zero, null, g2);
        var st3 = new BattleState(); st3.Units.AddRange(new[] { m2, Dummy("e", Team.Enemy, 0, 40) });
        var sim3 = new BattleSimulation(st3, 3, enemyAI: new WaitAI());
        Run(sim3, u => UnitCommand.Wait(u.Id, 0.1f), 12);
        var cm2 = Ev(sim3, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "m" && (string)x.Payload == StatusIds.ClearMind);
        Check(cm2.Payload != null && cm2.SimTime > 0.05f, "Two flat -0.75s FocusDelay modifiers: Clear Mind at " + cm2.SimTime.ToString("0.00") + "s (the floor), not the moment Focus starts");
    }
}
