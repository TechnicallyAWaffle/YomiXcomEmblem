using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void ProbeSniper()
    {
        var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Sniper, "s", Team.Enemy, 0, 0), U(brawler, "b", Team.Player, 0, 7) });
        var sim = new BattleSimulation(st, 62);
        int n = 0;
        Run(sim, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 2)) : UnitCommand.Wait(u.Id, 0.5f), 12);
        foreach (var e in sim.Timeline.Events.Where(x => x.ActorId == "s" || x.ActorId == "b"))
        {
            if (e.Type != EventType.ActionStarted && e.Type != EventType.MoveStarted && e.Type != EventType.Dash && e.Type != EventType.Death && e.Type != EventType.Stun) continue;
            string what = e.Type == EventType.ActionStarted ? ((ActionStartedInfo)e.Payload).ActionId : e.Type == EventType.MoveStarted ? "move to " + ((MoveInfo)e.Payload).Path.Last() : e.Type.ToString();
            Console.WriteLine("SNIPER t=" + e.SimTime.ToString("0.00") + " " + e.ActorId + " " + what);
        }
        Console.WriteLine("SNIPER end s " + sim.GetUnit("s").Position + " b " + sim.GetUnit("b").Position + " b alive " + sim.GetUnit("b").IsAlive + " t " + sim.Now.ToString("0.0"));
    }
}
