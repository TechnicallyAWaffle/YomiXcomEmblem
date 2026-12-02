using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>Like the navmesh: a 40 x 50m field; a point more than 2m off it can't be placed (no path), nearer ones snap in; dashes stop at its edge.</summary>
class MeshLikePaths : IPathService
{
    const float HalfX = 20f, HalfZ = 25f, Sample = 2f;
    static Vector3 In(Vector3 p) { return new Vector3(Mathf.Clamp(p.x, -HalfX, HalfX), p.y, Mathf.Clamp(p.z, -HalfZ, HalfZ)); }
    static bool Near(Vector3 p) { return Mathf.Abs(p.x) <= HalfX + Sample && Mathf.Abs(p.z) <= HalfZ + Sample; }
    public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> path)
    {
        path.Clear();
        if (!Near(from) || !Near(to)) return false;
        path.Add(In(from)); path.Add(In(to)); return true;
    }
    public Vector3 ClampDash(Vector3 from, Vector3 desired) { return In(desired); }
}

/// <summary>Line of sight blocked whenever Blocked says so (a wall that rises mid-test).</summary>
class SwitchOcclusion : IStaticOcclusion
{
    public Func<bool> Blocked = () => false;
    public bool IsBlocked(Vector3 from, Vector3 to) { return Blocked(); }
}

static partial class Program
{
    static bool OnField(Unit u) { return Mathf.Abs(u.Position.x) <= 20.01f && Mathf.Abs(u.Position.z) <= 25.01f; }

    static void RoundSTests()
    {
        Console.WriteLine("\nRound S: teleports and shoves stay on the map, Incineration needs sight");

        // --- Polystep (Assassin) aimed far off the map lands on it.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Assassin, "a", Team.Enemy, 0, 20), Dummy("p", Team.Player, 0, -20) });
            var sim = new BattleSimulation(st, 3, paths: new MeshLikePaths(), enemyAI: new FuncAI((s, u) => UnitCommand.Idle(u.Id, 0.5f)));
            Once(sim, "a", u => UnitCommand.UseActionAt(u.Id, A(u, "polystep"), new Vector3(0, 0, 31)), 6);
            var a = sim.GetUnit("a");
            Check(OnField(a) && a.Position.z > 20.5f, "Polystep aimed 6m off the map: landed at z = " + a.Position.z.ToString("0.0") + " (the edge is 25)");
        }

        // --- Distortion (Primavaeran) aimed off the side lands on it.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Primavaeran, "v", Team.Enemy, 15, 0), Dummy("p", Team.Player, -15, -20) });
            var sim = new BattleSimulation(st, 3, paths: new MeshLikePaths(), enemyAI: new FuncAI((s, u) => UnitCommand.Idle(u.Id, 0.5f)));
            Once(sim, "v", u => UnitCommand.UseActionAt(u.Id, A(u, "distortion"), new Vector3(27, 0, 0)), 6);
            var v = sim.GetUnit("v");
            Check(OnField(v) && v.Position.x > 18f, "Distortion aimed 7m off the map: landed at x = " + v.Position.x.ToString("0.0") + " (the edge is 20)");
        }

        // --- A Million Cuts' blinks around a target standing at the corner stay on the map.
        {
            bool all = true;
            for (int seed = 0; seed < 6; seed++)
            {
                var p = U(squad.Melee, "f", Team.Player, 17.5f, 22.5f);
                var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 19.6f, 24.6f, 1000f) });
                var sim = new BattleSimulation(st, seed, paths: new MeshLikePaths(), enemyAI: new WaitAI());
                int n = 0; bool off = false;
                Run(sim, u => { off |= !OnField(sim.GetUnit("f")); return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "a_million_cuts"), "e") : UnitCommand.Wait(u.Id, 0.5f); }, 12);
                off |= Ev(sim, EventType.Dash).Any(x => x.ActorId == "f" && (Mathf.Abs(((DashInfo)x.Payload).To.x) > 20.01f || Mathf.Abs(((DashInfo)x.Payload).To.z) > 25.01f));
                all &= !off;
            }
            Check(all, "Blinks around a target in the map's corner never leave it (6 seeds)");
        }

        // --- Incineration: losing sight mid-beam breaks it; losing sight in the windup interrupts it.
        {
            var occ = new SwitchOcclusion();
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Monarch, "m", Team.Enemy, 0, 22), Dummy("p", Team.Player, 0, 0, 1000f) });
            BattleSimulation sim = null;
            sim = new BattleSimulation(st, 5, occ, enemyAI: new FuncAI((s, u) => UnitCommand.Idle(u.Id, 0.5f)));
            occ.Blocked = () => sim.Now > 2f;
            Once(sim, "m", u => UnitCommand.UseAction(u.Id, A(u, "incineration"), "p"), 20);
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "p" && ((DamageInfo)x.Payload).ActionId == "incineration");
            var end = Ev(sim, EventType.ChannelEnded).Where(x => x.ActorId == "m").Select(x => (ChannelInfo)x.Payload).FirstOrDefault();
            var m = sim.GetUnit("m");
            Check(end.Broken && end.Reason == "sight lost" && hits > 0 && hits < 8 && m.Position.y < 0.1f,
                "Incineration: sight lost 1.25s into the beam broke it (" + end.Reason + ") after " + hits + " hits; it came back down");

            var occ2 = new SwitchOcclusion();
            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(enemies.Monarch, "m", Team.Enemy, 0, 22), Dummy("p", Team.Player, 0, 0, 1000f) });
            BattleSimulation sim2 = null;
            sim2 = new BattleSimulation(st2, 5, occ2, enemyAI: new FuncAI((s, u) => UnitCommand.Idle(u.Id, 0.5f)));
            occ2.Blocked = () => sim2.Now > 0.3f;
            Once(sim2, "m", u => UnitCommand.UseAction(u.Id, A(u, "incineration"), "p"), 20);
            bool interrupted = Ev(sim2, EventType.ActionInterrupted).Any(x => x.ActorId == "m");
            float dealt = DamageTo(sim2, "p", "incineration");
            Check(interrupted && dealt == 0f && sim2.GetUnit("m").Position.y < 0.1f, "Incineration: sight lost in the windup interrupted it, no damage, landed");
        }
    }
}
