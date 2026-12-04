using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    // A wall along z = Z: a dash that would cross it stops 0.05m short, on whichever side it started.
    class CrossWall : IPathService
    {
        readonly float z;
        public CrossWall(float z) { this.z = z; }
        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> path) { path.Clear(); path.Add(from); path.Add(ClampDash(from, to)); return true; }
        public Vector3 ClampDash(Vector3 from, Vector3 desired)
        {
            if ((from.z - z) * (desired.z - z) >= 0f) return desired;
            float t = (z - from.z) / (desired.z - from.z);
            Vector3 hit = Vector3.Lerp(from, desired, t);
            hit.z = from.z < z ? z - 0.05f : z + 0.05f;
            return hit;
        }
    }

    static void StatusTests()
    {
        Console.WriteLine("\nStatus timer / Focus / cover / Phantom Strike tests");

        // --- Self-applied timed statuses announce when they run out: Battle Trance for its 6s.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 30);
            var st = new BattleState(); st.Units.AddRange(new[] { f, e });
            var sim = new BattleSimulation(st, 91, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => u.Id == "f" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "battle_trance"), u.Id) : UnitCommand.Wait(u.Id, 5f), 4);
            var t = Ev(sim, EventType.StatusTimer).Where(x => x.TargetId == "f" && ((StatusTimerInfo)x.Payload).Id == StatusIds.Trance).ToList();
            Check(t.Count == 1 && t[0].ActorId == "f", "Trance: one StatusTimer, self-applied (" + t.Count + ")");
            if (t.Count == 1)
            {
                var info = (StatusTimerInfo)t[0].Payload;
                Check(Math.Abs(info.Duration - 6f) < 0.01f && Math.Abs(info.ExpiresAt - (t[0].SimTime + 6f)) < 0.01f, "Trance timer: 6s (" + info.Duration + ")");
            }
            Check(!Ev(sim, EventType.StatusTimer).Any(x => ((StatusTimerInfo)x.Payload).Id == StatusIds.ClearMind), "Focused (until broken) gets no timer");
        }

        // --- Focus under way: a 'focusing' countdown of FocusDelay that ends as Focused starts.
        {
            var p = U(gunner, "p", Team.Player, 0, 0); p.StrainRecoveryPerSecond = 0f; p.Strain = 60f;
            var e = U(gunner, "e", Team.Enemy, 0, 40);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 92, enemyAI: new WaitAI());
            Run(sim, u => UnitCommand.Wait(u.Id, 0.25f), 30);
            var timer = Ev(sim, EventType.StatusTimer).FirstOrDefault(x => x.TargetId == "p" && ((StatusTimerInfo)x.Payload).Id == StatusIds.Focusing);
            var focused = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "p" && (string)x.Payload == StatusIds.ClearMind);
            var gone = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "p" && (string)x.Payload == StatusIds.Focusing);
            Check(timer.Type == EventType.StatusTimer && Math.Abs(((StatusTimerInfo)timer.Payload).Duration - sim.Rules.FocusDelay) < 0.01f, "focusing countdown of FocusDelay");
            Check(gone.Type == EventType.StatusExpired && Math.Abs(gone.SimTime - focused.SimTime) < 1e-3f, "the countdown ends as Focused starts (" + gone.SimTime.ToString("0.00") + " / " + focused.SimTime.ToString("0.00") + ")");
        }

        // --- Cover misses: a roll that would have hit in the open strikes the pillar that saved the target.
        {
            int cover = 0, onPillar = 0, plain = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var g = U(gunner, "g", Team.Player, 0.5f, -7f);
                var t = U(gunner, "t", Team.Enemy, 0.5f, 1.3f); t.BaseDodge = 0f;   // half behind the pillar at the origin (1.2 x 3 x 1.2)
                var st = new BattleState(); st.Units.AddRange(new[] { g, t });
                var sim = new BattleSimulation(st, 200 + seed, new BoxOcclusion(), enemyAI: new WaitAI());
                int n = 0;
                Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, rifle, "t") : UnitCommand.Wait(u.Id, 5f), 3);
                foreach (var m in Ev(sim, EventType.Miss).Where(x => x.ActorId == "g").Select(x => (MissInfo)x.Payload))
                {
                    if (m.Reason != "cover") { plain++; continue; }
                    cover++;
                    var c = m.CoverPoint;
                    if (m.HitCover && Math.Abs(c.x) <= 0.62f && Math.Abs(c.z) <= 0.62f && c.y >= 0f && c.y <= 3.01f) onPillar++;
                    if (m.ActionId != "rifle_shot") plain += 1000;
                }
            }
            Check(cover > 0 && onPillar == cover, "cover misses strike the pillar (" + onPillar + "/" + cover + ", " + plain + " plain misses)");
        }

        // --- Phantom Strike goes through a wall to the target on the other side (it used to stop at the wall).
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 5); e.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, e });
            var sim = new BattleSimulation(st, 94, null, new CrossWall(3f), new WaitAI());
            int n = 0;
            Run(sim, u => u.Id == "f" && n++ == 0 ? UnitCommand.UseActionWhenInRange(u.Id, A(u, "phantom_strike"), "e") : UnitCommand.Wait(u.Id, 5f), 4);
            var landed = Ev(sim, EventType.Dash).Where(x => x.ActorId == "f").Select(x => ((DashInfo)x.Payload).To).FirstOrDefault();
            bool slashed = Ev(sim, EventType.Damage).Any(x => x.ActorId == "f" && x.TargetId == "e") ||
                           Ev(sim, EventType.Miss).Any(x => x.ActorId == "f" && x.TargetId == "e" && ((MissInfo)x.Payload).Reason == "miss");
            Check(landed.z > 3f, "Phantom Strike lands past the wall (" + landed + ")");
            Check(slashed, "and slashes the target");
        }
    }
}
