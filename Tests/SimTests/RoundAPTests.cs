using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundAPTests()
    {
        Console.WriteLine("\nRound AP: the Strategist and the Duelist");

        // --- The classes themselves.
        {
            var s = squad.Strategist; var d = squad.Duelist;
            bool moved = s.Actions.Any(a => a.Id == "madness") && s.Actions.Any(a => a.Id == "wrinkles_of_reality") && !squad.Paradigm.Actions.Any(a => a.Id == "madness" || a.Id == "wrinkles_of_reality");
            Check(s.MaxHealth == 90f && s.MaxStrain == 75f && s.MoveSpeed == 4f && s.BasicAttack.Id == "scepter_of_tyranny" && s.Actions.Count == 17 && moved,
                "Strategist: 90 health, 75 strain, 4 m/s, Scepter Of Tyranny and 17 abilities (Mindmeld ... Obstruction); Madness and Wrinkles Of Reality moved over from the Paradigm User");
            Check(d.MaxHealth == 75f && d.MaxStrain == 75f && d.MoveSpeed == 8f && d.BasicAttack.Id == "finite_blade" && d.Actions.Count == 17, "Duelist: 75 health, 75 strain, 8 m/s, Finite Blade and 17 abilities (Unsigned Rebuttal is its Block now; Vindication, Quell The Uproar)");
        }

        // --- Scepter Of Tyranny: three linked abilities: blink to a picked point, then haste and weakpoints, then MADNESS.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("t", Team.Enemy, 0, 6f, 5000f), Dummy("far", Team.Enemy, 20, 20, 5000f));
            var s = sim.GetUnit("s"); var t = sim.GetUnit("t"); var scepter = A(s, "scepter_of_tyranny");
            var neglect = A(s, "scepter_of_neglect"); var insanity = A(s, "scepter_of_insanity");
            var behavior = ActionBehaviors.Get(scepter.BehaviorId);
            bool picksFirst = behavior.PicksDestination(sim, s, scepter) && !scepter.IsCharge && !scepter.IsFollowup && !behavior.PicksDestination(sim, s, neglect);
            RunTo(sim, 0.7f, ThenIdle(UnitCommand.UseActionOn("s", scepter, "t", new Vector3(3f, 0, 6f))));
            Check(picksFirst && FlatD(t.Position, new Vector3(3f, 0, 6f)) < 0.05f && sim.LinkedOpenFor(s, neglect) && t.Weakpoints.Count == 0,
                "Scepter, first: the target is blinked to the picked point 3m off; Scepter of Neglect is open (no point to pick)");

            RunTo(sim, 1.4f, ThenIdle(UnitCommand.UseAction("s", neglect, "t")));
            Check(t.HasStatus(StatusIds.Hastened) && Mathf.Abs(t.EffectiveActionSpeed() - 1.5f) < 0.01f && t.Weakpoints.Count == 2 && FlatD(t.Position, new Vector3(3f, 0, 6f)) < 0.05f && sim.LinkedOpenFor(s, insanity),
                "Scepter of Neglect: x" + t.EffectiveActionSpeed().ToString("0.0") + " action speed and " + t.Weakpoints.Count + " weakpoints, no blink; Insanity open");

            float fc = behavior.Param(insanity, "final_cooldown");
            RunTo(sim, 2.0f, ThenIdle(UnitCommand.UseAction("s", insanity, "t")));
            float readyAt; bool cooling = s.CooldownReadyAt.TryGetValue(scepter.Id, out readyAt) && readyAt > sim.Now + fc - 0.5f && readyAt < sim.Now + fc + 0.05f;
            var mad = t.GetStatus(StatusIds.Madness);
            Check(mad != null && t.IsMaddened && mad.ExpiresAt > sim.Now + 1.5f && mad.ExpiresAt < sim.Now + 2.05f && cooling && s.LinkedOpen.Count == 0,
                "Scepter of Insanity: MADNESS on the target for 2s, Scepter of Tyranny on cooldown for " + fc + "s, nothing left open");

            // A linked stage has no time limit: still open long after, until another ability is used.
            var sim2 = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("t", Team.Enemy, 0, 6f, 5000f));
            var s2 = sim2.GetUnit("s"); var neglect2 = A(s2, "scepter_of_neglect");
            RunTo(sim2, 0.7f, ThenIdle(UnitCommand.UseActionOn("s", A(s2, "scepter_of_tyranny"), "t", new Vector3(2f, 0, 6f))));
            RunTo(sim2, 3.2f, u => UnitCommand.Wait(u.Id, 0.3f));   // Focusing
            bool still = sim2.LinkedOpenFor(s2, neglect2);
            RunTo(sim2, 4f, ThenIdle(UnitCommand.UseAction("s", A(s2, "spatial_chrysalis"), "t")));
            Check(still && !sim2.LinkedOpenFor(s2, neglect2), "Scepter: Neglect stays open through 2.5s of Focus, and closes once another ability is used");
        }

        // --- Spatial Chrysalis: VOIDED while channeled; back, stunned, when the channel breaks.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 6f), Dummy("far", Team.Enemy, 20, 20, 5000f));
            var s = sim.GetUnit("s"); var e = sim.GetUnit("e");
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", A(s, "spatial_chrysalis"), "e")));
            bool held = sim.IsVoided(e) && s.Phase == UnitPhase.Channeling;
            StrikeFrom(sim, "far", "s", A(U(squad.Melee, "x", Team.Player, 0, 0), "slash"));   // damage on the channeler breaks it
            sim.RunUntilDecision(0.1f);
            Check(held && !sim.IsVoided(e) && e.Phase == UnitPhase.Stunned, "Spatial Chrysalis: the target is VOIDED while it is channeled; the channel broken, it is back and stunned");

            var sim2 = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 6f));
            RunTo(sim2, 3.6f, Script(UnitCommand.UseAction("s", A(sim2.GetUnit("s"), "spatial_chrysalis"), "e")));
            Check(!sim2.IsVoided(sim2.GetUnit("e")) && EvAF(sim2, EventType.StatusApplied).Any(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Voided), "Spatial Chrysalis: it ends by itself after 3s");
        }

        // --- Cross Beyond Thresholds: a long blink; damage sends it back; left alone it stays.
        {
            Func<bool, float[]> run = hurt =>
            {
                var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, -20f, 5000f));
                var s = sim.GetUnit("s");
                RunTo(sim, 0.6f, Script(UnitCommand.UseActionAt("s", A(s, "cross_beyond_thresholds"), new Vector3(0, 0, 20f))));
                float there = FlatD(s.Position, new Vector3(0, 0, 20f)), fast = s.EffectiveActionSpeed();
                if (hurt) StrikeFrom(sim, "e", "s", A(U(squad.Melee, "x", Team.Player, 0, 0), "slash"));
                RunTo(sim, 5.5f, u => UnitCommand.Wait(u.Id, 0.3f));
                return new[] { there, fast, FlatD(s.Position, Vector3.zero), s.HasStatus(StatusIds.BeyondThresholds) ? 1f : 0f };
            };
            var hit = run(true); var calm = run(false);
            Check(hit[0] < 0.6f && Mathf.Abs(hit[1] - 1.5f) < 0.01f && hit[2] < 0.6f && hit[3] == 0f, "Cross Beyond Thresholds: a 20m blink at x1.5 action speed; damage sends it back to where it stood");
            Check(calm[2] > 19f && calm[3] == 0f, "Left alone, it stays where it blinked once the 4s are up");
        }

        // --- Stride In Unison: nearby allies come along in formation; enemies only when Transcended.
        {
            Func<bool, Vector3[]> run = transcend =>
            {
                var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "near", Team.Player, 2, 1), U(squad.Tank, "off", Team.Player, 9, 0), Dummy("e", Team.Enemy, -2, 0, 5000f));
                var s = sim.GetUnit("s"); s.Strain = 0f;
                RunTo(sim, 1f, Script(UnitCommand.UseActionAt("s", A(s, "stride_in_unison"), new Vector3(0, 0, 12f)).Transcended(transcend)));
                return new[] { s.Position, sim.GetUnit("near").Position, sim.GetUnit("off").Position, sim.GetUnit("e").Position };
            };
            var plain = run(false); var all = run(true);
            Check(FlatD(plain[0], new Vector3(0, 0, 12)) < 0.3f && FlatD(plain[1], new Vector3(2, 0, 13)) < 0.3f && FlatD(plain[2], new Vector3(9, 0, 0)) < 0.01f && FlatD(plain[3], new Vector3(-2, 0, 0)) < 0.01f,
                "Stride In Unison: the ally 2m off comes along, in its place; the one 9m off and the enemy stay");
            Check(FlatD(all[3], new Vector3(-2, 0, 12)) < 0.3f, "Transcended: the enemy beside it comes too");
        }

        // --- Supersede: two units trade places; the enemy gets a weakpoint, the ally a burst of speed.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, 4, 0), Dummy("e", Team.Enemy, 0, 8f, 5000f));
            var s = sim.GetUnit("s");
            RunTo(sim, 0.5f, Script(UnitCommand.UseActionOnTwo("s", A(s, "supersede"), "f", "e")));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            Check(FlatD(f.Position, new Vector3(0, 0, 8)) < 0.05f && FlatD(e.Position, new Vector3(4, 0, 0)) < 0.05f && e.Weakpoints.Count == 1 && f.HasStatus(StatusIds.Hastened) && !e.HasStatus(StatusIds.Hastened) && f.Weakpoints.Count == 0,
                "Supersede: the Fighter and the enemy trade places; the enemy has 1 weakpoint, the Fighter is HASTENED");
        }

        // --- Finite Blade opens a weakpoint; Gouge dashes through and breaks one from any side.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 5000f), Dummy("e2", Team.Enemy, 0, 3.2f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            RunTo(sim, 0.45f, Script(UnitCommand.UseAction("d", A(d, "finite_blade"), "e")));
            bool opened = e.Weakpoints.Count == 1 && sim.Weakpoints.Facing(e, d.Position) == null;   // on the far side: the blade can't reach it from here
            Vector3 from = d.Position;
            RunTo(sim, 1.6f, Script(UnitCommand.UseActionAt("d", A(d, "gouge"), new Vector3(0, 0, 9f))));
            var hits = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "d" && ((DamageInfo)x.Payload).ActionId == "gouge").ToList();
            bool brokeOne = hits.Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).WeakpointsBroken == 1) && e.Weakpoints.Count == 0;
            Check(opened, "Finite Blade: 1 weakpoint on its target, on the far side");
            Check(hits.Select(x => x.TargetId).Distinct().Count() == 2 && brokeOne && Mathf.Abs(FlatD(d.Position, from) - 5f) < 0.6f, "Gouge: a " + FlatD(d.Position, from).ToString("0.0") + "m dash through both enemies, breaking the first one's weakpoint from the wrong side");
        }

        // --- Sever: linked to itself, each use in a row hits 25% harder and costs 25% more.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 50000f));
            var d = sim.GetUnit("d"); var sev = A(d, "recursive_severance");
            var costs = new List<float>();
            RunTo(sim, 2.6f, u =>
            {
                if (u.Id != "d") return UnitCommand.Wait(u.Id, 0.5f);
                if (costs.Count >= 3) return UnitCommand.Wait("d", 0.2f);
                costs.Add(sim.StrainCostOf(u, sev, "e"));
                return UnitCommand.UseAction("d", sev, "e");
            });
            var dmg = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "d").Select(x => { var i = (DamageInfo)x.Payload; return i.Amount + i.BlockedAmount; }).ToList();
            bool grows = dmg.Count == 3 && Mathf.Abs(dmg[1] / dmg[0] - 1.25f) < 0.01f && Mathf.Abs(dmg[2] / dmg[0] - 1.5f) < 0.01f;
            bool pricier = costs.Count == 3 && Mathf.Abs(costs[0] - 5f) < 0.01f && Mathf.Abs(costs[1] - 6.25f) < 0.01f && Mathf.Abs(costs[2] - 7.5f) < 0.01f;
            Check(grows && pricier, "Recursive Severance: damage x1, x1.25, x1.5 and strain " + string.Join(", ", costs.Select(c => c.ToString("0.##"))) + " over three in a row");
        }

        // --- Graze The Precipice: a dash, every other cooldown over, 4 weakpoints on the Duelist.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            var d = sim.GetUnit("d");
            d.CooldownReadyAt["gouge"] = 50f; d.CooldownReadyAt["incoherency"] = 50f;
            RunTo(sim, 0.45f, Script(UnitCommand.UseActionAt("d", A(d, "graze_the_precipice"), new Vector3(7, 0, 0))));
            bool ready = d.CooldownReadyAt["gouge"] <= sim.Now && d.CooldownReadyAt["incoherency"] <= sim.Now;
            float own; bool onCooldown = d.CooldownReadyAt.TryGetValue("graze_the_precipice", out own) && own > sim.Now + 5f;
            Check(Mathf.Abs(d.Position.x - 7f) < 0.3f && ready && onCooldown && d.Weakpoints.Count == 4, "Graze The Precipice: a 7m dash, the other cooldowns over (its own running), 4 weakpoints on the Duelist [x=" + d.Position.x.ToString("0.0") + " ready=" + ready + " own=" + onCooldown + " wp=" + d.Weakpoints.Count + "]");
        }

        // --- Unsigned Rebuttal: a hit in the window is parried; then a follow-up with no windup.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.5f));
            var d = sim.GetUnit("d"); var parry = A(d, "unsigned_rebuttal"); var slash = A(sim.GetUnit("e"), "slash");
            d.Strain = 40f;
            RunTo(sim, 0.56f, Script(UnitCommand.UseAction("d", parry, "d")));
            bool window = d.HasStatus(StatusIds.Parrying) && d.Phase == UnitPhase.Recovery;
            float hp = d.Health;
            var hit = StrikeFrom(sim, "e", "d", slash);
            bool parried = hit.Amount < 0.01f && Mathf.Abs(d.Health - hp) < 0.01f && d.Phase != UnitPhase.Stunned && d.Strain > 19f && d.Strain < 25.5f && d.HasStatus(StatusIds.Rebuttal);
            bool free = d.Phase == UnitPhase.Ready || sim.Now >= d.PhaseEndsAt - 1e-3f;
            float windup = sim.WindupOf(d, parry); string why;
            bool again = sim.CanUse(d, parry, d, out why);
            Check(window && parried && free, "Unsigned Rebuttal: the hit in its window does nothing, 15 strain is shed (" + d.Strain.ToString("0") + " left of 40) and the recovery is gone [window=" + window + " parried=" + parried + " free=" + free + " hit=" + hit.Amount + " phase=" + d.Phase + " reb=" + d.HasStatus(StatusIds.Rebuttal) + "]");
            Check(windup == 0f && again, "Its follow-up has no windup and ignores the cooldown" + (again ? "" : " (" + why + ")"));

            var sim2 = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.5f));
            var d2 = sim2.GetUnit("d");
            RunTo(sim2, 0.95f, Script(UnitCommand.UseAction("d", A(d2, "unsigned_rebuttal"), "d")));
            var late = StrikeFrom(sim2, "e", "d", slash);
            Check(late.Amount > 1f && !d2.HasStatus(StatusIds.Rebuttal), "A hit after the 0.25s window lands as usual");
        }

        // --- Summation: 4 weakpoints for 3s and FATED (its dash in: RoundARTests).
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            RunTo(sim, 0.5f, Script(UnitCommand.UseAction("d", A(d, "summation"), "e")));
            bool marked = e.Weakpoints.Count == 4 && e.HasStatus(StatusIds.Fated) && e.Weakpoints.All(w => w.ExpiresAt > sim.Now + 2f);
            RunTo(sim, 2.6f, u => UnitCommand.Wait(u.Id, 0.3f));
            bool still = e.Weakpoints.Count == 4;
            RunTo(sim, 3.6f, u => UnitCommand.Wait(u.Id, 0.3f));
            Check(marked && still && e.Weakpoints.Count == 0, "Summation: 4 weakpoints for 3s and FATED on the enemy");
        }
    }
}
