using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>RunTo, with the squad's dodges dashed to 'dodgeTo' (a point) instead of direction 0.</summary>
    static void RunDodging(BattleSimulation sim, float until, Func<Unit, UnitCommand> decide, Func<Unit, Vector3> dodgeTo)
    {
        sim.EnemyAI = new ScriptAI { F = decide };
        for (int i = 0; i < 20000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(Mathf.Min(0.05f, until - sim.Now + 0.001f));
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                var u = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDashTo(u.Id, dodgeTo(u)); continue; }
                sim.SubmitCommand(decide(u) ?? UnitCommand.Wait(u.Id, 0.2f));
            }
        }
    }

    static void RoundBJTests()
    {
        Console.WriteLine("\nRound BJ: defeat with only Makina left, homing projectiles, SHATTERED MIND, walking while charging, early dodges");

        // --- The squad all down, a Makina of theirs still standing: defeat.
        {
            var sim = DSim(U(squad.Melee, "m", Team.Player, 0, 0), U(squad.Melee, "mk", Team.Player, 3f, 0), Dummy("e", Team.Enemy, 0, 20f, 5000f));
            sim.GetUnit("mk").IsMakina = true;
            sim.DevKillUnit(sim.GetUnit("m"));
            RunTo(sim, sim.Now + 0.3f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(sim.Outcome == BattleOutcome.PlayerDefeat && sim.GetUnit("mk").IsAlive, "Defeat: every squad unit down, a Makina still up (" + sim.Outcome + ")");
        }

        // --- Homing: its numbers are fields (homing power, starting speed, speed growth, lifetime), and it fizzles on cover.
        {
            var f = U(squad.Forsaken, "f", Team.Player, 0, 0);
            var over = A(f, "overcompute");
            var spec = ((ProjectileBehavior)ActionBehaviors.Get(over.BehaviorId)).SpecFor(over);
            Check(over.ProjectileHoming == ProjectileHoming.Target && spec.Homing == ProjectileHoming.Target && spec.TurnRate == over.ProjectileTurnRate && spec.TurnGrowth == over.ProjectileTurnGrowth
                  && spec.Speed == over.ProjectileSpeed && spec.Accel == over.ProjectileAcceleration && spec.Lifetime == over.ProjectileLifetime,
                "Homing: Overcompute flies by its fields (homing Target, turn " + spec.TurnRate + "+" + spec.TurnGrowth + "/s, speed " + spec.Speed + " +" + spec.Accel + "/s, lifetime " + spec.Lifetime + "s)");

            var sim = DSim(U(squad.Forsaken, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10f, 5000f));
            var ff = sim.GetUnit("f");
            var cast = ThenIdle(UnitCommand.UseAction("f", A(ff, "overcompute"), "e"));
            while (sim.Now < 3f && !Ev(sim, EventType.ProjectileLaunched).Any()) RunTo(sim, sim.Now + 0.025f, cast);
            sim.State.Occluders.Add(new Occluder { Id = "wall", Position = new Vector3(0f, 0f, 5f), Radius = 4f, Height = 30f });   // a tall pillar, raised between them as the barbs fly
            RunTo(sim, sim.Now + 4f, cast);
            var ended = Ev(sim, EventType.ProjectileEnded).Select(x => (ProjectilePath)x.Payload).Where(p => p.ActionId == "overcompute").ToList();
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "overcompute");
            Check(ended.Count > 0 && ended.All(p => p.HitId == null && p.EndsAt < p.Times[0] + p.Lifetime - 0.05f) && !hit,
                "Homing: Overcompute's barbs fizzle on the pillar in the way (" + ended.Count + " ended, none hit)");
        }

        // --- SHATTERED MIND: full HYSTERIA mid-windup waits for the windup and recovery, then 0.75s UNSTOPPABLE, then INSANE.
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("e", Team.Enemy, 0, 1.6f, 5000f));
            f.MaxHealth = f.Health = 5000f;
            var devour = A(f, "devour");
            RunTo(sim, sim.Now + 0.05f, u => u.Id == "f" ? UnitCommand.UseAction("f", devour, "e") : UnitCommand.Idle(u.Id, 0.1f));
            bool winding = f.Phase == UnitPhase.Windup;
            ForsakenRules.AddHysteria(sim, f, 30);
            float at = sim.Now;
            bool waited = true;
            float shatterAt = -1f, insaneAt = -1f; bool unstoppable = false;
            while (sim.Now < at + 3f)
            {
                RunTo(sim, sim.Now + 0.025f, u => UnitCommand.Idle(u.Id, 0.1f));
                if (shatterAt < 0f && f.ActiveAction != null && f.ActiveAction.Definition.Id == "shattered_mind") { shatterAt = sim.Now; unstoppable = f.IsUnstoppable; }
                if (shatterAt < 0f && f.HasStatus(StatusIds.Insanity)) waited = false;
                if (insaneAt < 0f && f.HasStatus(StatusIds.Insanity)) insaneAt = sim.Now;
            }
            bool devoured = Ev(sim, EventType.ActionResolved).Any(x => x.ActorId == "f" && ((ActionResolvedInfo)x.Payload).ActionId == "devour");
            Check(winding && devoured && waited && shatterAt > 0f && unstoppable && Mathf.Abs(insaneAt - shatterAt - 0.75f) < 0.1f && f.GetStatus(StatusIds.Hysteria).Stacks == 20,
                "SHATTERED MIND: waited out Devour (it landed), then cast UNSTOPPABLE; INSANE " + (insaneAt - shatterAt).ToString("0.00") + "s later; HYSTERIA held at 20");
        }

        // --- Walking while charging: 80% slower, still charging, asked again once the walk ends.
        {
            var sim = DSim(U(squad.Paradigm, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30f, 5000f));
            var p = sim.GetUnit("p"); p.StrainRecoveryPerSecond = 0f;
            var lance = A(p, "lance_of_destiny");
            float speed = p.EffectiveMoveSpeed();
            int stage = 0; float walkStart = -1f, walkEnd = -1f; string why = null; Vector3 from = Vector3.zero;
            sim.EnemyAI = new ScriptAI { F = u => UnitCommand.Idle(u.Id, 0.2f) };
            for (int i = 0; i < 400 && sim.Now < 6f; i++)
            {
                var seg = sim.RunUntilDecision(0.05f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions)
                {
                    var u = sim.GetUnit(d.UnitId);
                    if (u.Id != "p") { sim.SubmitCommand(UnitCommand.Idle(u.Id, 0.2f)); continue; }
                    if (stage == 0) { sim.SubmitCommand(UnitCommand.UseActionAt("p", lance, new Vector3(0, 0, 10f))); stage = 1; continue; }
                    if (stage == 1 && d.Kind == DecisionKind.Charge) { from = p.Position; walkStart = sim.Now; sim.SubmitCommand(UnitCommand.MoveTo("p", new Vector3(2f, 0f, 0f))); stage = 2; continue; }
                    if (stage == 2 && d.Kind == DecisionKind.Charge) { walkEnd = sim.Now; sim.SubmitCommand(UnitCommand.ReleaseCharge("p", null, new Vector3(0, 0, 10f))); stage = 3; continue; }
                    sim.SubmitCommand(UnitCommand.Idle(u.Id, 0.2f));
                    why = d.Kind + " " + d.Reason;
                }
            }
            float walked = Vector3.Distance(from, new Vector3(2f, 0f, 0f));
            float took = walkEnd - walkStart;
            bool released = Ev(sim, EventType.ActionResolved).Any(x => x.ActorId == "p" && ((ActionResolvedInfo)x.Payload).ActionId == "lance_of_destiny");
            Check(stage == 3 && walkEnd > 0f && Mathf.Abs(took - sim.MoveRamp.SecondsToCover(speed * 0.2f, 0f, walked)) < 0.15f && released,   // its speed builds up, as every walk's does
                "Charging: walked " + walked.ToString("0.0") + "m in " + took.ToString("0.00") + "s (" + (walked / Mathf.Max(0.01f, took)).ToString("0.0") + " m/s of " + speed.ToString("0.0") + "), charging on, asked again at the end, then released (" + why + ")");
        }

        // --- Dodges: rolled DodgeLead before the attack lands; a dash out of a melee strike's reach escapes it...
        {
            var sim = DSim(U(squad.Tank, "p", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.6f));
            var p = sim.GetUnit("p"); p.BaseDodge = 1f; p.MaxHealth = p.Health = 5000f;
            var e = sim.GetUnit("e");
            var strike = e.Actions.First(a => a.Id == e.BasicAttackId);
            bool asked = false;
            RunDodging(sim, 1.5f, u => u.Id == "e" && !asked ? (asked = true) ? UnitCommand.UseAction("e", strike, "p") : null : UnitCommand.Idle(u.Id, 0.2f), u => new Vector3(0f, 0f, -5f));
            var dodges = Ev(sim, EventType.Dodge).Where(x => x.TargetId == "p").ToList();
            var resolves = Ev(sim, EventType.ActionResolved).Where(x => x.ActorId == "e").ToList();
            bool both = dodges.Count > 0 && resolves.Count > 0;
            float gap = both ? resolves[0].SimTime - dodges[0].SimTime : -1f;
            bool hurt = Ev(sim, EventType.Damage).Any(x => x.TargetId == "p" && x.ActorId == "e");
            Check(both && Mathf.Abs(gap - 0.1f) < 0.03f && !hurt && p.Position.z < -1.5f,
                "Dodge: rolled " + gap.ToString("0.000") + "s before the strike, dashed back out of reach, not hit (z " + p.Position.z.ToString("0.0") + ")");
        }
        // ...one that doesn't get out of reach (a shot from range) is hit anyway; and a dodge can't stay put.
        {
            var sim = DSim(U(squad.Tank, "p", Team.Player, 0, 0), U(squad.Sharpshooter, "e", Team.Enemy, 0, 10f));
            var p = sim.GetUnit("p"); p.BaseDodge = 1f; p.MaxHealth = p.Health = 5000f;
            var e = sim.GetUnit("e");
            var shot = e.Actions.First(a => a.Id == e.BasicAttackId);
            bool asked = false;
            RunDodging(sim, 2.5f, u => u.Id == "e" && !asked ? (asked = true) ? UnitCommand.UseAction("e", shot, "p") : null : UnitCommand.Idle(u.Id, 0.2f), u => u.Position);
            bool dodged = Ev(sim, EventType.Dodge).Any(x => x.TargetId == "p");
            bool moved = Ev(sim, EventType.Dash).Any(x => x.ActorId == "p");
            bool hurt = Ev(sim, EventType.Damage).Any(x => x.TargetId == "p" && x.ActorId == "e");
            Check(dodged && moved && hurt, "Dodge: picking its own spot still dashes, and the shot from range hits it anyway");
        }
    }
}
