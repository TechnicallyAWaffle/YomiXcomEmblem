using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

/// Scene cover as AABBs (matches CombatTestSceneBuilder).
class BoxOcclusion : IStaticOcclusion
{
    public static readonly List<(Vector3 min, Vector3 max)> Boxes = new List<(Vector3, Vector3)>();
    static void Add(float x, float z, Vector3 size) { Boxes.Add((new Vector3(x - size.x / 2, 0, z - size.z / 2), new Vector3(x + size.x / 2, size.y, z + size.z / 2))); }
    static BoxOcclusion()
    {
        var wall = new Vector3(4, 1, 0.5f); var pillar = new Vector3(1.2f, 3, 1.2f);
        Add(-4, -4, wall); Add(4, -4, wall); Add(-4, 4, wall); Add(4, 4, wall);
        Add(-8, 0, pillar); Add(0, 0, pillar); Add(8, 0, pillar);
    }
    public bool IsBlocked(Vector3 a, Vector3 b)
    {
        foreach (var (mn, mx) in Boxes)
        {
            float t0 = 0, t1 = 1; bool hit = true;
            for (int i = 0; i < 3 && hit; i++)
            {
                float d = b[i] - a[i];
                if (Math.Abs(d) < 1e-8f) { if (a[i] < mn[i] || a[i] > mx[i]) hit = false; continue; }
                float u0 = (mn[i] - a[i]) / d, u1 = (mx[i] - a[i]) / d; if (u0 > u1) { var t = u0; u0 = u1; u1 = t; }
                t0 = Math.Max(t0, u0); t1 = Math.Min(t1, u1); if (t0 > t1) hit = false;
            }
            if (hit) return true;
        }
        return false;
    }
}

class DiagSnipe : SnipeBehavior
{
    public static Dictionary<string, int> Reasons = new Dictionary<string, int>();
    public static int Ticks, Fired;
    static readonly BoxOcclusion box = new BoxOcclusion();
    public override bool OnWindupTick(BattleSimulation sim, ActionInstance a)
    {
        bool ok = base.OnWindupTick(sim, a);
        Ticks++;
        if (!ok)
        {
            var t = sim.GetUnit(a.TargetUnitId);
            string why;
            if (t == null || !t.IsAlive) why = "target dead";
            else if (!sim.IsTargetableBy(t, a.Actor)) why = "target hidden";
            else
            {
                // Which blockers would we need to remove to see the target?
                Vector3 eye = a.Actor.Position + Vector3.up * a.Actor.EyeHeight;
                bool staticOnly = false, unitOnly = false;
                int vis = 0;
                var mids = new[] { 0.1f, 0.35f, 0.6f, 0.85f, 0.97f };
                foreach (var h in mids)
                {
                    var p = t.Position + Vector3.up * (t.BodyHeight * h);
                    bool st = box.IsBlocked(eye, p);
                    bool un = sim.State.Units.Any(u => u.IsAlive && u.Id != a.Actor.Id && u.Id != t.Id && OcclusionMath.SegmentHitsCylinder(eye, p, u.Position, u.BodyRadius, u.BodyHeight));
                    if (st && !un) staticOnly = true; if (un && !st) unitOnly = true; if (!st && !un) vis++;
                }
                why = unitOnly && !staticOnly ? "units only" : staticOnly && !unitOnly ? "cover only" : "both/mixed";
                if (Reasons.Count < 50 && unitOnly)
                {
                    var blockers = sim.State.Units.Where(u => u.IsAlive && u.Id != a.Actor.Id && u.Id != t.Id &&
                        OcclusionMath.SegmentHitsCylinder(eye, t.Position + Vector3.up * 0.6f * t.BodyHeight, u.Position, u.BodyRadius, u.BodyHeight))
                        .Select(u => u.Id + "@" + u.Position.ToString("F1") + (u.Team == a.Actor.Team ? "(ally)" : "(enemy)"));
                    Console.WriteLine("   snipe cancel " + a.Actor.Position.ToString("F1") + " -> " + t.Id + "@" + t.Position.ToString("F1") + " blocked by " + string.Join(",", blockers));
                }
            }
            Reasons[why] = Reasons.TryGetValue(why, out var n) ? n + 1 : 1;
        }
        return ok;
    }
}
