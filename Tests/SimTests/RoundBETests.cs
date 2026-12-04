using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    static void RoundBETests()
    {
        Console.WriteLine("\nRound BE: predicted projectile courses (ProjectilePath.Predict)");
        Func<ProjectileHoming, ProjectilePath> path = homing =>
        {
            var p = new ProjectilePath { Accel = 0f, MaxSpeed = 10f, Radius = 0.3f, Lifetime = 2f, Homing = homing, TurnRate = 360f };
            p.Times.Add(0f); p.Points.Add(new Vector3(0f, 1f, 0f));
            p.Times.Add(0.1f); p.Points.Add(new Vector3(0f, 1f, 1f));   // flying +z at 10 m/s
            return p;
        };
        var flat = new TerrainMap();
        Func<Vector3, Vector3, bool> solidFlat = (p, q) => ProjectileSystem.IsInsideGround(flat, q);

        // Straight: on until it falls apart (2s at 10 m/s from 0.1s: about 19m more), in a straight line.
        {
            var pts = new List<Vector3>();
            path(ProjectileHoming.None).Predict(0.1f, new Vector3(5f, 1f, 5f), solidFlat, pts);
            var last = pts.Last();
            Check(pts.Count > 10 && Mathf.Abs(last.x) < 1e-3f && Mathf.Abs(last.z - 20f) < 0.6f,
                "Course, not homing: straight on (the aim is ignored) until it falls apart (ends at z " + last.z.ToString("0.0") + ")");
        }
        // Into a raised block: it ends at the block.
        {
            var walled = new TerrainMap();
            walled.Blocks.Add(new TerrainBlock { Id = "w", MinX = -2f, MinZ = 6f, MaxX = 2f, MaxZ = 7f, Height = 3f });
            var pts = new List<Vector3>();
            path(ProjectileHoming.None).Predict(0.1f, null, (p, q) => ProjectileSystem.IsInsideGround(walled, q), pts);
            var last = pts.Last();
            Check(last.z > 5.9f && last.z < 6.6f, "Course: ends where it meets a wall (z " + last.z.ToString("0.0") + ")");
        }
        // Homing: turns toward the aim point and ends there.
        {
            var aim = new Vector3(6f, 1f, 4f);
            var pts = new List<Vector3>();
            path(ProjectileHoming.Target).Predict(0.1f, aim, solidFlat, pts);
            var last = pts.Last();
            Check(Vector3.Distance(last, aim) <= 0.75f && pts.Any(q => q.x > 1f), "Course, homing: curves to where its target is and ends there (" + Vector3.Distance(last, aim).ToString("0.00") + "m off)");
        }
        // A homing course with nothing to home on goes straight on.
        {
            var pts = new List<Vector3>();
            path(ProjectileHoming.ClosestEnemy).Predict(0.1f, null, solidFlat, pts);
            Check(pts.All(q => Mathf.Abs(q.x) < 1e-3f), "Course, homing with no target: straight on");
        }
        // Turn: at most the step it is allowed, and straight to the aim within it.
        {
            var d = ProjectilePath.Turn(Vector3.forward, Vector3.right, 30f * Mathf.Deg2Rad);
            Check(Mathf.Abs(Vector3.Angle(Vector3.forward, d) - 30f) < 0.5f && ProjectilePath.Turn(Vector3.forward, Vector3.right, 2f) == Vector3.right, "Turn: limited to its step, or straight there when within it");
        }
    }
}
