using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBCTests()
    {
        Console.WriteLine("\nRound BC: projectile fields (speed, size, lifetime), act order");

        // --- Needlestorm's barbs: 4s at most, then they fall apart; their speed and size come from the ability's fields.
        {
            var m = U(enemies.Matriarch, "m", Team.Enemy, 0, 0);
            var sim = DSim(m, Dummy("far", Team.Player, 0, 300f, 5000f));
            m = sim.GetUnit("m");
            var needles = A(m, "needlestorm");
            Check(Mathf.Abs(needles.ProjectileLifetime - 4f) < 1e-4f && Mathf.Abs(needles.ProjectileSpeed - 7f) < 1e-4f && Mathf.Abs(needles.ProjectileRadius - 0.3f) < 1e-4f,
                "Needlestorm: lifetime 4s, speed 7, radius 0.3 as fields");
            RunTo(sim, 7f, Script(UnitCommand.UseAction("m", needles, "m")));
            var ended = Ev(sim, EventType.ProjectileEnded).Select(e => (ProjectilePath)e.Payload).ToList();
            bool life = ended.Count > 0 && ended.All(p => p.HitId == null && Mathf.Abs((p.EndsAt - p.Times[0]) - 4f) < 0.06f);
            Check(life, "Needlestorm: barbs with no one in reach fall apart after 4s (" + ended.Count + " ended, lives " + string.Join(",", ended.Take(3).Select(p => (p.EndsAt - p.Times[0]).ToString("0.00"))) + ")");
            var first = ended.FirstOrDefault();
            Check(first != null && Mathf.Abs(first.Radius - 0.3f) < 1e-4f && Mathf.Abs(first.MaxSpeed - 26f) < 1e-4f && first.SpeedAt(first.Times[0] + 0.03f) > 7f && first.SpeedAt(first.Times[0] + 0.03f) < 9f,
                "Projectile path: carries its size and top speed, and leaves at its speed (" + (first != null ? first.SpeedAt(first.Times[0] + 0.03f).ToString("0.0") : "-") + " m/s)");
        }

        // --- Changed fields change the flight: a slower, shorter-lived barb.
        {
            var m = U(enemies.Matriarch, "m", Team.Enemy, 0, 0);
            var sim = DSim(m, Dummy("far", Team.Player, 0, 300f, 5000f));
            m = sim.GetUnit("m");
            var needles = A(m, "needlestorm");
            float life = needles.ProjectileLifetime, accel = needles.ProjectileAcceleration;
            needles.ProjectileLifetime = 1.5f; needles.ProjectileAcceleration = 0f;
            try
            {
                RunTo(sim, 4f, Script(UnitCommand.UseAction("m", needles, "m")));
                var ended = Ev(sim, EventType.ProjectileEnded).Select(e => (ProjectilePath)e.Payload).ToList();
                bool ok = ended.Count > 0 && ended.All(p => Mathf.Abs((p.EndsAt - p.Times[0]) - 1.5f) < 0.06f) && Mathf.Abs(ended[0].SpeedAt(ended[0].EndsAt - 0.05f) - 7f) < 0.3f;
                Check(ok, "Projectile fields: lifetime 1.5s and no acceleration give 1.5s flights at a steady 7 m/s");
            }
            finally { needles.ProjectileLifetime = life; needles.ProjectileAcceleration = accel; }
        }

        // --- Time to cover: straight, gaining speed up to the top.
        {
            var p = new ProjectilePath { Accel = 10f, MaxSpeed = 20f };
            Check(Mathf.Abs(p.SecondsToCover(15f, 10f) - 1f) < 1e-3f && Mathf.Abs(p.SecondsToCover(35f, 10f) - 2f) < 1e-3f, "Time to impact: 15m from 10 m/s at +10 is 1s; 35m is 2s (top speed reached)");
        }

        // --- Act order: ready now first, then by when each is free.
        {
            var a = Dummy("a", Team.Player, 0, 0); var b = Dummy("b", Team.Enemy, 5, 0); var c = Dummy("c", Team.Enemy, -5, 0);
            var sim = DSim(a, b, c);
            sim.StunUnit(sim.GetUnit("b"), 3f, null);
            sim.StunUnit(sim.GetUnit("c"), 1f, null);
            var order = sim.ActOrder().Select(u => u.Id).Where(id => id == "a" || id == "b" || id == "c").ToList();
            Check(string.Join(",", order) == "a,c,b", "Act order: the ready one, then the one stunned 1s, then the one stunned 3s (" + string.Join(",", order) + ")");
        }
    }
}
