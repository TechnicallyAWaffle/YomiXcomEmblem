using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A battle with a wall along z = wallZ that dashes stop at (CrossWall).</summary>
    static BattleSimulation WallSim(float wallZ, params Unit[] units)
    {
        var st = new BattleState(); st.Units.AddRange(units);
        return new BattleSimulation(st, 7, null, new CrossWall(wallZ), new ScriptAI { F = null }) { HoldVictory = true };
    }

    static void RoundASTests()
    {
        Console.WriteLine("\nRound AS: Crash Down knocks up, the Duelist's dashes phase, Schaly's Convextion (The Stellation), Opening Theorem and Conjecture");

        // --- Crash Down: the enemies it stuns are knocked 1.5m into the air.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 9f, 5000f));
            RunTo(sim, 1.6f, ThenIdle(UnitCommand.UseActionAt("s", A(sim.GetUnit("s"), "termouls_monolith"), new Vector3(0, 0, 8f))));
            var lift = EvAF(sim, EventType.Lift).FirstOrDefault(x => x.TargetId == "e");
            float up = lift.Type == EventType.Lift ? ((LiftInfo)lift.Payload).To.y - ((LiftInfo)lift.Payload).From.y : 0f;
            bool fell = EvAF(sim, EventType.Fall).Any(x => x.TargetId == "e");
            Check(Mathf.Abs(up - 1.5f) < 0.05f && fell, "Crash Down: the enemy it crashes onto is knocked " + up.ToString("0.0") + "m into the air, then drops");
        }

        // --- The Duelist's dashes go straight through a wall (at z = 2), like Phantom Strike.
        {
            var sim = WallSim(2f, U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var d = sim.GetUnit("d");
            RunTo(sim, 0.5f, ThenIdle(UnitCommand.UseActionAt("d", A(d, "monostep"), new Vector3(0, 0, 4f))));
            Check(d.Position.z > 3.8f, "Monostep: through the wall to z " + d.Position.z.ToString("0.0"));
        }
        {
            var sim = WallSim(2f, U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var d = sim.GetUnit("d");
            RunTo(sim, 0.8f, ThenIdle(UnitCommand.UseActionAt("d", A(d, "gouge"), new Vector3(0, 0, 5f))));
            Check(d.Position.z > 4.8f, "Gouge: through the wall to z " + d.Position.z.ToString("0.0"));
        }
        {
            var sim = WallSim(2f, U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            RunTo(sim, 1f, ThenIdle(UnitCommand.UseAction("d", A(d, "a_duet"), "e")));
            bool struck = EvAF(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "a_duet");
            Check(d.Position.z > 2f && FlatD(d.Position, e.Position) < 1.4f && struck, "A Duet: through the wall to the enemy behind it (z " + d.Position.z.ToString("0.0") + ") and strikes");
        }

        // --- Schaly's Convextion: The Stellation appears at the point and bursts at once, IMMOBILIZING enemies within 6m.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 4f, 10f, 5000f), Dummy("far", Team.Enemy, 0f, 18f, 5000f));
            var s = sim.GetUnit("s");
            var call = A(s, "schalys_convextion");
            RunTo(sim, 0.65f, ThenIdle(UnitCommand.UseActionAt("s", call, new Vector3(0, 0, 10f))));
            var st = Makina(sim, "The Stellation"); var e = sim.GetUnit("e");
            var imm = e.GetStatus(StatusIds.Immobilized);
            Check(st != null && st.Team == Team.Player && st.MaxHealth == 45f && st.MaxStrain == 30f && FlatD(st.Position, new Vector3(0, 0, 10f)) < 1f
                  && imm != null && e.IsRooted && imm.ExpiresAt - sim.Now < 0.8f && !sim.GetUnit("far").HasStatus(StatusIds.Immobilized),
                "Schaly's Convextion: The Stellation (45 health, 30 strain) appears at the point and bursts, IMMOBILIZING the enemy 4m off for 0.75s (not the one 8m off)");
            // Dereliction: 10 damage a second and 30% slower movement within 6m.
            float hp = e.Health;
            RunTo(sim, sim.Now + 2f, u => UnitCommand.Idle(u.Id, 0.2f));
            float lost = hp - e.Health;
            var der = e.GetStatus(StatusIds.MovementSlowed);
            Check(lost > 17f && lost < 23f && der != null && Mathf.Abs(e.EffectiveMoveSpeed() / e.MoveSpeed - 0.7f) < 0.01f && !sim.GetUnit("far").HasStatus(StatusIds.MovementSlowed)
,
                "Dereliction: the enemy within 6m loses " + lost.ToString("0") + " health over 2s and moves x" + (e.EffectiveMoveSpeed() / e.MoveSpeed).ToString("0.00") + "; the one 8m off is untouched");
            Check(st.Actions.Any(a => a.Id == "dereliction" && a.InnatePassive) && !st.Actions.Any(a => a.BehaviorId == "block" || a.BehaviorId == "dash"), "The Stellation: Outburst and Dereliction (always on), no Block or Dash");

            // Outburst used again: a dash to the point, then the burst there.
            RunTo(sim, sim.Now + 0.3f, u => UnitCommand.Idle(u.Id, 0.2f));
            var far = sim.GetUnit("far");
            var outburst = st.Actions.First(a => a.Id == "outburst");
            RunTo(sim, sim.Now + 0.85f, ThenIdle(UnitCommand.UseActionAt(st.Id, outburst, new Vector3(0, 0, 16f))));
            Check(st.Position.z > 15f && far.HasStatus(StatusIds.Immobilized), "Outburst: The Stellation dashes 6m to z " + st.Position.z.ToString("0.0") + " and its burst IMMOBILIZES the enemy there");
        }

        // --- Opening Theorem: dash in, strike (heavy), then bound up and past; Conjecture opens for a moment.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            var theorem = A(d, "opening_theorem");
            RunTo(sim, 1.1f, ThenIdle(UnitCommand.UseAction("d", theorem, "e")));
            var hit = EvAF(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "opening_theorem");
            var bound = EvAF(sim, EventType.Dash).Where(x => x.ActorId == "d").Select(x => (DashInfo)x.Payload).FirstOrDefault(x => x.Arc > 0f);
            Check(hit.Type == EventType.Damage && ((DamageInfo)hit.Payload).Impact == ImpactType.Heavy && Mathf.Abs(bound.Arc - 2f) < 0.01f && d.Position.z > e.Position.z + 1.5f
                  && Mathf.Abs(FlatD(bound.From, bound.To) - 3f) < 0.3f,
                "Opening Theorem: a heavy strike, then a bound " + FlatD(bound.From, bound.To).ToString("0.0") + "m past the enemy, 2m up (lands at z " + d.Position.z.ToString("0.0") + ")");
            var conj = A(d, "conjecture");
            Check(d.Actions.Contains(conj) && d.HasStatus(StatusIds.ConjectureReady), "Opening Theorem: Conjecture comes with it and is open after it lands");
            float readyAt; d.CooldownReadyAt.TryGetValue("opening_theorem", out readyAt);
            Check(readyAt > sim.Now + 5f, "Opening Theorem: 7s cooldown");
            RunTo(sim, sim.Now + 1.8f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!d.HasStatus(StatusIds.ConjectureReady), "Opening Theorem: Conjecture's window closes after 1.5s");
        }

        // --- Conjecture: through the enemies on the line; each one FATED and slashed once per weakpoint, 0.2s apart.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f), Dummy("w", Team.Enemy, 0.3f, 8.5f, 5000f), Dummy("n", Team.Enemy, -0.3f, 3f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e"); var w = sim.GetUnit("w"); var n = sim.GetUnit("n");
            var conj = A(d, "conjecture");
            string why;
            Check(!sim.CanUse(d, conj, null, out why), "Conjecture: closed until Opening Theorem lands (" + why + ")");
            sim.ApplyStatus(d, new StatusEffect { Id = StatusIds.ConjectureReady, SourceId = d.Id, ExpiresAt = 10f }, d);
            sim.Weakpoints.Add(e, 3, Vector3.forward, 30f);
            sim.Weakpoints.Add(w, 1, Vector3.forward, 30f);
            RunTo(sim, 1.5f, ThenIdle(UnitCommand.UseActionAt("d", conj, new Vector3(0, 0, 9f))));
            var slashes = EvAF(sim, EventType.Damage).Where(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "conjecture").Select(x => x.SimTime).ToList();
            bool spaced = slashes.Count == 3 && Mathf.Abs(slashes[1] - slashes[0] - 0.2f) < 0.02f && Mathf.Abs(slashes[2] - slashes[1] - 0.2f) < 0.02f;
            Check(spaced && e.Weakpoints.Count == 0, "Conjecture: 3 weakpoints, 3 slashes 0.2s apart, each breaking one (" + slashes.Count + " slashes, " + e.Weakpoints.Count + " left)");
            int wHits = EvAF(sim, EventType.Damage).Count(x => x.TargetId == "w" && ((DamageInfo)x.Payload).ActionId == "conjecture");
            int nHits = EvAF(sim, EventType.Damage).Count(x => x.TargetId == "n" && ((DamageInfo)x.Payload).ActionId == "conjecture");
            bool allFated = EvAF(sim, EventType.StatusApplied).Count(x => (string)x.Payload == StatusIds.Fated && (x.TargetId == "e" || x.TargetId == "w" || x.TargetId == "n")) == 3;
            Check(wHits == 1 && nHits == 0 && allFated, "Conjecture: one slash on the enemy with 1 weakpoint, none on the one with none; all three FATED once (" + wHits + ", " + nHits + ")");
            Check(d.Position.z > 8.5f && !d.HasStatus(StatusIds.ConjectureReady), "Conjecture: a 9m dash (to z " + d.Position.z.ToString("0.0") + "), and it spends its opening");
        }
    }
}
