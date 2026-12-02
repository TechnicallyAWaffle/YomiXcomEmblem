using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBRTests()
    {
        Console.WriteLine("\nRound BR: straight shots aimed at a unit's height; Etching Transcends on every hit (Unwind Their Self), Brute Force adds");

        // --- A straight shot at a unit goes straight at its body, height and all; at a point, level.
        {
            var u = U(squad.Forsaken, "u", Team.Player, 0, 0);
            var high = U(enemies.Caster, "h", Team.Enemy, 0, 8); high.Position = new Vector3(0f, 4f, 8f);
            Vector3 from, dir;
            ProjectileBehavior.StraightShot(u, high, high.Position, out from, out dir);
            Vector3 toBody = (high.Position + Vector3.up * (high.BodyHeight * 0.55f) - from).normalized;
            bool atBody = Vector3.Angle(dir, toBody) < 0.01f && dir.y > 0.2f;
            Vector3 from2, dir2;
            ProjectileBehavior.StraightShot(u, null, new Vector3(0f, 4f, 8f), out from2, out dir2);
            Check(atBody && Mathf.Abs(dir2.y) < 1e-4f, "Straight shots: at a unit 4m up, angled up at its body (" + dir.y.ToString("0.00") + "); at a point, level");
        }

        // --- Agitation's barrage at a unit on a ledge: every projectile leaves angled at it.
        {
            var f = U(squad.Forsaken, "f", Team.Player, 0, 0); f.MaxHealth = f.Health = 5000f;
            var agitation = squad.Forsaken.Actions.Concat(squad.Forsaken.Actions.Where(a => a != null && a.DivergedVersion != null).Select(a => a.DivergedVersion)).FirstOrDefault(a => a != null && a.Id == "agitation");
            if (agitation != null && !f.Actions.Contains(agitation)) f.Actions.Add(agitation);
            var e = Dummy("e", Team.Enemy, 0, 6, 5000f);
            var sim = DSim(f, e);
            sim.GetUnit("e").Position = new Vector3(0f, 3f, 6f);   // standing up on something
            sim.GetUnit("f").CooldownReadyAt.Clear();
            bool cast = false;
            RunTo(sim, 2.5f, u => { if (u.Id == "f" && !cast && agitation != null) { cast = true; return UnitCommand.UseAction(u.Id, agitation, "e"); } return UnitCommand.Wait(u.Id, 0.1f); });
            var shots = Ev(sim, EventType.ProjectileLaunched).Where(x => x.ActorId == "f").Select(x => (ProjectilePath)x.Payload).ToList();
            var flown = shots.Where(p => p.Points.Count >= 2).ToList();   // the last may not have flown a step yet
            bool angled = flown.Count >= 5 && flown.All(p => p.Points[1].y > p.Points[0].y + 1e-3f);
            Check(agitation != null && angled, "Agitation at a unit 3m up: " + shots.Count + " projectiles, all climbing toward it (e at " + sim.GetUnit("e").Position + "; first " + (shots.Count > 0 ? string.Join(" ", shots[0].Points.Take(3).Select(p => p.ToString("0.00"))) : "") + ")");
        }

        // --- Brute Force on Gouge (it breaks 1 from any side): Transcended it breaks its own 1 plus Brute Force's 2.
        {
            var d = U(squad.Duelist, "d", Team.Player, 0, 0);
            var gouge = A(d, "gouge");
            d.GrantedTranscends[gouge.Id] = new GrantedTranscend { Kind = TranscendGrant.BreakWeakpoints, Strain = 15f, Params = new List<BehaviorParam> { new BehaviorParam("breaks", 2f) } };
            var e = Dummy("e", Team.Enemy, 0, 1.4f, 5000f);
            var sim = DSim(d, e);
            e = sim.GetUnit("e"); d = sim.GetUnit("d");
            sim.Weakpoints.Add(e, 4, Vector3.forward, 30f);
            RunTo(sim, 1.6f, Script(new UnitCommand { UnitId = "d", Type = CommandType.Action, Action = gouge, TargetPos = new Vector3(0, 0, 9f), Transcend = true }));
            int broke = Ev(sim, EventType.Damage).Where(x => x.ActorId == "d" && x.TargetId == "e").Select(x => ((DamageInfo)x.Payload).WeakpointsBroken).DefaultIfEmpty(0).Max();
            Check(broke == 3, "Brute Force on Gouge, Transcended: " + broke + " weakpoints broken (its own 1 + 2)");
        }

        // --- Unwind Their Self on Soulseeker: every hit of the Transcended use exposes weakpoints, redirects too.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var soul = A(s, "soulseeker");
            if (!s.Actions.Contains(soul)) s.Actions.Add(soul);
            s.GrantedTranscends[soul.Id] = new GrantedTranscend { Kind = TranscendGrant.ExposeWeakpoints, Strain = 30f, Params = new List<BehaviorParam> { new BehaviorParam("count", 4f), new BehaviorParam("seconds", 3f) } };
            s.MaxStrain = 500f;
            var t1 = Dummy("a", Team.Enemy, 0, 12, 5000f); var t2 = Dummy("b", Team.Enemy, 2, 13, 5000f);
            var st = new BattleState(); st.Units.AddRange(new[] { s, t1, t2 });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            bool cast = false;
            for (int i = 0; i < 60 && sim.Now < 8f; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) break;
                foreach (var dd in seg.Decisions)
                {
                    var u = sim.GetUnit(dd.UnitId);
                    if (dd.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(u)); continue; }
                    sim.SubmitCommand(!cast ? new UnitCommand { UnitId = u.Id, Type = CommandType.Action, Action = soul, TargetUnitId = "a", Transcend = true } : UnitCommand.Wait(u.Id, 1f));
                    cast = true;
                }
            }
            var hits = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "soulseeker").ToList();
            // Each hit opens weakpoints on what it hit (a Weakpoints event on that unit at that moment).
            int exposed = hits.Count(h => Ev(sim, EventType.Weakpoints).Any(w => w.ActorId == h.TargetId && Math.Abs(w.SimTime - h.SimTime) < 1e-3f));
            Check(hits.Count >= 3 && exposed == hits.Count, "Unwind Their Self on Soulseeker: " + exposed + " of its " + hits.Count + " hits exposed weakpoints (redirects too)");
        }
    }
}
