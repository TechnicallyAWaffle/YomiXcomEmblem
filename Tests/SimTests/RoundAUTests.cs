using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundAUTests()
    {
        Console.WriteLine("\nRound AU: every ability's dash phases, the popup's numbers, counters before dodges, Monge-Ampère's Perfection (The Infinite)");

        // --- Dashes in abilities go through walls (a wall at z = 2); the universal Dash still stops at it.
        {
            var sim = WallSim(2f, U(squad.Sharpshooter, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var s = sim.GetUnit("s");
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseActionAt("s", A(s, "crippling_pursuit"), new Vector3(0, 0, 5f))));
            Check(s.Position.z > 4.5f, "Crippling Pursuit: through the wall to z " + s.Position.z.ToString("0.0"));
        }
        {
            var sim = WallSim(2f, U(enemies.Brutebeast, "b", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var b = sim.GetUnit("b");
            var charge = b.Actions.First(a => a.BehaviorId == "charge");
            RunTo(sim, 2.5f, ThenIdle(UnitCommand.UseActionAt("b", charge, new Vector3(0, 0, 8f))));
            Check(b.Position.z > 3f, "Charge: with no one in the way, the rush goes through the wall (to z " + b.Position.z.ToString("0.0") + ")");
        }
        {
            var sim = WallSim(2f, U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            RunTo(sim, 1.5f, ThenIdle(UnitCommand.UseActionAt("s", A(sim.GetUnit("s"), "karraerms_hedron"), new Vector3(0, 0, 8f))));
            var h = Makina(sim, "The Hedron");
            Check(h != null && h.Position.z > 4f, "Massacre: The Hedron charges through the wall (to z " + (h != null ? h.Position.z.ToString("0.0") : "-") + ")");
        }
        {
            var sim = WallSim(2f, U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var d = sim.GetUnit("d");
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseActionAt("d", d.DashAction(), new Vector3(0, 0, 4f))));
            Check(d.Position.z < 2f, "The universal Dash still stops at the wall (z " + d.Position.z.ToString("0.0") + ")");
        }

        // --- The ability popup: numbers only, under standard labels (no worded lines).
        {
            var probe = U(squad.Strategist, "x", Team.Player, 0, 0);
            var crash = A(probe, "termouls_monolith").SummonUnit.Actions.First(a => a.Id == "crash_down");
            var tip = new AbilityTip(crash, null);
            ActionBehavior.DescribeNumbers(tip, ActionBehaviors.Get(crash.BehaviorId));
            var labels = tip.Effect.Select(c => c.Key).ToList();
            Check(labels.Contains("Damage") && labels.Contains("Stun Duration") && labels.Contains("Height") && !labels.Contains("Rises") && !labels.Contains("Knocks up"),
                "Popup: Crash Down shows its numbers (" + string.Join(", ", labels) + "), not worded lines");
            var gift = A(probe, "gift_of_thought");
            var gtip = new AbilityTip(gift, null);
            ActionBehavior.DescribeNumbers(gtip, ActionBehaviors.Get(gift.BehaviorId));
            Check(!gtip.Effect.Any(c => c.Key == "Channel"), "Popup: Gift of Thought's worded channel line is gone");
        }

        // --- Counters take priority over dodge.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.5f));
            var d = sim.GetUnit("d"); d.BaseDodge = 1f;   // it would always dodge
            var slash = A(sim.GetUnit("e"), "slash");
            RunTo(sim, 0.56f, Script(UnitCommand.UseAction("d", A(d, "unsigned_rebuttal"), "d")));
            float hp = d.Health;
            sim.StrikeNow(new AttackEffect { Source = sim.GetUnit("e"), TargetId = "d", Definition = slash, IgnoreRange = true });
            Check(!EvAF(sim, EventType.Dodge).Any(x => x.TargetId == "d") && d.HasStatus(StatusIds.Rebuttal) && Mathf.Abs(d.Health - hp) < 0.01f,
                "Parry: with 100% dodge, the hit in its window is parried, not dodged");
        }
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 3f));
            var f = sim.GetUnit("f"); f.BaseDodge = -1f;   // even with Mesmerize's bonus it would never dodge
            var slash = A(sim.GetUnit("e"), "slash");
            RunTo(sim, 0.2f, Script(UnitCommand.UseAction("f", A(f, "mesmerize"), "f")));
            bool stance = f.HasStatus(StatusIds.Mesmerized) && f.EffectiveDodge() < 0.01f;
            float hp = f.Health;
            sim.StrikeNow(new AttackEffect { Source = sim.GetUnit("e"), TargetId = "f", Definition = slash, IgnoreRange = true });
            Check(stance && f.MesmerStrikesLeft == 4 && Mathf.Abs(f.Health - hp) < 0.01f && !EvAF(sim, EventType.Dodge).Any(x => x.TargetId == "f"),
                "Mesmerize: with no dodge at all, the first attack is countered (" + f.MesmerStrikesLeft + " strikes lined up, no damage)");
        }

        // --- Monge-Ampère's Perfection: The Infinite at the point.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0f, 7.15f, 5000f), Dummy("far", Team.Enemy, 6f, 16f, 5000f));
            var s = sim.GetUnit("s"); var e = sim.GetUnit("e");
            var call = A(s, "monge_amperes_perfection");
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseActionAt("s", call, new Vector3(0, 0, 6f))));
            var inf = Makina(sim, "The Infinite");
            float readyAt; s.CooldownReadyAt.TryGetValue("monge_amperes_perfection", out readyAt);
            Check(inf != null && inf.Team == Team.Player && inf.MaxHealth == 25f && inf.MaxStrain == 60f && FlatD(inf.Position, new Vector3(0, 0, 6f)) < 1f
                  && Mathf.Abs(s.Strain - 35f) < 1.5f && readyAt > sim.Now + 14f,
                "Monge-Ampère's Perfection: The Infinite (25 health, 60 strain) at the point; +35 strain, 16s cooldown");
            Check(inf != null && inf.Actions.Any(a => a.Id == "imperfect_apotheosis" && a.InnatePassive) && inf.Actions.Any(a => a.Id == "beckon")
                  && !inf.Actions.Any(a => a.BehaviorId == "block" || a.BehaviorId == "dash") && !sim.AurasOf(inf).Any(),
                "The Infinite: Beckon and Imperfect Apotheosis (always on, no dome), no Block or Dash");
            // Imperfect Apotheosis: the enemy touching it is pulled in, VOIDED, then tossed 4m, hit and stunned.
            RunTo(sim, 0.9f, u => UnitCommand.Idle(u.Id, 0.2f));
            bool gone = sim.IsVoided(e) && FlatD(e.Position, inf.Position) < 1.5f;
            float hp = e.Health;
            RunTo(sim, 1.9f, u => UnitCommand.Idle(u.Id, 0.2f));
            var hit = EvAF(sim, EventType.Damage).Where(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "imperfect_apotheosis").Select(x => (DamageInfo)x.Payload).ToList();
            Check(gone, "Imperfect Apotheosis: the enemy that touches it is pulled in and VOIDED");
            Check(!sim.IsVoided(e) && hit.Count == 1 && Mathf.Abs(hit[0].Amount - 24f) < 0.5f && hit[0].Impact == ImpactType.Heavy && e.Phase == UnitPhase.Stunned,
                "Imperfect Apotheosis: then thrown out for 24 heavy damage, stunned (" + hit.Count + " hits)");
            RunTo(sim, 2.3f, u => UnitCommand.Idle(u.Id, 0.2f));
            float out_ = FlatD(e.Position, inf.Position);
            Check(out_ > 3.5f && out_ < 5.6f && !sim.GetUnit("far").HasStatus(StatusIds.Apotheosis), "Imperfect Apotheosis: tossed about 4m out (" + out_.ToString("0.0") + "m off it); the enemy far off is untouched");

            // Beckon: the enemy far off walks toward The Infinite for 1.5s the next time it can act.
            var far = sim.GetUnit("far");
            float before = FlatD(far.Position, inf.Position);
            var beckon = inf.Actions.First(a => a.Id == "beckon");
            RunTo(sim, sim.Now + 0.45f, ThenIdle(UnitCommand.UseAction(inf.Id, beckon, "far")));
            Check(far.HasStatus(StatusIds.Beckoned) && sim.IsCompelled(far) && far.Phase == UnitPhase.Moving, "Beckon: the enemy is BECKONED and walks toward The Infinite once it can act");
            float t0 = EvAF(sim, EventType.MoveStarted).Where(x => x.ActorId == "far").Select(x => x.SimTime).LastOrDefault();
            RunTo(sim, t0 + 1.6f, u => UnitCommand.Idle(u.Id, 0.2f));
            float end = EvAF(sim, EventType.MoveEnded).Where(x => x.ActorId == "far" && x.SimTime > t0).Select(x => x.SimTime).FirstOrDefault();
            Check(!sim.IsCompelled(far) && !far.HasStatus(StatusIds.Beckoned) && FlatD(far.Position, inf.Position) < before - 2f && Mathf.Abs(end - t0 - 1.5f) < 0.1f,
                "Beckon: it walks for 1.5s (" + (end - t0).ToString("0.00") + "s), " + (before - FlatD(far.Position, inf.Position)).ToString("0.0") + "m closer, then is free");
        }
        {
            var rooted = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0f, 16f, 5000f));
            RunTo(rooted, 0.6f, ThenIdle(UnitCommand.UseActionAt("s", A(rooted.GetUnit("s"), "monge_amperes_perfection"), new Vector3(0, 0, 6f))));
            var re = rooted.GetUnit("e");
            rooted.ApplyStatus(re, new StatusEffect { Id = StatusIds.Immobilized, SourceId = "s", ExpiresAt = 10f, Flags = StatusFlags.Rooted }, rooted.GetUnit("s"));
            rooted.CompelNextAct(re, Makina(rooted, "The Infinite"), 1.5f, null);
            RunTo(rooted, 1.4f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!rooted.IsCompelled(re) && !re.HasStatus(StatusIds.Beckoned), "Beckon: an IMMOBILIZED enemy can't be made to walk (the call is spent)");
        }
    }
}
