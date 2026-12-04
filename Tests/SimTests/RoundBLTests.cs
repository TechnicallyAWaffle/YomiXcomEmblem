using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBLTests()
    {
        Console.WriteLine("\nRound BL: Temperance (arrival, explosions, executions), map objectives (the Omen, CONVERGE REALITIES)");

        // --- Off unless started; arrives on time; the settings default to on at 60s.
        {
            var spec = new EncounterSpec();
            Check(spec.Temperance.Enabled && Mathf.Abs(spec.Temperance.ArriveAfter - 60f) < 1e-4f, "Temperance: an encounter has it by default, at 60s");
            var sim = DSim(Dummy("p", Team.Player, 0, 0, 5000f), Dummy("e", Team.Enemy, 0, 30f, 5000f));
            RunTo(sim, 1f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!sim.Temperance.Coming && !Ev(sim, EventType.BlastPending).Any(), "Temperance: not in a battle that doesn't start it");
            sim.Temperance.Start(3f);
            float at = sim.Temperance.ArrivesAt;
            RunTo(sim, 4.2f, u => UnitCommand.Idle(u.Id, 0.2f));
            var arrived = FirstEv(sim, EventType.TemperanceArrived, x => true);
            Check(arrived != null && Mathf.Abs(arrived.Value.SimTime - at) < 0.03f && Mathf.Abs(at - 4f) < 0.03f, "Temperance: arrives when its time comes (" + (arrived != null ? arrived.Value.SimTime.ToString("0.00") : "never") + ")");
        }

        // --- Explosions: one a second, near a unit, 9m, 0.75s later; they hit everyone in them for 20 and a 1s stun.
        {
            var p = Dummy("p", Team.Player, 0, 0, 5000f); var e = Dummy("e", Team.Enemy, 0, 1.5f, 5000f);
            var sim = DSim(p, e);
            sim.Temperance.Start(0f);
            RunTo(sim, 5.1f, u => UnitCommand.Idle(u.Id, 0.2f));
            var pend = Ev(sim, EventType.BlastPending).Select(x => (BlastInfo)x.Payload).Where(b => b.ActionId == TemperanceSystem.BlastId).ToList();
            var times = Ev(sim, EventType.BlastPending).Select(x => x.SimTime).ToList();
            bool spaced = times.Count >= 5 && times.Zip(times.Skip(1), (a, b) => b - a).All(d => Mathf.Abs(d - 1f) < 0.03f);
            bool near = pend.All(b => Mathf.Abs(b.Radius - 9f) < 1e-3f && Mathf.Abs(b.At - b.At) < 1e-3f && Mathf.Min(Flat(b.Center, sim.GetUnit("p").Position), Flat(b.Center, sim.GetUnit("e").Position)) <= 10.05f);
            var det = FirstEv(sim, EventType.BlastDetonated, x => true);
            float delay = det != null ? det.Value.SimTime - times[0] : -1f;
            var dmgP = Ev(sim, EventType.Damage).Where(x => x.TargetId == "p" && ((DamageInfo)x.Payload).ActionId == TemperanceSystem.BlastId).ToList();
            var dmgE = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == TemperanceSystem.BlastId).ToList();
            bool stunned = Ev(sim, EventType.Stun).Any(x => x.TargetId == "p" && Mathf.Abs(((StunInfo)x.Payload).Duration - 1f) < 0.05f);
            Check(spaced && near, "Explosions: one a second (" + times.Count + " in 5s), 9m, within 10m of a unit");
            Check(Mathf.Abs(delay - 0.75f) < 0.03f && dmgP.Count > 0 && dmgE.Count > 0 && dmgP.All(x => Mathf.Abs(((DamageInfo)x.Payload).Amount - 20f) < 0.01f) && stunned,
                "Explosions: go off 0.75s later (" + delay.ToString("0.00") + "), 20 damage and a 1s stun to squad and enemies alike (" + dmgP.Count + "/" + dmgE.Count + " hits)");
        }

        // --- They can be dodged: the dodge dashes away from the centre (and is still hit if it doesn't get out).
        {
            var p = Dummy("p", Team.Player, 0, 0, 5000f); p.BaseDodge = 1f;
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 30f, 5000f));
            sim.Temperance.Start(0f);
            RunTo(sim, 1.2f, u => UnitCommand.Idle(u.Id, 0.2f));
            var dodge = FirstEv(sim, EventType.Dodge, x => x.TargetId == "p");
            Check(dodge != null && dodge.Value.ActorId == null && Ev(sim, EventType.Dash).Any(x => x.ActorId == "p"), "Explosions: dodged like a blast (no attacker), a dash out of the way");
        }

        // --- Executions: below the threshold, damage brings the beam; 1s later it dies, healed or not. The threshold climbs 1%/s.
        {
            var p = U(gunner, "p", Team.Player, 0, 0); p.MaxHealth = 100f; p.Health = 100f;
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 30f, 5000f));
            sim.Rules.Temperance.BlastEvery = 999f; sim.Rules.Temperance.BlastDamage = 0f; sim.Rules.Temperance.BlastStun = 0f;   // no explosions in the way
            sim.Temperance.Start(0.5f);
            RunTo(sim, 1f, u => UnitCommand.Idle(u.Id, 0.2f));
            var pu = sim.GetUnit("p");
            pu.Health = 20f;
            sim.DealTickDamage(sim.GetUnit("e"), pu, 1f, null);
            Check(!sim.Temperance.MarkedForExecution(pu), "Execution: 19% after a hit at 15% (+1%/s for 0.5s): no beam (threshold " + sim.Temperance.ExecutionThreshold.ToString("0.000") + ")");
            RunTo(sim, 5f, u => UnitCommand.Idle(u.Id, 0.2f));
            float th = sim.Temperance.ExecutionThreshold;
            sim.DealTickDamage(sim.GetUnit("e"), pu, 1f, null);
            float markedAt = sim.Now;
            Check(Mathf.Abs(th - (0.15f + 0.01f * (sim.Now - sim.Temperance.ArrivesAt))) < 0.002f && sim.Temperance.MarkedForExecution(pu) && FirstEv(sim, EventType.TemperanceExecution, x => x.TargetId == "p") != null,
                "Execution: 4.5s after it arrives the threshold is " + th.ToString("0.000") + ": a hit at 18% brings the beam");
            pu.Health = 100f;   // healed meanwhile: it dies anyway
            RunTo(sim, markedAt + 0.9f, u => UnitCommand.Idle(u.Id, 0.2f));
            bool aliveBefore = pu.IsAlive;
            RunTo(sim, markedAt + 1.1f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(aliveBefore && !pu.IsAlive, "Execution: it lands 1s later and kills, healed or not");
            sim.Temperance.ArrivesAt.ToString();
        }

        // --- Enemies aren't executed; the threshold tops out at all of it.
        {
            var e = U(gunner, "e", Team.Enemy, 0, 30f); e.MaxHealth = e.Health = 100f;
            var sim = DSim(Dummy("p", Team.Player, 0, 0, 5000f), e);
            sim.Rules.Temperance.BlastEvery = 999f;
            sim.Temperance.Start(0f);
            RunTo(sim, 0.2f, u => UnitCommand.Idle(u.Id, 0.2f));
            var eu = sim.GetUnit("e"); eu.Health = 5f;
            sim.DealTickDamage(sim.GetUnit("p"), eu, 1f, null);
            sim.Rules.Temperance.ExecuteGrowth = 1f;
            RunTo(sim, 2f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!sim.Temperance.MarkedForExecution(eu) && eu.IsAlive && Mathf.Abs(sim.Temperance.ExecutionThreshold - 1f) < 1e-4f, "Execution: only the squad's units; the threshold stops at 100%");
        }

        // --- The Omen: can't move, Block, Dash or dodge; CONVERGE REALITIES (10s, UNSTOPPABLE) brings Temperance 5s sooner.
        {
            var o = U(enemies.Omen, "o", Team.Enemy, 0, 10f);
            var sim = DSim(Dummy("p", Team.Player, 0, 0, 5000f), o);
            sim.Rules.Temperance.BlastEvery = 999f;
            sim.Temperance.Start(60f);
            var ou = sim.GetUnit("o");
            var args = new object[] { ou, UnitCommand.MoveTo("o", new Vector3(3f, 0f, 10f)), null };
            bool noMove = !(bool)typeof(BattleSimulation).GetMethod("TryStartCommand", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(sim, args);
            string why = (string)args[2];
            Check(ou.MaxHealth == 75f && ou.MaxStrain == 50f && ou.IsMapObjective && noMove && !ou.Actions.Any(a => a.Id == "block" || a.Id == "dash") && ou.CannotDodge,
                "Omen: 75 health, 50 strain, can't move (" + why + "), no Block or Dash, never dodges");
            bool unstoppable = false;
            RunWithAI(sim, 0.5f, new AIRouter(), u => UnitCommand.Idle(u.Id, 0.2f));
            unstoppable = ou.IsUnstoppable && ou.ActiveAction != null && ou.ActiveAction.Definition.Id == "converge_realities";
            RunWithAI(sim, 20.5f, new AIRouter(), u => UnitCommand.Idle(u.Id, 0.2f));
            var timers = Ev(sim, EventType.TemperanceTimer).Select(x => ((TemperanceInfo)x.Payload).ArrivesAt).ToList();
            Check(unstoppable && timers.Count >= 3 && Mathf.Abs(timers[1] - 55f) < 0.05f && Mathf.Abs(timers[2] - 50f) < 0.05f,
                "Omen: UNSTOPPABLE as it winds up; each 10s cast brings Temperance 5s sooner (" + string.Join(" -> ", timers.Select(t => t.ToString("0.0"))) + ")");
            // An Unravel breaks it.
            float before = sim.Temperance.ArrivesAt;
            RunWithAI(sim, sim.Now + 2f, new AIRouter(), u => UnitCommand.Idle(u.Id, 0.2f));
            sim.UnravelUnit(ou, sim.GetUnit("p"));
            RunWithAI(sim, sim.Now + 9f, new AIRouter(), u => UnitCommand.Idle(u.Id, 0.2f));
            Check(Ev(sim, EventType.Unravel).Any(x => x.TargetId == "o" || x.ActorId == "o") && Mathf.Abs(sim.Temperance.ArrivesAt - before) < 0.05f,
                "Omen: an Unravel breaks CONVERGE REALITIES (Temperance still at " + sim.Temperance.ArrivesAt.ToString("0.0") + ")");
        }

        // --- Once Temperance is here, the Omen stops; and it doesn't count toward victory.
        {
            var o = U(enemies.Omen, "o", Team.Enemy, 0, 10f);
            var e = Dummy("e", Team.Enemy, 5f, 10f, 50f);
            var st = new BattleState(); st.Units.AddRange(new[] { Dummy("p", Team.Player, 0, 0, 5000f), o, e });
            var sim = new BattleSimulation(st, 7, enemyAI: new AIRouter());
            sim.Rules.Temperance.BlastEvery = 999f;
            sim.Temperance.Start(0f);
            RunWithAI(sim, 3f, new AIRouter(), u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "o" && x.SimTime > 0.05f && ((ActionStartedInfo)x.Payload).ActionId == "converge_realities"), "Omen: with Temperance already here it doesn't cast");
            sim.DevKillUnit(sim.GetUnit("e"));
            RunWithAI(sim, 3.3f, new AIRouter(), u => UnitCommand.Idle(u.Id, 0.2f));
            Check(sim.Outcome == BattleOutcome.PlayerVictory && sim.GetUnit("o").IsAlive, "Objectives: the battle is won with only the Omen left (" + sim.Outcome + ")");
        }
    }
}
