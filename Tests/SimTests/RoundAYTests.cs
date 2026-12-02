using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    /// <summary>A 20 x 20 m blockout grid with a floating platform over x, z in [2, 6): its top at 3 m, open ground under it.</summary>
    static TerrainMap FloatingTerrain()
    {
        var t = new TerrainMap();
        var g = new HeightGrid { MinX = -10f, MinZ = -10f, Cell = 0.5f, Width = 40, Depth = 40 };
        g.Heights = new float[1600];
        g.Under = Enumerable.Repeat(-1f, 1600).ToArray();
        for (int j = 0; j < 40; j++)
            for (int i = 0; i < 40; i++)
            {
                float x = -10f + (i + 0.5f) * 0.5f, z = -10f + (j + 0.5f) * 0.5f;
                if (x > 2f && x < 6f && z > 2f && z < 6f) { g.Heights[j * 40 + i] = 3f; g.Under[j * 40 + i] = 0f; }
            }
        t.Grid = g;
        return t;
    }

    static void RoundAYTests()
    {
        Console.WriteLine("Round AY: floating platforms");

        var terrain = FloatingTerrain();
        Check(terrain.HeightAt(new Vector3(4, 0, 4)) == 0f && terrain.HeightAt(new Vector3(4, 3, 4)) == 3f && terrain.HeightAt(new Vector3(4, 2.8f, 4)) == 3f,
            "Floating: under the platform is the ground; at (or just below) its top, the top");
        Check(terrain.NearestFloor(new Vector3(4, 0.05f, 4)).y == 0f && terrain.NearestFloor(new Vector3(4, 2.6f, 4)).y == 3f,
            "Floating: a click on the ground under it is that ground; on its side, its top");
        Check(terrain.FirstEdge(new Vector3(0, 0, 4), new Vector3(8, 0, 4), 0f) < 0f, "Floating: a walk on the ground passes under it (no edge)");
        Check(terrain.HeightAt(new Vector3(-4, 3, 0)) == 0f, "Floating: elsewhere one ground, whatever the height asked at");

        var paths = new TerrainPaths(new StraightLinePathService(), terrain);
        Vector3 dashed = paths.ClampDash(new Vector3(3, 3, 4), new Vector3(5, 3, 4));
        Check(Math.Abs(dashed.y - 3f) < 1e-3f, "Floating: a dash along its top stays on it (" + dashed + ")");
        Vector3 off = paths.ClampDash(new Vector3(5, 3, 4), new Vector3(8, 3, 4));
        Check(off.y == 0f, "Floating: a dash off its edge drops to the ground (" + off + ")");

        System.Func<Vector3, Vector3, BattleSimulation> walk = (start, to) =>
        {
            var p = U(brawler, "p", Team.Player, start.x, start.z); p.Position = start;
            var e = U(gunner, "e", Team.Enemy, -9, -9);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            st.Terrain = FloatingTerrain();
            var sim = new BattleSimulation(st, 41, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, to) : null, 12);
            return sim;
        };

        // A point under it: walked to on the ground, no jumping.
        {
            var sim = walk(new Vector3(0, 0, 0), new Vector3(4, 0, 4));
            var u = sim.GetUnit("p");
            Check(u.Position.y < 0.01f && Mathf.Abs(u.Position.x - 4f) < 0.1f && Mathf.Abs(u.Position.z - 4f) < 0.1f,
                "Floating: a point under it is walked to on the ground (" + u.Position + ")");
            Check(!Ev(sim, EventType.Jump).Any(x => x.ActorId == "p"), "Floating: no jump to get under it");
        }
        // A point on top: up from beside its nearest edge, then on to the point.
        {
            var sim = walk(new Vector3(0, 0, 4), new Vector3(4, 3, 4));
            var u = sim.GetUnit("p");
            var jumps = Ev(sim, EventType.Jump).Where(x => x.ActorId == "p").ToList();
            Check(Mathf.Abs(u.Position.y - 3f) < 0.01f && Mathf.Abs(u.Position.x - 4f) < 0.1f && Mathf.Abs(u.Position.z - 4f) < 0.1f,
                "Floating: a point on top is reached on top (" + u.Position + ")");
            Check(jumps.Count == 1, "Floating: one jump up (" + jumps.Count + ")");
            if (jumps.Count == 1)
            {
                var j = (JumpInfo)jumps[0].Payload;
                Check(j.From.y < 0.01f && Mathf.Abs(j.To.y - 3f) < 0.01f && j.From.x < 2f && j.To.x > 2f,
                    "Floating: jumps from beside its west edge (the nearest) onto it (" + j.From + " -> " + j.To + ")");
            }
        }
        // From the top to the ground under it: off the nearest edge, then back underneath.
        {
            var sim = walk(new Vector3(5.5f, 3, 4), new Vector3(4, 0, 4));
            var u = sim.GetUnit("p");
            var jumps = Ev(sim, EventType.Jump).Where(x => x.ActorId == "p").ToList();
            Check(u.Position.y < 0.01f && Mathf.Abs(u.Position.x - 4f) < 0.1f && Mathf.Abs(u.Position.z - 4f) < 0.1f,
                "Floating: from on top, a point under it is reached on the ground (" + u.Position + ")");
            Check(jumps.Count == 1 && ((JumpInfo)jumps[0].Payload).From.x > 5.5f,
                "Floating: dropping off the east edge, the nearest (" + string.Join(", ", jumps.Select(x => ((JumpInfo)x.Payload).From.ToString())) + ")");
        }
        // From the top to a point beside it: just walks off.
        {
            var sim = walk(new Vector3(4, 3, 4), new Vector3(8, 0, 4));
            var u = sim.GetUnit("p");
            Check(u.Position.y < 0.01f && Mathf.Abs(u.Position.x - 8f) < 0.1f, "Floating: walks off its edge to the ground beside it (" + u.Position + ")");
        }
        // The path the orders panel draws matches: it ends on top, and counts the jump up.
        {
            var p = U(brawler, "p", Team.Player, 0, 4);
            var e = U(gunner, "e", Team.Enemy, -9, -9);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            st.Terrain = FloatingTerrain();
            var sim = new BattleSimulation(st, 41, enemyAI: new WaitAI());
            var path = new List<Vector3>();
            Check(sim.PlanPath(sim.GetUnit("p"), sim.GetUnit("p").Position, new Vector3(4, 3, 4), path) && Mathf.Abs(path[path.Count - 1].y - 3f) < 0.01f,
                "Floating: PlanPath ends on top");
            Check(Mathf.Abs(st.Terrain.JumpSecondsAlong(path) - TerrainMap.JumpSeconds(3f)) < 0.01f, "Floating: JumpSecondsAlong counts the jump up");
        }
    }
}
