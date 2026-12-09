using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    static void RoundAZTests()
    {
        Console.WriteLine("\nRound AZ: Duelist's Parry and Karranos Sigil, Vindication, Quell The Uproar; Mindmeld, Theory Of Displacement");

        // --- Parry is the Duelist's Block: in its Block slot, no Block, no cooldown; Transcended, instant but 4s.
        {
            var def = squad.Duelist;
            var d0 = U(def, "d", Team.Player, 0, 0);
            Check(def.Universal != null && def.Universal.Id == "unsigned_rebuttal" && !def.Actions.Any(a => a != null && a.Id == "unsigned_rebuttal")
                  && d0.Actions.Count(a => a.Id == "unsigned_rebuttal") == 1 && !d0.Actions.Any(a => a.BehaviorId == "block"),
                "Parry: the Duelist's Block slot holds Unsigned Rebuttal (once), and it has no Block");
            Check(def.Passives.Contains(Passives.KarranosSigil), "Karranos Sigil: the Duelist has it innately");

            var sim = DSim(U(def, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            var d = sim.GetUnit("d"); var parry = A(d, "unsigned_rebuttal");
            RunTo(sim, 1.2f, Script(UnitCommand.UseAction("d", parry, "d")));
            float cd; bool cooling = d.CooldownReadyAt.TryGetValue(parry.Id, out cd) && cd > sim.Now;
            Check(!cooling, "Parry: no cooldown");

            var sim2 = DSim(U(def, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            var d2 = sim2.GetUnit("d");
            RunTo(sim2, 0.06f, Script(UnitCommand.UseAction("d", A(d2, "unsigned_rebuttal"), "d").Transcended(true)));
            bool instant = d2.HasStatus(StatusIds.Parrying);
            float cd2; bool four = d2.CooldownReadyAt.TryGetValue("unsigned_rebuttal", out cd2) && Mathf.Abs(cd2 - 4f) < 0.1f;
            Check(instant && four, "Parry Transcended: parrying at once (no windup), on a 4s cooldown [instant=" + instant + " cd=" + cd2.ToString("0.00") + "]");
        }

        // --- Karranos Sigil: breaking a weakpoint makes NEMESIS (one at a time); +30% damage to it; its attacks are parried.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), U(squad.Melee, "e1", Team.Enemy, 0, 1.5f), Dummy("e2", Team.Enemy, 1.5f, 0, 5000f));
            var d = sim.GetUnit("d"); var e1 = sim.GetUnit("e1"); var e2 = sim.GetUnit("e2");
            e1.MaxHealth = e1.Health = 5000f;
            var blade = A(d, "finite_blade");
            sim.Weakpoints.Add(e1, 1, e1.Position - d.Position, 5f, d);
            int broke = sim.Weakpoints.Break(e1, 1, d);
            var mark = e1.GetStatus(StatusIds.Nemesis);
            Check(broke == 1 && mark != null && mark.SourceId == "d" && Mathf.Abs(mark.ExpiresAt - sim.Now - 5f) < 0.05f, "Karranos Sigil: breaking a weakpoint makes that enemy the Duelist's NEMESIS for 5s");

            float onNemesis = StrikeFrom(sim, "d", "e1", blade).Amount;
            float onOther = StrikeFrom(sim, "d", "e2", blade).Amount;
            Check(onOther > 0f && Mathf.Abs(onNemesis / onOther - 1.3f) < 0.01f, "Karranos Sigil: 30% more damage to the NEMESIS (" + onNemesis.ToString("0.0") + " vs " + onOther.ToString("0.0") + ")");

            d.Strain = 40f;
            float hp = d.Health;
            var hit = StrikeFrom(sim, "e1", "d", A(e1, "slash"));
            Check(hit.Amount < 0.01f && Mathf.Abs(d.Health - hp) < 0.01f && d.Phase != UnitPhase.Stunned && !e1.HasStatus(StatusIds.Nemesis) && d.HasStatus(StatusIds.Rebuttal) && d.Strain < 26f,
                "Karranos Sigil: the NEMESIS's attack is parried (no damage or stun, the parry's strain relief and follow-up) and it is NEMESIS no more [hit=" + hit.Amount + " strain=" + d.Strain.ToString("0") + "]");
            var again = StrikeFrom(sim, "e1", "d", A(e1, "slash"));
            Check(again.Amount > 1f, "Karranos Sigil: its next attack lands as usual");

            sim.Weakpoints.Add(e1, 1, e1.Position - d.Position, 5f, d); sim.Weakpoints.Break(e1, 1, d);
            sim.Weakpoints.Add(e2, 1, e2.Position - d.Position, 5f, d); sim.Weakpoints.Break(e2, 1, d);
            Check(!e1.HasStatus(StatusIds.Nemesis) && e2.HasStatus(StatusIds.Nemesis), "Karranos Sigil: only one NEMESIS: a new one takes it off the last");
        }

        // --- Vindication: HASTE for 0.75s; to the far side of the NEMESIS within 11m, and nowhere without one.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            sim.Weakpoints.Add(e, 1, e.Position - d.Position, 5f, d); sim.Weakpoints.Break(e, 1, d);
            RunTo(sim, 0.16f, Script(UnitCommand.UseAction("d", A(d, "vindication"), "d")));
            var haste = d.GetStatus(StatusIds.Hastened);
            Check(d.Position.z > 6.5f && Mathf.Abs(d.Position.x) < 0.3f, "Vindication: blinks to the far side of its NEMESIS (" + d.Position + ")");
            Check(haste != null && Mathf.Abs(d.EffectiveActionSpeed() - 2f) < 0.01f, "Vindication: HASTE, twice the action speed");
            RunTo(sim, 1.0f, u => UnitCommand.Wait(u.Id, 0.2f));
            Check(!d.HasStatus(StatusIds.Hastened), "Vindication: the HASTE is over after 0.75s");

            var sim2 = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var d2 = sim2.GetUnit("d");
            RunTo(sim2, 0.16f, Script(UnitCommand.UseAction("d", A(d2, "vindication"), "d")));
            Check(d2.Position.magnitude < 0.05f && d2.HasStatus(StatusIds.Hastened), "Vindication: no NEMESIS, no blink (HASTE all the same)");

            var sim3 = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 14f, 5000f));
            var d3 = sim3.GetUnit("d"); var e3 = sim3.GetUnit("e");
            sim3.Weakpoints.Add(e3, 1, e3.Position - d3.Position, 5f, d3); sim3.Weakpoints.Break(e3, 1, d3);
            RunTo(sim3, 0.16f, Script(UnitCommand.UseAction("d", A(d3, "vindication"), "d")));
            Check(d3.Position.magnitude < 0.05f, "Vindication: a NEMESIS beyond 11m is out of reach");
        }

        // --- Quell The Uproar: QUELLED (75% slower walking) and pushed 7m, except the NEMESIS (slowed, not pushed).
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("n", Team.Enemy, 3f, 0, 5000f), Dummy("o", Team.Enemy, 0, 3f, 5000f), Dummy("far", Team.Enemy, 0, -12f, 5000f));
            var d = sim.GetUnit("d"); var n = sim.GetUnit("n"); var o = sim.GetUnit("o"); var far = sim.GetUnit("far");
            sim.Weakpoints.Add(n, 1, n.Position - d.Position, 5f, d); sim.Weakpoints.Break(n, 1, d);
            float speed = o.EffectiveMoveSpeed();
            RunTo(sim, 0.9f, Script(UnitCommand.UseAction("d", A(d, "quell_the_uproar"), "d")));
            Check(o.HasStatus(StatusIds.MovementSlowed) && n.HasStatus(StatusIds.MovementSlowed) && Mathf.Abs(o.EffectiveMoveSpeed() - speed * 0.25f) < 0.01f && !far.HasStatus(StatusIds.MovementSlowed),
                "Quell The Uproar: enemies within 6m are QUELLED (a quarter of their speed); one farther off is not");
            Check(o.Position.z > 9.5f && Mathf.Abs(n.Position.x - 3f) < 0.05f, "Quell The Uproar: pushed 7m away, but the NEMESIS stays put (" + o.Position.z.ToString("0.0") + ", " + n.Position.x.ToString("0.0") + ")");
        }

        // --- Mindmeld: an ally's debuffs (statuses enemies put on it) are gone, its own are not, and its recovery ends.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "a", Team.Player, 3f, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            var s = sim.GetUnit("s"); var ally = sim.GetUnit("a"); var e = sim.GetUnit("e");
            sim.ApplyStatus(ally, new StatusEffect { Id = StatusIds.Marked, SourceId = "e", ExpiresAt = 50f }, e);
            sim.ApplyStatus(ally, new StatusEffect { Id = StatusIds.Hastened, SourceId = "a", ExpiresAt = 50f }, ally);
            sim.StunUnit(ally, 0.4f, e);
            bool stunned = ally.Phase == UnitPhase.Stunned;
            RunTo(sim, 0.2f, Script(UnitCommand.UseAction("s", A(s, "mindmeld"), "a"), UnitCommand.Wait("a", 0.2f)));
            Check(stunned && !ally.HasStatus(StatusIds.Marked) && ally.HasStatus(StatusIds.Hastened) && ally.Phase == UnitPhase.Stunned,
                "Mindmeld: the enemy's debuff is gone; the ally's own status and the stun are not [marked=" + ally.HasStatus(StatusIds.Marked) + " phase=" + ally.Phase + "]");

            var sim2 = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "a", Team.Player, 3f, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            var s2 = sim2.GetUnit("s"); var a2 = sim2.GetUnit("a");
            // The ally waits 2s (a recovery) as the Strategist casts.
            RunTo(sim2, 0.16f, Script(UnitCommand.UseAction("s", A(s2, "mindmeld"), "a"), UnitCommand.Wait("a", 2f)));
            Check(a2.Phase != UnitPhase.Recovery || a2.PhaseEndsAt <= 0.35f, "Mindmeld: the ally's recovery (a 2s wait) ends at once [phase=" + a2.Phase + " ends=" + a2.PhaseEndsAt.ToString("0.00") + "]");
        }

        // --- Theory Of Displacement: two picked units pulled toward each other (each up to 6m); Transcended, apart.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("a", Team.Enemy, -6f, 8f, 5000f), Dummy("b", Team.Enemy, 6f, 8f, 5000f));
            var s = sim.GetUnit("s");
            var tod = A(s, "theory_of_displacement");
            RunTo(sim, 0.8f, Script(UnitCommand.UseActionOnTwo("s", tod, "a", "b")));
            var a = sim.GetUnit("a"); var b = sim.GetUnit("b");
            float gap = b.Position.x - a.Position.x;
            Check(gap < 1.3f && gap > a.BodyRadius + b.BodyRadius - 0.01f && Mathf.Abs(a.Position.x + b.Position.x) < 0.1f,
                "Theory Of Displacement: 12m apart, each pulled up to 6m: they meet in the middle (gap " + gap.ToString("0.00") + ")");

            var sim2 = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("a", Team.Enemy, -2f, 8f, 5000f), Dummy("b", Team.Enemy, 2f, 8f, 5000f));
            var s2 = sim2.GetUnit("s"); float strain = s2.Strain;
            RunTo(sim2, 0.8f, Script(UnitCommand.UseActionOnTwo("s", A(s2, "theory_of_displacement"), "a", "b").Transcended(true)));
            var a2 = sim2.GetUnit("a"); var b2 = sim2.GetUnit("b");
            Check(Mathf.Abs(a2.Position.x + 8f) < 0.1f && Mathf.Abs(b2.Position.x - 8f) < 0.1f, "Theory Of Displacement Transcended: 6m away from each other (" + a2.Position.x.ToString("0.0") + ", " + b2.Position.x.ToString("0.0") + ")");
            Check(s2.Strain >= strain + 4.9f, "Theory Of Displacement Transcended: costs 5 strain more (" + (s2.Strain - strain).ToString("0.0") + ")");
        }
    }
}
