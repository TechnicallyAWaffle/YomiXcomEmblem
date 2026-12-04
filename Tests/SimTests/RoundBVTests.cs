using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>A thin, endless wall across z = Z, once Up.</summary>
class ThinWall : IStaticOcclusion
{
    public float Z; public bool Up = true;
    public bool IsBlocked(Vector3 a, Vector3 b) { return Up && (a.z - Z) * (b.z - Z) < 0f; }
}

static partial class Program
{
    static void RoundBVTests()
    {
        Console.WriteLine("\nRound BV: projectiles stop on surfaces, the Grasp stun, Charge needs sight, settling, resting off strain");

        // --- Straight and homing projectiles alike break on a thin wall, even with their target right behind it.
        foreach (var id in new[] { "divulge", "overcompute" })
            foreach (float wallZ in new[] { 0.3f, 5f })   // right in front of the shooter's chest, and right in front of the target
            {
                var wall = new ThinWall { Z = wallZ, Up = false };
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Forsaken, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5.6f, 5000f) });
                var sim = new BattleSimulation(st, 3, wall, enemyAI: new WaitAI());
                var cast = ThenIdle(UnitCommand.UseAction("f", A(sim.GetUnit("f"), id), "e"));
                while (sim.Now < 3f && sim.GetUnit("f").Phase != UnitPhase.Windup) RunTo(sim, sim.Now + 0.025f, cast);
                wall.Up = true;
                RunTo(sim, sim.Now + 5f, cast);
                var ended = Ev(sim, EventType.ProjectileEnded).Select(x => (ProjectilePath)x.Payload).ToList();
                Check(ended.Count > 0 && ended.All(p => p.HitId == null && p.Points.Last().z < wallZ + 0.35f) && !Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"),
                    id + ": breaks on the wall at " + wallZ + "m (" + ended.Count + " ended, at z " + string.Join(", ", ended.Take(3).Select(p => p.Points.Last().z.ToString("0.0"))) + ")");
            }

        // --- Grasp and Impel: the Tank stunned out of it frees its ally, whose own stun is as long as it should be.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), U(squad.Melee, "a", Team.Player, 2f, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var t = sim.GetUnit("t"); var a = sim.GetUnit("a");
            var order = ThenIdle(UnitCommand.UseAction("t", A(t, "grasp_and_impel"), "a"));
            while (sim.Now < 4f && t.Grapple == null) RunTo(sim, sim.Now + 0.025f, order);
            RunTo(sim, sim.Now + 0.3f, order);
            bool held = t.Grapple != null;
            sim.ApplyStun(a, 0.6f, sim.GetUnit("e"), true);
            sim.ApplyStun(t, 1f, sim.GetUnit("e"), true);
            float left = a.PhaseEndsAt - sim.Now;
            RunTo(sim, sim.Now + 0.8f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(held && left < 0.65f && a.Phase != UnitPhase.Stunned && a.HeldById == null, "Grasp: both stunned: the ally is stunned " + left.ToString("0.00") + "s, then free (" + a.Phase + ")");
        }
        {
            // Stunned in the grip and over it: still held, and free as soon as the Tank is stunned out of it.
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), U(squad.Melee, "a", Team.Player, 2f, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var t = sim.GetUnit("t"); var a = sim.GetUnit("a");
            var order = ThenIdle(UnitCommand.UseAction("t", A(t, "grasp_and_impel"), "a"));
            while (sim.Now < 4f && t.Grapple == null) RunTo(sim, sim.Now + 0.025f, order);
            sim.ApplyStun(a, 0.1f, sim.GetUnit("e"), true);
            RunTo(sim, sim.Now + 0.3f, order);
            bool locked = a.HeldById == "t" && a.Phase == UnitPhase.Recovery;
            sim.ApplyStun(t, 1f, sim.GetUnit("e"), true);
            RunTo(sim, sim.Now + 0.1f, u => UnitCommand.Idle(u.Id, 0.02f));
            Check(locked && a.HeldById == null && a.PhaseEndsAt < sim.Now + 0.1f, "Grasp: an ally over its stun is still held, and acts once let go (" + a.Phase + ")");
        }

        // --- Brutebeast: no Charge at someone it can't see, and the rush takes nobody through a wall.
        foreach (bool up in new[] { true, false })
        {
            var wall = new ThinWall { Z = 19f, Up = up };
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Brutebeast, "b", Team.Enemy, 0, 17), Dummy("p", Team.Player, 0, 21) });
            var sim = new BattleSimulation(st, 72, wall, new BoxedPaths());
            var b = sim.GetUnit("b");
            int caught = ChargeBehavior.PlanCharge(sim, b, A(b, "charge"), new Vector3(0, 0, 21)).Caught.Count;
            var cmd = new BrutebeastAI().Decide(sim, b);
            bool charges = cmd != null && cmd.Action != null && cmd.Action.Id == "charge";
            Check(up ? caught == 0 && !charges : caught == 1 && charges, "Brutebeast: target " + (up ? "behind a wall: no Charge" : "in sight: Charge") + " (" + caught + " caught)");
        }

        // --- A unit that stops inside another slides clear of it, at its model's pace, and can be given orders meanwhile.
        {
            var sim = DSim(U(squad.Melee, "m", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f), Dummy("w", Team.Player, 0.2f, 3f));
            var m = sim.GetUnit("m");
            sim.SubmitCommand(UnitCommand.MoveTo("m", new Vector3(0, 0, 9f)));
            bool jumped = false, asked = false, slid = false;
            Vector3 last = m.Position;
            for (int i = 0; i < 400 && sim.Now < 2f; i++)
            {
                var seg = sim.RunUntilDecision(0.025f);
                if (Vector3.Distance(m.Position, last) > 0.35f) jumped = true;
                last = m.Position;
                if (!slid && m.Phase == UnitPhase.Moving && m.Position.z > 1f) { last = m.Position = new Vector3(0, 0, 2.7f); sim.EndMove(m); slid = m.GetState<SettleState>() != null && m.Position == last; }
                if (seg.End == SegmentEnd.DecisionNeeded)
                    foreach (var d in seg.Decisions)
                    {
                        if (d.UnitId == "m" && m.GetState<SettleState>() != null) asked = true;
                        if (d.UnitId != "m" || slid) sim.SubmitCommand(UnitCommand.Idle(d.UnitId, 0.05f));
                    }
            }
            float gap = FlatD(m.Position, sim.GetUnit("w").Position);
            Check(slid && !jumped && asked && gap >= m.BodyRadius + sim.GetUnit("w").BodyRadius, "Stopped inside another unit: it slides clear without a jump (" + gap.ToString("0.00") + "m apart), taking orders meanwhile");
        }

        // --- A held Focus: until the strain is gone; with none, for its seconds. It can be stopped, and is saved with the battle.
        foreach (float strain in new[] { 60f, 0f })
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.Strain = strain;
            var sim = DSim(f, Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            f = sim.GetUnit("f");
            float expect = strain > 0f ? sim.RestSeconds(f) : 5f, done = -1f;
            bool given = false;
            RunTo(sim, 20f, u =>
            {
                if (u.Id != "f") return UnitCommand.Idle(u.Id, 0.1f);
                if (!given) { given = true; return UnitCommand.Rest("f", 5f); }
                if (done < 0f) done = sim.Now;
                return UnitCommand.Idle("f", 1f);
            });
            Check(strain > 0f ? f.Strain <= 0f && done > 1f && done <= expect + 0.15f : Mathf.Abs(done - 5f) < 0.06f,
                "Rest with " + strain + " strain: asked for orders at " + done.ToString("0.00") + "s (expected about " + expect.ToString("0.00") + ")");
        }
        {
            var r = CommandRecord.From(UnitCommand.Rest("f", 5f)).ToCommand(null, null);
            Check(r.UntilRested && r.Stoppable && r.WaitSeconds == 5f, "Rest: kept in a battle's record");
        }
    }
}
