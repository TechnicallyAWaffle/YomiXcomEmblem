using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    static void LineTests()
    {
        Console.WriteLine("\nLine elevation tests");

        // Caster on the ground; 'low' on the ground at 6m; 'ledge' on a 1.2m ledge at 10m; 'tower' on a 2.4m tower at 12m (all on +Z).
        var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
        var low = U(gunner, "low", Team.Enemy, 0, 6);
        var ledge = U(gunner, "ledge", Team.Enemy, 0.3f, 10);
        var tower = U(gunner, "tower", Team.Enemy, -0.3f, 13);
        var st = new BattleState(); st.Units.AddRange(new[] { p, low, ledge, tower });
        st.Terrain.Blocks.Add(Block(-3, 8, 3, 11.5f, 1.2f));
        st.Terrain.Blocks.Add(Block(-3, 11.5f, 3, 15, 2.4f));
        var sim = new BattleSimulation(st, 81, enemyAI: new WaitAI());
        foreach (var u in sim.State.Units) u.Position = sim.Terrain.OnGround(u.Position);
        var rift = A(sim.GetUnit("p"), "rift_line");
        Func<Vector3, string> hits = aim => string.Join(",", sim.UnitsInArea(sim.GetUnit("p"), rift, aim).Select(u => u.Id).OrderBy(s => s).ToArray());

        string ground = hits(new Vector3(0, 0, 6));
        Check(ground == "low", "aimed along the ground: only the ground unit (" + ground + ")");
        string onLedge = hits(sim.GetUnit("ledge").Position);
        Check(onLedge.Contains("ledge") && !onLedge.Contains("tower"), "aimed at the ledge unit's feet: catches it (" + onLedge + ")");
        string onTower = hits(sim.GetUnit("tower").Position);
        Check(onTower.Contains("tower"), "aimed at the tower unit's feet: catches it (" + onTower + ")");
        Check(onTower.Contains("low"), "and the rising line still clips the ground unit in front (" + onTower + ")");

        // Flat ground: nothing changes from the old flat test.
        Check(Math.Abs(BattleSimulation.LineHeightAt(Vector3.zero, new Vector3(0, 0, 10), 14f)) < 1e-5f, "flat aim stays level");
        Check(Math.Abs(BattleSimulation.LineHeightAt(Vector3.zero, new Vector3(0, 2.4f, 12), 6f) - 1.2f) < 1e-4f, "half way up the ramp at half the distance");
        Check(Math.Abs(BattleSimulation.LineHeightAt(Vector3.zero, new Vector3(0, 2.4f, 12), 16f) - 3.2f) < 1e-4f, "past the aim point the line keeps its slope (straight, no bend)");

        // Melee chase: an out-of-range strike closes to half its range (bodies permitting) before swinging; a dash strike
        // (Phantom Strike) goes as soon as the target is within its full range.
        foreach (string id in new[] { "slash", "phantom_strike" })
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 12);
            var cst = new BattleState(); cst.Units.AddRange(new[] { f, e });
            var csim = new BattleSimulation(cst, 82, enemyAI: new WaitAI());
            var def = A(csim.GetUnit("f"), id);
            int n = 0;
            Run(csim, u => u.Id == "f" && n++ == 0 ? UnitCommand.UseActionWhenInRange(u.Id, def, "e") : UnitCommand.Wait(u.Id, 5f), 6);
            var started = Ev(csim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == id);
            var stop = Ev(csim, EventType.MoveEnded).Where(x => x.ActorId == "f" && x.SimTime <= started.SimTime + 1e-4f).Select(x => ((MoveEndedInfo)x.Payload).Position).LastOrDefault();
            float d = Vector3.Distance(stop, csim.GetUnit("e").Position);
            bool dash = id == "phantom_strike";
            float want = dash ? def.Range : Mathf.Max(def.Range * csim.Rules.ChaseStrikeFraction, f.BodyRadius + e.BodyRadius + 0.15f);
            Check(started.Type == EventType.ActionStarted && d <= want + 0.1f && (!dash || d > def.Range - 0.5f), id + ": chase strikes from " + d.ToString("0.00") + "m (range " + def.Range + ", wants <= " + want.ToString("0.00") + ")");
        }

        // Lance from the ground at the ledge unit: it rises to it instead of stopping on nobody.
        {
            var lance = A(sim.GetUnit("p"), "lance_of_destiny");
            var caught = sim.UnitsInArea(sim.GetUnit("p"), lance, sim.GetUnit("ledge").Position).Select(u => u.Id).ToList();
            Check(caught.Contains("ledge"), "Lance aimed onto the ledge can reach its unit (" + string.Join(",", caught.ToArray()) + ")");
        }
    }
}
