using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A Fighter at the origin, an attacker 1.5m north; the Fighter raises Block (Transcended or not) unless told not to.</summary>
    static BattleSimulation GuardSim(bool guard, bool transcended = false)
    {
        var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), U(enemies.Skirmisher, "e", Team.Enemy, 0, 1.5f));
        var f = sim.GetUnit("f");
        var block = f.Actions.First(a => a.BehaviorId == "block");
        int n = 0;
        RunTo(sim, 0.2f, u => u.Id == "f" && guard && n++ == 0 ? UnitCommand.UseAction("f", block, "f").Transcended(transcended) : UnitCommand.Wait(u.Id, 0.3f));
        return sim;
    }

    static void Hit(BattleSimulation sim, Vector3? pushTo = null)
    {
        var e = sim.GetUnit("e");
        sim.StrikeNow(new AttackEffect
        {
            Source = e, TargetId = "f", Definition = A(e, "skirmisher_strike"), Unerring = true, IgnoreRange = true,
            HasPush = pushTo.HasValue, PushTo = pushTo ?? Vector3.zero,
        });
    }

    static List<DashInfo> Shoves(BattleSimulation sim) { return EvAF(sim, EventType.Dash).Where(x => x.ActorId == "f" && ((DashInfo)x.Payload).Forced).Select(x => (DashInfo)x.Payload).ToList(); }

    static float Len(DashInfo d) { var v = d.To - d.From; v.y = 0f; return v.magnitude; }

    static void RoundAJTests()
    {
        Console.WriteLine("\nRound AJ: Block knocks its holder back, a Transcended Block stands firm; Eye For Weakness's critical strikes");

        // --- A hit on a raised Block: pushed straight away from the attacker, 0.1m per point of the hit's damage.
        {
            var sim = GuardSim(true);
            bool up = sim.GetUnit("f").HasStatus(StatusIds.Blocking);
            Hit(sim);
            var dmg = EvAF(sim, EventType.Damage).Last(x => x.TargetId == "f");
            var d = (DamageInfo)dmg.Payload; float raw = d.Amount + d.BlockedAmount;
            var shoves = Shoves(sim);
            bool away = shoves.Count == 1 && shoves[0].To.z < shoves[0].From.z - 0.1f && Mathf.Abs(shoves[0].To.x - shoves[0].From.x) < 0.05f;
            Check(up && d.BlockedAmount > 0.5f && away && Mathf.Abs(Len(shoves[0]) - raw * sim.Rules.BlockKnockbackPerDamage) < 0.05f,
                "Block: a " + raw.ToString("0") + "-damage hit (" + d.BlockedAmount.ToString("0") + " blocked) knocks it " + (shoves.Count > 0 ? Len(shoves[0]).ToString("0.00") : "0") + "m straight back");
        }

        // --- No Block raised: no knockback.
        {
            var sim = GuardSim(false);
            Hit(sim);
            Check(Shoves(sim).Count == 0, "No Block raised: the hit doesn't move it");
        }

        // --- An ability with its own knockback: only its written distance.
        {
            var sim = GuardSim(true);
            Hit(sim, new Vector3(0, 0, -3f));
            var shoves = Shoves(sim);
            Check(shoves.Count == 1 && Mathf.Abs(Len(shoves[0]) - 3f) < 0.05f, "Block vs a 3m knockback: pushed " + (shoves.Count > 0 ? Len(shoves[0]).ToString("0.00") : "0") + "m, the ability's distance only (" + shoves.Count + " shove)");
        }

        // --- Transcended Block: no knockback from its hits nor from an ability's; a pull still moves it.
        {
            var sim = GuardSim(true, true);
            var f = sim.GetUnit("f");
            bool firm = f.HasFlag(StatusFlags.ResistsKnockback);
            Hit(sim);
            Hit(sim, new Vector3(0, 0, -3f));
            sim.PushUnit(f, f.Position + new Vector3(0, 0, -4f), 0.3f, sim.GetUnit("e"));
            int knocked = Shoves(sim).Count;
            Check(firm && knocked == 0, "Transcended Block: neither the hit, an ability's knockback nor a shove moves it (" + knocked + " shoves)");
            Hit(sim, new Vector3(0, 0, 1f));
            Check(Shoves(sim).Count == 1, "Transcended Block: a pull toward the attacker still moves it");
        }

        // --- Eye For Weakness: where it can go, what it gives.
        var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
        var eye = config.Etching("eye_for_weakness");
        var probe = U(squad.Melee, "x", Team.Player, 0, 0);
        Check(eye != null && eye.Scope == EtchingScope.OneAbility && eye.CanEtch(A(probe, "slash")) && !eye.CanEtch(probe.Actions.First(a => a.BehaviorId == "block")) && !eye.CanEtch(A(probe, "steady_strikes")),
            "Eye For Weakness: goes on Slash; not on Block (no damage) nor Steady Strikes (its own Transcend)");

        var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = "eye_for_weakness", ActionId = "slash", GrantsTranscend = true } } };
        var growth = Progression.Growth(member, config, squad.Melee);
        Func<string, float, float, Unit> etched = (id, x, z) => Unit.FromDefinition(squad.Melee, id, Team.Player, new Vector3(x, 0, z), null, growth);
        {
            var f = etched("f", 0, 0); var slash = A(f, "slash");
            Check(Mathf.Abs(f.ActionStat(slash, ActionStat.CritChance) - 0.25f) < 1e-4f && Mathf.Abs(f.ActionStat(slash, ActionStat.CritDamage) - 0.75f) < 1e-4f
                  && f.CanTranscend(slash) && Mathf.Abs(f.TranscendStrainOf(slash) - 10f) < 1e-4f && f.ActionStat(A(f, "rapid_slices"), ActionStat.CritChance) == 0f,
                "Eye For Weakness: Slash gets 25% crit for +75%, and a Transcend for +10 strain; its other abilities don't");
        }

        CritRateOverSeeds(etched);
        // --- 25%: crits land about a quarter of the time, for 1.75x; an un-etched Slash never crits.
        {
            var sim = DSim(etched("f", 0, 0), U(squad.Melee, "g", Team.Player, 3, 0), Dummy("t", Team.Enemy, 0, 1.5f, 1e7f));
            foreach (var who in new[] { "f", "g" })
                for (int i = 0; i < 400; i++)
                {
                    var u = sim.GetUnit(who);
                    sim.StrikeNow(new AttackEffect { Source = u, TargetId = "t", Definition = A(u, "slash"), Unerring = true, IgnoreRange = true });
                }
            var fd = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "f").Select(x => (DamageInfo)x.Payload).ToList();
            var gd = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "g").Select(x => (DamageInfo)x.Payload).ToList();
            float critHit = fd.Where(x => x.Critical).Select(x => x.Amount).DefaultIfEmpty(0f).Average(), plain = fd.Where(x => !x.Critical).Select(x => x.Amount).DefaultIfEmpty(1f).Average();
            Check(Mathf.Abs(critHit / plain - 1.75f) < 0.01f, "Eye For Weakness: a critical strike deals x" + (critHit / plain).ToString("0.00"));
            Check(gd.Count == 400 && !gd.Any(x => x.Critical), "Without it: no critical strikes");
            var log = new TacticsGame.Presentation.BattleLogText { UnitName = id => id };
            var critEvent = EvAF(sim, EventType.Damage).First(x => x.ActorId == "f" && ((DamageInfo)x.Payload).Critical);
            string line = log.Line(critEvent);
            Check(line != null && line.Contains("critically hits"), "Battle log: \"" + line + "\"");
        }

        // --- Used as an order: 25% plain, 50% Transcended (each use pays its +10 strain).
        foreach (var transcend in new[] { false, true })
        {
            var sim = DSim(etched("f", 0, 0), Dummy("t", Team.Enemy, 0, 1.5f, 1e7f));
            RunTo(sim, 110f, u =>
            {
                if (u.Id != "f") return UnitCommand.Wait(u.Id, 0.5f);
                                u.Strain = 0f;   // fresh every time: only the crits are being counted
                return UnitCommand.UseAction("f", A(u, "slash"), "t").Transcended(transcend);
            });
            var hits = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "f").Select(x => (DamageInfo)x.Payload).ToList();
            float rate = hits.Count(x => x.Critical) / (float)Math.Max(1, hits.Count);
            bool ok = hits.Count >= 100 && (transcend ? rate > 0.4f && rate < 0.6f : rate > 0.16f && rate < 0.34f);
            Check(ok, "Eye For Weakness, " + (transcend ? "Transcended" : "plain") + " Slashes: " + (rate * 100f).ToString("0") + "% critical over " + hits.Count);
        }
    }
}
