using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static Unit Makina(BattleSimulation sim, string name) { return sim.State.Units.FirstOrDefault(u => u.IsMakina && u.DisplayName == name); }

    static void RoundARTests()
    {
        Console.WriteLine("\nRound AR: Scepter retargets, Summation dashes in, the Duelist's new four, Makina (The Monolith, The Hedron)");

        // --- Scepter: each follow-up stage is aimed afresh.
        {
            var s = U(squad.Strategist, "s", Team.Player, 0, 0);
            var sc = A(s, "scepter_of_tyranny");
            var ng = A(s, "scepter_of_neglect"); Check(!sc.IsFollowup && sc.LinkedAbilities.Contains(ng) && ng.RequiresLink && ng.Targeting == TargetType.AnyUnit && !ActionBehaviors.Get("chain_attack").FollowupRetargets(sc), "Scepter: its later stages are linked abilities, each aimed afresh (follow-ups keep re-casting at the last one)");
        }

        // --- Summation: dashes to the target, then marks it.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            RunTo(sim, 0.5f, Script(UnitCommand.UseAction("d", A(d, "summation"), "e")));
            float gap = FlatD(d.Position, e.Position);
            Check(gap < 1.4f && e.Weakpoints.Count == 4 && e.HasStatus(StatusIds.Fated), "Summation: from 5m, the Duelist dashes in (" + gap.ToString("0.0") + "m off) and the enemy has 4 weakpoints and FATED");
        }

        // --- Monostep: a 4m dash and 75% more move speed for 1s.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 15f, 5000f));
            var d = sim.GetUnit("d");
            float baseSpeed = d.EffectiveMoveSpeed();
            RunTo(sim, 0.4f, ThenIdle(UnitCommand.UseActionAt("d", A(d, "monostep"), new Vector3(4f, 0, 0))));
            float fast = d.EffectiveMoveSpeed(), x = d.Position.x;
            RunTo(sim, 1.6f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(Mathf.Abs(x - 4f) < 0.2f && Mathf.Abs(fast / baseSpeed - 1.75f) < 0.01f && Mathf.Abs(d.EffectiveMoveSpeed() - baseSpeed) < 0.01f,
                "Monostep: a " + x.ToString("0.0") + "m dash, then x" + (fast / baseSpeed).ToString("0.00") + " move speed for 1s");
        }

        // --- Impending Demise: FATED for 2s and 2 weakpoints.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 5000f));
            RunTo(sim, 0.35f, ThenIdle(UnitCommand.UseAction("d", A(sim.GetUnit("d"), "impending_demise"), "e")));
            var e = sim.GetUnit("e"); var fated = e.GetStatus(StatusIds.Fated);
            bool hit = EvAF(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "impending_demise");
            Check(hit && fated != null && fated.ExpiresAt - sim.Now > 1.6f && fated.ExpiresAt - sim.Now < 2.05f && e.Weakpoints.Count == 2, "Impending Demise: the hit lands, FATED for 2s and 2 weakpoints");
        }

        // --- A Duet: dash and strike; a weakpoint broken resets its cooldown.
        foreach (var weak in new[] { true, false })
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            if (weak) sim.Weakpoints.Add(e, 1, d.Position - e.Position, 30f);   // on the side the Duelist comes from
            RunTo(sim, 0.9f, ThenIdle(UnitCommand.UseAction("d", A(d, "a_duet"), "e")));
            float readyAt; bool cooling = d.CooldownReadyAt.TryGetValue("a_duet", out readyAt) && readyAt > sim.Now;
            bool struck = EvAF(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "a_duet");
            Check(struck && FlatD(d.Position, e.Position) < 1.4f && cooling != weak,
                "A Duet: dashed in and struck; " + (weak ? "it broke a weakpoint, so its cooldown is reset" : "no weakpoint, so it is on cooldown"));
        }

        // (Clear and Steady: next-ability windup, Round BG.)

        // --- Termoul's Monolith: a Makina dropped onto the point, crashing down on enemies within 5m.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 9f, 5000f));
            var s = sim.GetUnit("s");
            var call = A(s, "termouls_monolith");
            RunTo(sim, 1.1f, ThenIdle(UnitCommand.UseActionAt("s", call, new Vector3(0, 0, 8f))));
            var m = Makina(sim, "The Monolith");
            var hit = EvAF(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "crash_down");
            float readyAt; s.CooldownReadyAt.TryGetValue("termouls_monolith", out readyAt);
            Check(m != null && m.Team == Team.Player && m.PlayerOrdered && FlatD(m.Position, new Vector3(0, 0, 8f)) < 1.5f && hit.Type == EventType.Damage
                  && EvAF(sim, EventType.Stun).Any(x => x.TargetId == "e") && Mathf.Abs(s.Strain - 30f) < 2f && readyAt > sim.Now + 11f,
                "Termoul's Monolith: The Monolith lands on the point and crashes down on the enemy 1m off (stunned); +30 strain, 13s cooldown");
            Check(m != null && !m.Actions.Any(a => a.BehaviorId == "block" || a.BehaviorId == "dash") && m.Actions.Count == 1, "The Monolith: Crash Down only, no Block or Dash");

            // It can't move, only Waits (no Clear Mind), and its strain climbs.
            Vector3 at = m.Position; float strain = m.Strain;
            RunTo(sim, 4.5f, u => u.IsMakina ? (sim.Now < 2f ? UnitCommand.MoveTo(u.Id, u.Position + new Vector3(5, 0, 0)) : UnitCommand.Wait(u.Id, 0.5f)) : UnitCommand.Idle(u.Id, 0.3f));
            Check(FlatD(m.Position, at) < 0.05f && !EvAF(sim, EventType.MoveStarted).Any(x => x.ActorId == m.Id) && !m.HasStatus(StatusIds.ClearMind) && m.Strain > strain + 4f,
                "The Monolith: a move order goes nowhere, Waiting brings no Clear Mind, and its strain climbs (" + strain.ToString("0") + " -> " + m.Strain.ToString("0") + ")");
            m.Strain = m.MaxStrain - 0.5f;
            RunTo(sim, sim.Now + 0.6f, u => u.IsMakina ? UnitCommand.Wait(u.Id, 0.5f) : UnitCommand.Idle(u.Id, 0.3f));
            Check(!m.IsAlive, "The Monolith: it breaks at max strain");
        }

        // --- Crash Down used again: up over the windup, then the crash; struck while up, it falls and nothing lands.
        foreach (var struck in new[] { false, true })
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 6, 6f, 5000f));
            var s = sim.GetUnit("s");
            RunTo(sim, 1.1f, ThenIdle(UnitCommand.UseActionAt("s", A(s, "termouls_monolith"), new Vector3(0, 0, 6f))));
            var m = Makina(sim, "The Monolith");
            RunTo(sim, 3.3f, u => UnitCommand.Idle(u.Id, 0.2f));   // its entrance recovery
            int before = EvAF(sim, EventType.Damage).Count(x => x.TargetId == "e");
            var crash = m.Actions[0];
            RunTo(sim, sim.Now + 0.4f, ThenIdle(UnitCommand.UseActionAt(m.Id, crash, new Vector3(6, 0, 6f))));
            bool up = m.Hovering;
            if (struck) StrikeFrom(sim, "e", m.Id, A(U(squad.Melee, "x", Team.Player, 0, 0), "slash"));
            RunTo(sim, sim.Now + 0.8f, u => UnitCommand.Idle(u.Id, 0.2f));
            int after = EvAF(sim, EventType.Damage).Count(x => x.TargetId == "e");
            if (!struck) Check(up && after == before + 1 && FlatD(m.Position, new Vector3(6, 0, 6f)) < 2f, "Crash Down: The Monolith rises through the windup, then crashes at the point onto the enemy");
            else Check(up && after == before && EvAF(sim, EventType.ActionInterrupted).Any(x => x.ActorId == m.Id), "Crash Down: struck while it is up, it is knocked out of the air and the crash never comes");
        }

        // --- Karraerm's Hedron: appears ahead of the Strategist and charges at once, dragging what it hits.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 4f, 5000f));
            var s = sim.GetUnit("s");
            RunTo(sim, 0.9f, ThenIdle(UnitCommand.UseActionAt("s", A(s, "karraerms_hedron"), new Vector3(0, 0, 8f))));
            var h = Makina(sim, "The Hedron"); var e = sim.GetUnit("e");
            var spawned = EvAF(sim, EventType.UnitSpawned).Select(x => ((SpawnInfo)x.Payload).Unit).FirstOrDefault(u => u.DisplayName == "The Hedron");
            bool hit = EvAF(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "massacre");
            Check(h != null && spawned != null && spawned.Position.z < 2.5f && h.Position.z > 8.5f && hit && e.Position.z > 8.5f && Mathf.Abs(s.Strain - 40f) < 2f && h.Actions.Count == 2,
                "Karraerm's Hedron: The Hedron appears " + (spawned != null ? spawned.Position.z.ToString("0.0") : "?") + "m ahead, charges to " + (h != null ? h.Position.z.ToString("0.0") : "?") + "m and drags the enemy to " + e.Position.z.ToString("0.0") + "m; +40 strain");

            // Omen: up, then a blink to the point; enemies within 7m are pulled in and stunned.
            var sim2 = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 15f, 0f, 5000f));
            RunTo(sim2, 0.9f, ThenIdle(UnitCommand.UseActionAt("s", A(sim2.GetUnit("s"), "karraerms_hedron"), new Vector3(0, 0, 8f))));
            var h2 = Makina(sim2, "The Hedron");
            RunTo(sim2, 3.5f, u => UnitCommand.Idle(u.Id, 0.2f));
            var omen = h2.Actions.First(a => a.Id == "omen");
            RunTo(sim2, sim2.Now + 0.35f, ThenIdle(UnitCommand.UseActionAt(h2.Id, omen, new Vector3(10f, 0, 0))));
            bool rose = h2.Hovering;
            RunTo(sim2, sim2.Now + 0.4f, u => UnitCommand.Idle(u.Id, 0.2f));
            var e2 = sim2.GetUnit("e");
            Check(rose && FlatD(h2.Position, new Vector3(10, 0, 0)) < 1.2f && FlatD(e2.Position, h2.Position) < 2.5f && EvAF(sim2, EventType.Stun).Any(x => x.TargetId == "e"),
                "Omen: The Hedron rises, blinks 10m, and the enemy 5m from there is pulled in to " + FlatD(e2.Position, h2.Position).ToString("0.0") + "m and stunned");
        }

        // --- Conscience Flows Into A Shell: a targeted ability used on a Makina goes on half its cooldown.
        {
            var s0 = U(squad.Strategist, "x", Team.Player, 0, 0);
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            var s = sim.GetUnit("s");
            RunTo(sim, 1.1f, ThenIdle(UnitCommand.UseActionAt("s", A(s, "termouls_monolith"), new Vector3(4f, 0, 4f))));
            var m = Makina(sim, "The Monolith");
            s.Strain = 0f;
            var sup = A(s, "supersede");
            float full = s.ActionStat(sup, ActionStat.Cooldown);
            RunTo(sim, 2.2f, ThenIdle(UnitCommand.UseActionOnTwo("s", sup, m.Id, "e")));   // after the summon's recovery
            float readyAt; s.CooldownReadyAt.TryGetValue("supersede", out readyAt);
            var cast = EvAF(sim, EventType.ActionStarted).First(x => x.ActorId == "s" && ((ActionStartedInfo)x.Payload).ActionId == "supersede");
            float left = readyAt - cast.SimTime;   // the cooldown it went on, from the cast
            Check(s0.Passives.Contains(StrategistPassives.ConscienceFlows) && Mathf.Abs(left - full * 0.5f) < 0.01f,
                "Conscience Flows Into A Shell: the Strategist has it; Supersede on The Monolith goes on " + (full * 0.5f).ToString("0.#") + "s instead of " + full.ToString("0.#") + "s");
        }
    }
}
