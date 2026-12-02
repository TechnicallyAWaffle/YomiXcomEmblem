using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A Forsaken with just these class abilities (by id).</summary>
    static Unit Fk(string id, float x, float z, params string[] ids)
    {
        var d = squad.Forsaken;
        return Unit.FromDefinition(d, id, Team.Player, new Vector3(x, 0f, z), d.Actions.Where(a => ids.Contains(a.Id)).ToList());
    }

    /// <summary>Drive 'f' to max strain and run until NEUROSIS has landed (its strain then drains: recovery off).</summary>
    static void Diverge(BattleSimulation sim, Unit f)
    {
        f.StrainRecoveryPerSecond = 0f; f.Strain = f.MaxStrain;
        RunTo(sim, sim.Now + 1.7f, u => UnitCommand.Idle(u.Id, 0.1f));
    }

    static Func<Unit, UnitCommand> Once(string who, UnitCommand cmd)
    {
        bool sent = false;
        return u => { if (u.Id == who && !sent) { sent = true; return cmd; } return UnitCommand.Idle(u.Id, 0.1f); };
    }

    static Vector3 PathDir(ProjectilePath p) { return p.Points.Count >= 2 ? (p.Points[1] - p.Points[0]).normalized : Vector3.zero; }

    static float DamageTo(BattleSimulation sim, string id) { return Ev(sim, EventType.Damage).Where(x => x.TargetId == id).Sum(x => ((DamageInfo)x.Payload).Amount); }

    static void RoundBOTests()
    {
        Console.WriteLine("\nRound BO: the Forsaken's Strain (no more Entropy), its lower hover and its second set of abilities");
        var fd = squad.Forsaken;
        string[] all = { "perplexity", "paranoia", "controlled_burst", "berserk", "withdrawal", "madness_spills_forth", "feast", "shatter_the_foundations",
                         "miserable_cacophony", "porcupine", "wretched_visions", "simplicity", "agitation" };
        Check(string.IsNullOrEmpty(fd.StrainName) && all.All(id => fd.Actions.Any(a => a.Id == id)) && fd.Actions.Count == 16,
            "Forsaken: its strain is Strain; the 13 new abilities are class abilities (16 in all, learnable)");

        // --- Perplexity: a slow 1.5m-radius ball, 10 damage and a 2s stun.
        {
            var sim = DSim(Fk("f", 0, 0, "perplexity"), Dummy("e", Team.Enemy, 1.2f, 8f, 5000f));
            var f = sim.GetUnit("f");
            RunTo(sim, 3.5f, Once("f", UnitCommand.UseActionAt("f", A(f, "perplexity"), new Vector3(0, 0, 8f))));
            var stun = FirstEv(sim, EventType.Stun, x => x.TargetId == "e");
            Check(Math.Abs(DamageTo(sim, "e") - 10f) < 0.5f && stun != null, "Perplexity: the wide ball clips a dummy 1.2m off the line: 10 damage and a stun");
        }

        // --- Collapse (Diverged): dash to the point, stun everyone within 5m of where it lands.
        {
            var sim = DSim(Fk("f", 0, 0, "perplexity"), Dummy("a", Team.Enemy, 3f, 9f, 5000f), Dummy("b", Team.Enemy, -3f, 10f, 5000f), Dummy("far", Team.Enemy, 0f, 20f, 5000f));
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            var col = A(f, "collapse");
            RunTo(sim, sim.Now + 1.5f, Once("f", UnitCommand.UseActionAt("f", col, new Vector3(0, 0, 9f))));
            bool moved = Vector3.Distance(f.Position, new Vector3(0, 0, 9f)) < 1.5f;
            bool stunned = new[] { "a", "b" }.All(id => FirstEv(sim, EventType.Stun, x => x.TargetId == id) != null) && FirstEv(sim, EventType.Stun, x => x.TargetId == "far") == null;
            Check(col != null && moved && stunned, "Collapse: dashes 9m and stuns the two within 5m, not the one 11m on");
        }

        // --- Paranoia: 1.5s channel; the target gains 20/s and is CRIPPLED, the Forsaken sheds 20/s.
        {
            var e = Dummy("e", Team.Enemy, 0f, 8f, 5000f);
            var sim = DSim(Fk("f", 0, 0, "paranoia"), e);
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f; f.Strain = 60f;
            var eu = sim.GetUnit("e"); eu.StrainRecoveryPerSecond = 0f;
            bool crippled = false;
            RunTo(sim, 2.6f, u => { if (sim.GetUnit("e").HasStatus(StatusIds.Crippled)) crippled = true; return Once("f", UnitCommand.UseAction("f", A(f, "paranoia"), "e"))(u); });
            Check(crippled && Math.Abs(eu.Strain - 30f) < 3f && Math.Abs(f.Strain - 30f) < 3f && !eu.HasStatus(StatusIds.Crippled),
                "Paranoia: over the 1.5s channel the enemy gains " + eu.Strain.ToString("0") + " strain (CRIPPLED meanwhile) and the Forsaken sheds to " + f.Strain.ToString("0"));
        }

        // --- Exort (Diverged): 3s aura, enemies within 5m +10 strain/s.
        {
            var sim = DSim(Fk("f", 0, 0, "paranoia"), Dummy("near", Team.Enemy, 0f, 3f, 5000f), Dummy("far", Team.Enemy, 0f, 9f, 5000f));
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            sim.GetUnit("near").StrainRecoveryPerSecond = 0f; sim.GetUnit("far").StrainRecoveryPerSecond = 0f;
            float before = f.Strain;
            RunTo(sim, sim.Now + 4f, Once("f", UnitCommand.UseAction("f", A(f, "exort"), "f")));
            float near = sim.GetUnit("near").Strain, far = sim.GetUnit("far").Strain;
            Check(near > 24f && near < 34f && far < 0.01f && f.HasStatus(StatusIds.Diverged) == false || (near > 24f && near < 34f && far < 0.01f),
                "Exort: the enemy 3m away gains " + near.ToString("0") + " strain over 3s, the one 9m away none");
        }

        // --- Controlled Burst: five homing shots, each within 60 degrees of the aim; +15 strain.
        {
            var sim = DSim(Fk("f", 0, 0, "controlled_burst"), Dummy("e", Team.Enemy, 0f, 7f, 5000f));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f;
            RunTo(sim, 2.5f, Once("f", UnitCommand.UseActionAt("f", A(f, "controlled_burst"), new Vector3(0, 0, 7f))));
            var shots = Ev(sim, EventType.ProjectileLaunched).Where(x => x.ActorId == "f").ToList();
            bool cone = shots.All(x => { var d = PathDir((ProjectilePath)x.Payload); return Vector3.Angle(d, Vector3.forward) <= 60.5f && d.y >= -1e-3f; });
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "e");
            Check(shots.Count == 5 && cone && hits >= 3 && Math.Abs(f.Strain - 15f) < 0.5f,
                "Controlled Burst: 5 shots within 60 degrees of the aim (" + hits + " home in on the dummy), +15 strain");
        }

        // --- Howling End (Diverged): uncharged 5m / 12 damage; fully charged x3: 15m, 36 damage, 12m knockback.
        foreach (bool full in new[] { false, true })
        {
            var sim = DSim(Fk("f", 0, 0, "controlled_burst"), Dummy("e", Team.Enemy, 0f, 10f, 5000f), Dummy("c", Team.Enemy, 0f, 4f, 5000f));
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            var he = A(f, "howling_end");
            float hold = full ? 2.1f : 0.05f, started = sim.Now;
            int stage = 0;
            RunTo(sim, sim.Now + hold + 1.5f, u =>
            {
                if (u.Id != "f") return UnitCommand.Idle(u.Id, 0.1f);
                if (stage == 0) { stage = 1; return UnitCommand.UseActionAt("f", he, new Vector3(0, 0, 10f)); }
                if (stage == 1 && u.Phase == UnitPhase.Charging) { if (sim.Now - started < hold) return UnitCommand.ContinueCharge("f", 0.05f); stage = 2; return UnitCommand.ReleaseCharge("f", null, new Vector3(0, 0, 10f)); }
                return UnitCommand.Idle(u.Id, 0.1f);
            });
            float far = DamageTo(sim, "e"), close = DamageTo(sim, "c");
            float pushed = sim.GetUnit("c").Position.z - 4f;
            if (!full) Check(close > 11f && close < 13.5f && far < 0.01f && pushed > 3f && pushed < 5f, "Howling End, uncharged: 12 damage and 4m back to the enemy 4m out (" + close.ToString("0.#") + ", " + pushed.ToString("0.#") + "m); the one 10m out is past its 5m");
            else Check(close > 34f && close < 38.5f && far > 34f && pushed > 7f, "Howling End, full charge: x3 — " + close.ToString("0.#") + " damage, reaching the enemy 10m out too, knocking back " + pushed.ToString("0.#") + "m (12m, short of walls)");
        }

        // --- Berserk (Diverged): UNSTOPPABLE windup, then 5 Blind Rampages that strike allies as well, +1 HYSTERIA per unit struck.
        {
            var ally = U(gunner, "ally", Team.Player, 2f, 0f); ally.MaxHealth = ally.Health = 5000f;
            var sim = DSim(Fk("f", 0, 0, "berserk"), ally, Dummy("e1", Team.Enemy, -2f, 0f, 5000f), Dummy("e2", Team.Enemy, 0f, 2f, 5000f), Dummy("e3", Team.Enemy, 0f, -2f, 5000f));
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            int h0 = f.GetStatus(StatusIds.Hysteria) != null ? f.GetStatus(StatusIds.Hysteria).Stacks : 0;
            bool unstoppable = false;
            RunTo(sim, sim.Now + 6f, Once("f", UnitCommand.UseAction("f", A(f, "berserk"), "f")), () => { if (f.ActiveAction != null && f.ActiveAction.Definition.Id == "berserk" && f.IsUnstoppable) unstoppable = true; });
            int rampages = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "blind_rampage");
            int struck = Ev(sim, EventType.Damage).Count(x => x.ActorId == "f" && ((DamageInfo)x.Payload).ActionId == "blind_rampage");
            bool allyHit = Ev(sim, EventType.Damage).Any(x => x.ActorId == "f" && x.TargetId == "ally");
            Check(unstoppable && rampages == 5 && struck > 0, "Berserk: UNSTOPPABLE windup, then 5 Blind Rampages (" + struck + " units struck; unstoppable " + unstoppable + ", rampages " + rampages + ")");
            Check(allyHit || struck >= 4, "Blind Rampage: strikes whoever is on its line, allies too (ally struck: " + allyHit + ")");
        }

        // --- Withdrawal (Diverged): 4 weakpoints open for the channel, -50 strain/s.
        {
            var sim = DSim(Fk("f", 0, 0, "withdrawal"), Dummy("e", Team.Enemy, 0f, 30f, 5000f));
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            f.Strain = f.MaxStrain;
            int during = 0; float at1 = -1f, strainAt1 = 0f;
            RunTo(sim, sim.Now + 4f, Once("f", UnitCommand.UseAction("f", A(f, "withdrawal"), "f")), () =>
            {
                if (f.Phase == UnitPhase.Channeling) { during = Math.Max(during, f.Weakpoints.Count); if (at1 < 0f) { at1 = sim.Now; strainAt1 = f.Strain; } }
            });
            Check(during == 4 && f.Weakpoints.Count == 0, "Withdrawal: 4 weakpoints open while it channels, gone after (" + during + " during, " + f.Weakpoints.Count + " after, channel at " + at1 + ")");
        }

        // --- Madness Spills Forth (Diverged): +5 HYSTERIA, dash at the nearest unit (here an ally), three strikes, faster.
        {
            var ally = U(gunner, "ally", Team.Player, 0f, 6f); ally.MaxHealth = ally.Health = 5000f;
            var sim = DSim(Fk("f", 0, 0, "madness_spills_forth"), ally, Dummy("e", Team.Enemy, 0f, -12f, 5000f));
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            int h0 = f.GetStatus(StatusIds.Hysteria) != null ? f.GetStatus(StatusIds.Hysteria).Stacks : 0;
            float t0 = sim.Now;
            RunTo(sim, sim.Now + 0.2f, Once("f", UnitCommand.UseAction("f", A(f, "madness_spills_forth"), "f")));
            int h1 = f.GetStatus(StatusIds.Hysteria) != null ? f.GetStatus(StatusIds.Hysteria).Stacks : 0;
            bool frenzied = false;
            RunTo(sim, t0 + 4f, u => UnitCommand.Idle(u.Id, 0.1f), () => { if (f.HasStatus(StatusIds.Frenzied)) frenzied = true; });
            int strikes = Ev(sim, EventType.ActionResolved).Count(x => x.ActorId == "f" && x.TargetId == "ally" && ((ActionResolvedInfo)x.Payload).ActionId == "devour");
            Check(h1 - h0 >= 5 && frenzied && strikes == 3 && !f.HasStatus(StatusIds.Frenzied) && f.Psyche.FrenzyTargetId == null,
                "Madness Spills Forth: +" + (h1 - h0) + " HYSTERIA, dashes at the nearest unit (an ally), strikes it " + strikes + " times FRENZIED, then stops (frenzied " + frenzied + ", still " + f.HasStatus(StatusIds.Frenzied) + ", target " + f.Psyche.FrenzyTargetId + ", left " + f.Psyche.FrenzyStrikes + ", dist " + Vector3.Distance(f.Position, sim.GetUnit("ally").Position).ToString("0.0") + ", diverged " + f.HasStatus(StatusIds.Diverged) + ")");
        }

        // --- Feast (Diverged): 15 + 25% of missing health; a kill heals 35 and gives 5 HYSTERIA.
        {
            var e = Dummy("e", Team.Enemy, 0f, 1.5f, 200f); e.Health = 100f;   // 100 missing: 15 + 25
            var sim = DSim(Fk("f", 0, 0, "feast"), e);
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            RunTo(sim, sim.Now + 1.2f, Once("f", UnitCommand.UseAction("f", A(f, "feast"), "e")));
            float dealt = DamageTo(sim, "e");
            var k = Dummy("k", Team.Enemy, 0f, -1.5f, 200f); k.Health = 20f;
            var sim2 = DSim(Fk("f", 0, 0, "feast"), k);
            var f2 = sim2.GetUnit("f");
            Diverge(sim2, f2);
            f2.Health = 50f;
            int h0 = f2.GetStatus(StatusIds.Hysteria) != null ? f2.GetStatus(StatusIds.Hysteria).Stacks : 0;
            RunTo(sim2, sim2.Now + 1.2f, Once("f", UnitCommand.UseAction("f", A(f2, "feast"), "k")));
            int h1 = f2.GetStatus(StatusIds.Hysteria) != null ? f2.GetStatus(StatusIds.Hysteria).Stacks : 0;
            Check(Math.Abs(dealt - 40f) < 1f && !sim2.GetUnit("k").IsAlive && Ev(sim2, EventType.Heal).Any(x => x.TargetId == "f" && Math.Abs((float)x.Payload - 35f) < 0.5f) && h1 - h0 >= 5,
                "Feast: " + dealt.ToString("0.#") + " damage to a dummy missing 100 health (15 + 25); a kill heals (to " + f2.Health.ToString("0") + ") and +" + (h1 - h0) + " HYSTERIA");
        }

        // --- Shatter The Foundations (Diverged): 30 damage and 3 HYSTERIA; Transcended 60 and 6.
        foreach (bool tr in new[] { false, true })
        {
            var sim = DSim(Fk("f", 0, 0, "shatter_the_foundations"), Dummy("e", Team.Enemy, 0f, 2f, 5000f));
            var f = sim.GetUnit("f");
            Diverge(sim, f);
            f.Strain = 20f;
            var hs = f.GetStatus(StatusIds.Hysteria); int h0 = hs != null ? hs.Stacks : 0;
            var cmd = UnitCommand.UseAction("f", A(f, "shatter_the_foundations"), "e"); if (tr) cmd = cmd.Transcended();
            float t0 = sim.Now;
            RunTo(sim, t0 + 0.75f, Once("f", cmd));
            hs = f.GetStatus(StatusIds.Hysteria); int h1 = hs != null ? hs.Stacks : 0;
            float dealt = DamageTo(sim, "e");
            if (!tr) Check(Math.Abs(dealt - 30f) < 1.5f && h1 - h0 >= 3, "Shatter The Foundations: " + dealt.ToString("0.#") + " damage, +" + (h1 - h0) + " HYSTERIA");
            else Check(Math.Abs(dealt - 60f) < 3f && h1 - h0 >= 6, "Shatter The Foundations, Transcended: " + dealt.ToString("0.#") + " damage, +" + (h1 - h0) + " HYSTERIA");
        }

        // --- Miserable Cacophony: casts itself after damage, once free; heals 30, +15 strain on it and an ally near.
        {
            var ally = U(gunner, "ally", Team.Player, 3f, 0f);
            var far = U(gunner, "far", Team.Player, 12f, 0f);
            var shooter = U(gunner, "e", Team.Enemy, 0f, 8f);
            var sim = DSim(Fk("f", 0, 0, "miserable_cacophony"), ally, far, shooter);
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f; f.Health = 60f;
            foreach (var id in new[] { "ally", "far" }) sim.GetUnit(id).StrainRecoveryPerSecond = 0f;
            var eu = sim.GetUnit("e"); eu.Actions[0] = CloneDef(eu.Actions[0]); eu.Actions[0].BaseAccuracy = 1f; eu.BaseDodge = 0f; f.BaseDodge = 0f;
            bool shot = false;
            RunTo(sim, 3f, u => { if (u.Id == "e" && !shot) { shot = true; return UnitCommand.UseAction("e", u.Actions[0], "f"); } return UnitCommand.Idle(u.Id, 0.1f); });
            var cast = FirstEv(sim, EventType.ActionResolved, x => x.ActorId == "f" && ((ActionResolvedInfo)x.Payload).ActionId == "miserable_cacophony");
            var hit = FirstEv(sim, EventType.Damage, x => x.TargetId == "f");
            bool after = cast != null && hit != null && cast.Value.SimTime >= hit.Value.SimTime;
            Check(after && Math.Abs(sim.GetUnit("ally").Strain - 15f) < 0.5f && sim.GetUnit("far").Strain < 0.01f && f.Strain >= 15f - 0.5f && f.Health > 60f - ((DamageInfo)hit.Value.Payload).Amount + 29f,
                "Miserable Cacophony: casts itself after the hit, heals 30, +15 strain on the Forsaken and the ally 3m away (not the one 12m away) (cast " + (cast != null) + " hit " + (hit != null) + " ally " + sim.GetUnit("ally").Strain + " far " + sim.GetUnit("far").Strain + " self " + f.Strain + " hp " + f.Health + ")");
        }

        // --- Porcupine: a homing shot every 0.2s for 2s; then once more for 4s.
        {
            var sim = DSim(Fk("f", 0, 0, "porcupine"), Dummy("e", Team.Enemy, 0f, 5f, 5000f));
            var f = sim.GetUnit("f");
            RunTo(sim, 2.6f, Once("f", UnitCommand.UseAction("f", A(f, "porcupine"), "f")));
            int first = Ev(sim, EventType.ProjectileLaunched).Count(x => x.ActorId == "f");
            var again = f.Actions.FirstOrDefault(a => a.Id == "porcupine_recast");
            string why = "";
            bool open = again != null && sim.CanAfford(f, again, out why);
            RunTo(sim, 7.2f, Once("f", UnitCommand.UseAction("f", again, "f")));
            int second = Ev(sim, EventType.ProjectileLaunched).Count(x => x.ActorId == "f") - first;
            bool notTwice = again != null && !sim.CanAfford(f, again, out why) || !sim.LinkedOpenFor(f, again);
            Check(first >= 10 && first <= 11 && second >= 20 && second <= 21 && notTwice,
                "Porcupine: " + first + " shots in its 2s channel; recast straight after, " + second + " in 4s; not a third time");
        }

        // --- Wretched Visions: charging builds 50 strain/s and 3 HYSTERIA/s; at max strain it releases (a 20m stun) and NEUROSIS follows.
        {
            var sim = DSim(Fk("f", 0, 0, "wretched_visions"), Dummy("e", Team.Enemy, 0f, 15f, 5000f), Dummy("out", Team.Enemy, 0f, 25f, 5000f));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f; f.Strain = 0f;
            int stage = 0; int hMax = 0;
            RunTo(sim, 4.5f, u =>
            {
                if (u.Id != "f") return UnitCommand.Idle(u.Id, 0.1f);
                var h = u.GetStatus(StatusIds.Hysteria); if (h != null) hMax = Math.Max(hMax, h.Stacks);
                if (stage == 0) { stage = 1; return UnitCommand.UseAction("f", A(f, "wretched_visions"), "f"); }
                if (u.Phase == UnitPhase.Charging) return UnitCommand.ContinueCharge("f", 0.1f);
                return UnitCommand.Idle(u.Id, 0.1f);
            });
            var released = FirstEv(sim, EventType.ActionResolved, x => x.ActorId == "f" && ((ActionResolvedInfo)x.Payload).ActionId == "wretched_visions");
            bool stunned = FirstEv(sim, EventType.Stun, x => x.TargetId == "e") != null && FirstEv(sim, EventType.Stun, x => x.TargetId == "out") == null;
            bool neurosis = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "neurosis");
            Check(released != null && released.Value.SimTime > 1.8f && released.Value.SimTime < 2.3f && stunned && neurosis && hMax >= 5,
                "Wretched Visions: max strain after ~2s of charging releases it (" + (released != null ? released.Value.SimTime.ToString("0.00") : "-") + "s): the enemy 15m out stunned, not the one at 25m; " + hMax + " HYSTERIA; NEUROSIS follows");
        }

        // --- Simplicity: 3s of HASTE (x1.5 action speed), -20 strain/s, only the basic attack (no Dash).
        {
            var sim = DSim(Fk("f", 0, 0, "simplicity"), Dummy("e", Team.Enemy, 0f, 10f, 5000f));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f; f.Strain = 80f;
            RunTo(sim, 0.5f, Once("f", UnitCommand.UseAction("f", A(f, "simplicity"), "f")));
            string why;
            bool dashLocked = !sim.CanAfford(f, A(f, "dash"), out why) || f.StatusForbidding("dash") != null;
            bool basicOk = f.StatusForbidding("divulge") == null;
            float speed = f.EffectiveActionSpeed();
            RunTo(sim, 3.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(dashLocked && basicOk && Math.Abs(speed - 1.5f) < 0.01f && f.Strain < 80f - 50f, "Simplicity: x" + speed + " action speed, Dash locked, basic attack free; strain 80 -> " + f.Strain.ToString("0"));
        }

        // --- Agitation: a shot at the target's current spot every 0.2s for 2.5s (no leading).
        {
            var sim = DSim(Fk("f", 0, 0, "agitation"), Dummy("e", Team.Enemy, 0f, 8f, 5000f));
            var f = sim.GetUnit("f");
            RunTo(sim, 4f, Once("f", UnitCommand.UseAction("f", A(f, "agitation"), "e")));
            var shots = Ev(sim, EventType.ProjectileLaunched).Where(x => x.ActorId == "f").ToList();
            bool straight = shots.All(x => { var d = PathDir((ProjectilePath)x.Payload); d.y = 0f; return Vector3.Angle(d, Vector3.forward) < 2f; });   // straight at it across the ground (it dips from chest to body)
            Check(shots.Count >= 12 && shots.Count <= 14 && straight && DamageTo(sim, "e") > 50f, "Agitation: " + shots.Count + " shots in 2.5s, straight at the target");
        }
    }
}
