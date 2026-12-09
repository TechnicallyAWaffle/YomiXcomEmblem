using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A Duelist-like unit of its own (Karranos Sigil) with these abilities.</summary>
    static Unit DuelistWith(string id, float x, float z, params ActionDefinition[] actions)
    {
        return Made(id, Team.Player, x, z, 200f, d => d.Passives.Add(Passives.KarranosSigil), actions);
    }

    static bool StartedBy(BattleSimulation sim, string actor, string actionId)
    {
        return Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == actor && ((ActionStartedInfo)x.Payload).ActionId == actionId);
    }

    static float DamageFrom(BattleSimulation sim, string target, string actionId)
    {
        return Ev(sim, EventType.Damage).Where(x => x.TargetId == target && ((DamageInfo)x.Payload).ActionId == actionId).Sum(x => ((DamageInfo)x.Payload).Amount);
    }

    static void RoundBYTests()
    {
        Console.WriteLine("\nRound BY: the Duelist's fate kit and the Strategist's directives (TAUNT, NEMESIS, FATAL DUEL, Predestination, Lead, lent abilities, DENSITY, The Fractal)");

        // --- TAUNT: an AI's targeting goes to its taunter while it lasts (TargetWeight).
        {
            var e = Dummy("e", Team.Enemy, 0, 0); var near = Dummy("p1", Team.Player, 0, 3); var far = Dummy("p2", Team.Player, 0, 10);
            var sim = DSim(e, near, far);
            var eu = sim.GetUnit("e");
            bool before = sim.NearestEnemy(eu) == sim.GetUnit("p1");
            sim.ApplyStatus(eu, new StatusEffect { Id = StatusIds.Taunted, SourceId = "p2", ExpiresAt = sim.Now + 2f, Flags = StatusFlags.Taunted }, sim.GetUnit("p2"));
            bool during = sim.NearestEnemy(eu) == sim.GetUnit("p2") && sim.TargetWeight(eu, sim.GetUnit("p1")) > 100f;
            Check(before && during, "TAUNT: the nearest foe until taunted, then the taunter alone");
        }

        // --- Redirected Hostility: NEMESIS and a slow; a killing blow ends its cooldown.
        {
            var rh = Ability("redirected_hostility", "redirected_hostility", TargetType.Enemy, 20f, 0.3f, 0.1f);
            rh.IsRanged = true; rh.Cooldown = 13f;
            rh.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.MovementSlowed, Duration = 3f }.Mult(StatId.MoveSpeed, 0.5f));
            var sim = DSim(DuelistWith("d", 0, 0, rh), Dummy("e", Team.Enemy, 0, 15), Dummy("w", Team.Enemy, 0, 1.5f, 5f));
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseAction("d", rh, "e")));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            float ready; bool cooling = d.CooldownReadyAt.TryGetValue(rh.Id, out ready) && ready > sim.Now + 5f;
            Check(Passives.NemesisOf(e, d) != null && e.HasStatus(StatusIds.MovementSlowed) && cooling, "Redirected Hostility: NEMESIS, slowed, on cooldown");
            sim.ScheduleStrike(new AttackEffect { Source = d, Definition = TestStrike(), TargetId = "w", IgnoreRange = true, Unerring = true }, 0f);
            RunTo(sim, 0.8f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(!sim.GetUnit("w").IsAlive && !d.CooldownReadyAt.ContainsKey(rh.Id), "Redirected Hostility: a killing blow ends its cooldown");
        }

        // --- Absence of Blades: every weakpoint broken, a stun for each, knocked away.
        {
            var aob = Ability("absence_of_blades", "absence_of_blades", TargetType.Enemy, 2.5f, 0.5f, 0.2f);
            aob.Impact = ImpactType.Heavy; aob.Cooldown = 6f; aob.Displace = DisplaceMode.AwayFromSource; aob.DisplaceDistance = 7f;
            var sim = DSim(DuelistWith("d", 0, 0, aob), Dummy("e", Team.Enemy, 0, 2));
            var e = sim.GetUnit("e");
            sim.Weakpoints.Add(e, 3, Vector3.forward, 5f, sim.GetUnit("d"));
            RunTo(sim, 1.2f, ThenIdle(UnitCommand.UseAction("d", aob, "e")));
            var stun = Ev(sim, EventType.Stun).Where(x => x.TargetId == "e").Select(x => ((StunInfo)x.Payload).Duration).DefaultIfEmpty(0f).Max();
            Check(e.Weakpoints.Count == 0 && Mathf.Abs(stun - 1.8f) < 0.06f && e.Position.z > 6f, "Absence of Blades: 3 weakpoints broken, stunned " + stun.ToString("0.00") + "s, knocked to z=" + e.Position.z.ToString("0.0"));
        }

        // --- Appel: weakpoints and TAUNT on enemies within its radius only.
        {
            var appel = Ability("appel", "appel", TargetType.Self, 0f, 0.5f, 0.5f);
            appel.Shape = AreaShape.Circle; appel.AreaRadius = 6f; appel.WeakpointsOnTarget = 4;
            appel.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Taunted, Duration = 2f, AppliesTo = StatusTarget.Enemies }.With(StatusFlags.Taunted));
            var sim = DSim(DuelistWith("d", 0, 0, appel), Dummy("e1", Team.Enemy, 3, 0), Dummy("e2", Team.Enemy, -4, 0), Dummy("e3", Team.Enemy, 12, 0));
            RunTo(sim, 0.7f, ThenIdle(UnitCommand.UseAction("d", appel, "d")));
            Func<string, bool> taunted = id => sim.TaunterOf(sim.GetUnit(id)) == sim.GetUnit("d") && sim.GetUnit(id).Weakpoints.Count == 4;
            Check(taunted("e1") && taunted("e2") && !sim.GetUnit("e3").HasStatus(StatusIds.Taunted) && sim.GetUnit("d").Weakpoints.Count == 0, "Appel: the two near enemies taunted with 4 weakpoints, the far one untouched");
        }

        // --- Delusion Of Victory: knocked away, HASTE, both deal each other double; triple and a half against the NEMESIS.
        foreach (bool nemesis in new[] { false, true })
        {
            var dov = Ability("delusion_of_victory", "delusion_of_victory", TargetType.Enemy, 2.5f, 0f, 0.5f);
            dov.Displace = DisplaceMode.AwayFromSource; dov.DisplaceDistance = 5f;
            dov.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Hastened, Duration = 2.5f }.Mult(StatId.ActionSpeed, 1.5f));
            var sim = DSim(DuelistWith("d", 0, 0, dov), Dummy("e", Team.Enemy, 0, 2));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            if (nemesis) Passives.MarkNemesis(sim, d, e);
            RunTo(sim, 0.4f, ThenIdle(UnitCommand.UseAction("d", dov, "e")));
            bool duel = d.HasStatus(StatusIds.FatalDuel) && e.HasStatus(StatusIds.FatalDuel) && e.HasStatus(StatusIds.Hastened) && e.Position.z > 5f;
            var tap = TestStrike(); tap.Id = "tap";
            sim.ScheduleStrike(new AttackEffect { Source = d, Definition = tap, TargetId = "e", IgnoreRange = true, Unerring = true }, 0f);
            RunTo(sim, 0.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            float dealt = DamageFrom(sim, "e", "tap");
            float expect = 10f * (nemesis ? 2.5f * (1f + sim.Rules.Passives.NemesisDamageBonus) : 2f) * (1f - e.EffectiveBlock());
            Check(duel && Mathf.Abs(dealt - expect) < 0.05f, "Delusion Of Victory" + (nemesis ? " on the NEMESIS" : "") + ": FATAL DUEL both ways, HASTE, knocked away; a 10 hit deals " + dealt.ToString("0.0") + " (" + expect.ToString("0.0") + ")");
        }

        // --- Carved Into Memory: needs a NEMESIS; strikes it from anywhere, unerring, and spends the mark.
        {
            var carve = Ability("carved_into_memory", "carved_into_memory", TargetType.Self, 0f, 0.9f, 0.2f);
            carve.Damage = 18f; carve.StunDuration = 0.5f; carve.Cooldown = 15f;
            var sim = DSim(DuelistWith("d", 0, 0, carve), Dummy("e", Team.Enemy, 0, 30));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            string why; bool refused = !sim.CanUse(d, carve, d, out why);
            Passives.MarkNemesis(sim, d, e);
            RunTo(sim, 1.3f, ThenIdle(UnitCommand.UseAction("d", carve, "d")));
            Check(refused && DamageFrom(sim, "e", carve.Id) >= 18f * (1f - e.EffectiveBlock()) - 0.05f && Passives.NemesisOf(e, d) == null, "Carved Into Memory: refused without a NEMESIS (" + why + "); 30m away it lands and spends the mark");
        }

        // --- Predestination: the next hit does nothing, stuns its attacker, and Closure follows at once.
        {
            var closure = Ability("closure", "basic_attack", TargetType.Enemy, 2.75f, 1f, 0.25f);
            closure.Damage = 38f; closure.StunDuration = 1.5f; closure.Impact = ImpactType.Heavy;
            var pre = Ability("predestination", "predestination", TargetType.Self, 0f, 0f, 0.5f);
            pre.LinkedAction = closure; pre.Cooldown = 14f;
            var sim = DSim(DuelistWith("d", 0, 0, pre), Dummy("e", Team.Enemy, 0, 1.5f));
            bool struck = false;
            RunTo(sim, 2.5f, ThenIdle(UnitCommand.UseAction("d", pre, "d")), () =>
            {
                if (struck || sim.Now < 0.15f) return;
                struck = true;
                sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("e"), Definition = TestStrike(), TargetId = "d", IgnoreRange = true, Unerring = true }, 0f);
            });
            bool unharmed = !Ev(sim, EventType.Damage).Any(x => x.TargetId == "d" && ((DamageInfo)x.Payload).Amount > 0f);
            bool stunned = Ev(sim, EventType.Stun).Any(x => x.TargetId == "e" && x.ActorId == "d");
            Check(unharmed && stunned && StartedBy(sim, "d", "closure") && DamageFrom(sim, "e", "closure") >= 38f * (1f - sim.GetUnit("e").EffectiveBlock()) - 0.05f, "Predestination: the hit does nothing, its attacker is stunned, Closure lands (" + DamageFrom(sim, "e", "closure").ToString("0") + ")");
        }

        // --- Lead and Follow: allies near the FATED enemy are lent Follow; one Follow spends it for everyone.
        {
            var follow = Ability("follow", "follow", TargetType.Enemy, 12f, 0.6f, 0.2f);
            follow.Damage = 14f; follow.StunDuration = 0.4f; follow.Impact = ImpactType.Heavy;
            var lead = Ability("lead", "lead", TargetType.Enemy, 12f, 0.6f, 0.2f);
            lead.Damage = 14f; lead.StunDuration = 0.4f; lead.StrainOnSelf = 20f; lead.LinkedAction = follow;
            lead.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Fated, Duration = 3f }.Mult(StatId.ActionSpeed, 0.35f));
            var sim = DSim(DuelistWith("d", 0, 0, lead), Made("a", Team.Player, 4, 8, 100f, null, TestStrike()), Made("b", Team.Player, 4, 8.5f, 100f, null, TestStrike()),
                           Made("far", Team.Player, 0, -30, 100f, null, TestStrike()), Dummy("e", Team.Enemy, 0, 8));
            bool lent = false, farLent = false, ordered = false, bothLent = false;
            Func<Unit, UnitCommand> decide = u =>
            {
                if (u.Id == "d" && !StartedBy(sim, "d", "lead")) return UnitCommand.UseAction("d", lead, "e");
                if (u.Id == "a" && u.Actions.Contains(follow) && !ordered) { ordered = true; return UnitCommand.UseAction("a", follow, "e"); }
                return UnitCommand.Idle(u.Id, 0.1f);
            };
            RunTo(sim, 3f, decide, () =>
            {
                if (sim.GetUnit("a").Actions.Contains(follow)) lent = true;
                if (sim.GetUnit("a").Actions.Contains(follow) && sim.GetUnit("b").Actions.Contains(follow)) bothLent = true;
                if (sim.GetUnit("far").Actions.Contains(follow) || sim.GetUnit("d").Actions.Contains(follow)) farLent = true;
            });
            var e = sim.GetUnit("e");
            bool spent = !e.Statuses.Any(s => s.Id == StatusIds.Fated) && !sim.GetUnit("a").Actions.Contains(follow) && !sim.GetUnit("b").Actions.Contains(follow);
            Check(lent && bothLent && !farLent && DamageFrom(sim, "e", "follow") > 0f && spent, "Lead: both near allies get Follow (not the far one, not the Duelist); one Follow lands and spends it for all");
        }

        // --- Locus of Attention: a one-use dash for allies near the Strategist, to the marked enemy only.
        {
            var dash = Ability("locus_dash", "grant_dash", TargetType.Enemy, 100f, 0.1f, 0f);
            dash.IsRanged = true;
            var locus = Ability("locus_of_attention", "locus", TargetType.Enemy, 20f, 0.2f, 0.7f);
            locus.IsRanged = true; locus.LinkedAction = dash;
            locus.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Locus, Duration = 3f });
            var sim = DSim(Made("s", Team.Player, 0, 0, 100f, null, locus), Made("a", Team.Player, 3, 0, 100f, null, TestStrike()), Made("b", Team.Player, 30, 0, 100f, null, TestStrike()),
                           Dummy("e", Team.Enemy, 0, 15), Dummy("x", Team.Enemy, 5, 12));
            bool lent = false, farLent = false, ordered = false; string otherWhy = null;
            Func<Unit, UnitCommand> decide = u =>
            {
                if (u.Id == "s" && !StartedBy(sim, "s", "locus_of_attention")) return UnitCommand.UseAction("s", locus, "e");
                if (u.Id == "a" && u.Actions.Contains(dash) && !ordered)
                {
                    ordered = true;
                    sim.CanUse(u, dash, sim.GetUnit("x"), out otherWhy);
                    return UnitCommand.UseAction("a", dash, "e");
                }
                return UnitCommand.Idle(u.Id, 0.1f);
            };
            RunTo(sim, 1.5f, decide, () =>
            {
                if (sim.GetUnit("a").Actions.Contains(dash)) lent = true;
                if (sim.GetUnit("b").Actions.Contains(dash)) farLent = true;
            });
            var a = sim.GetUnit("a");
            Check(lent && !farLent && otherWhy != null && BattleSimulation.FlatDistance(a.Position, sim.GetUnit("e").Position) < 2f && !a.Actions.Contains(dash),
                  "Locus of Attention: the near ally dashes to the mark (not to another: " + otherWhy + "), once; the far ally gets nothing");
        }

        // --- Unstable Axis: allies inside its zone may blink, once each.
        {
            var blink = Ability("axis_blink", "blink", TargetType.Position, 6f, 0f, 0f);
            var axis = Ability("unstable_axis", "unstable_axis", TargetType.Position, 10f, 0.7f, 0.3f);
            axis.IsRanged = true; axis.Shape = AreaShape.Circle; axis.AreaRadius = 7f; axis.AuraSeconds = 3f; axis.AuraAtTarget = true; axis.LinkedAction = blink;
            var sim = DSim(Made("s", Team.Player, 0, 0, 100f, null, axis), Made("a", Team.Player, 0, 6, 100f, null, TestStrike()), Dummy("e", Team.Enemy, 30, 30));
            bool ordered = false; bool lent = false;
            Func<Unit, UnitCommand> decide = u =>
            {
                if (u.Id == "s" && !StartedBy(sim, "s", "unstable_axis")) return UnitCommand.UseActionAt("s", axis, new Vector3(0, 0, 8));
                if (u.Id == "a" && u.Actions.Contains(blink) && !ordered) { ordered = true; return UnitCommand.UseActionAt("a", blink, new Vector3(5, 0, 6)); }
                return UnitCommand.Idle(u.Id, 0.1f);
            };
            RunTo(sim, 1.6f, decide, () => { if (sim.GetUnit("a").Actions.Contains(blink)) lent = true; });
            var a = sim.GetUnit("a");
            Check(lent && Mathf.Abs(a.Position.x - 5f) < 0.6f && !a.Actions.Contains(blink), "Unstable Axis: the ally inside blinks (x=" + a.Position.x.ToString("0.0") + "), once");
        }

        // --- Suppress Reality: everyone inside is VOIDED, whatever its side.
        {
            var sup = Ability("suppress_reality", "suppress_reality", TargetType.Position, 28f, 0.7f, 0.2f);
            sup.IsRanged = true; sup.Shape = AreaShape.Circle; sup.AreaRadius = 5f;
            var sim = DSim(Made("s", Team.Player, 0, 0, 100f, null, sup), Dummy("a", Team.Player, 0, 18), Dummy("e", Team.Enemy, 2, 20), Dummy("o", Team.Enemy, 0, 27));
            RunTo(sim, 1f, ThenIdle(UnitCommand.UseActionAt("s", sup, new Vector3(0, 0, 20))));
            Check(sim.GetUnit("a").HasStatus(StatusIds.Voided) && sim.GetUnit("e").HasStatus(StatusIds.Voided) && sim.GetUnit("e").Phase == UnitPhase.Stunned && !sim.GetUnit("o").HasStatus(StatusIds.Voided),
                  "Suppress Reality: the ally and the enemy inside are VOIDED and stunned, the one outside isn't");
        }

        // --- Compression: DENSITY makes the next damaging ability Heavy, +50% damage, +50% windup; then it's gone.
        {
            var comp = Ability("compression", "compression", TargetType.AnyUnit, 15f, 0.5f, 0.3f);
            comp.IsRanged = true;
            comp.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Density, Duration = 3f }.With(StatusFlags.HeavyAbilities));
            var strike = TestStrike(0.5f, 3f); strike.Id = "strike";
            var sim = DSim(Made("s", Team.Player, 0, 0, 100f, null, comp), Made("p", Team.Player, 5, 0, 100f, null, strike), Dummy("e", Team.Enemy, 5, 2));
            bool heavyShown = false; float startedAt = -1f;
            Func<Unit, UnitCommand> decide = u =>
            {
                if (u.Id == "s" && !StartedBy(sim, "s", "compression")) return UnitCommand.UseAction("s", comp, "p");
                if (u.Id == "p" && u.HasStatus(StatusIds.Density) && startedAt < 0f) { heavyShown = sim.ImpactOf(u, strike) == ImpactType.Heavy; startedAt = sim.Now; return UnitCommand.UseAction("p", strike, "e"); }
                return UnitCommand.Idle(u.Id, 0.1f);
            };
            RunTo(sim, 2.5f, decide);
            var hits = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e").ToList();
            bool any = hits.Count > 0;
            var info = any ? (DamageInfo)hits[0].Payload : default(DamageInfo);
            float windup = any ? hits[0].SimTime - startedAt : -1f;
            float expect = 15f * (1f - sim.GetUnit("e").EffectiveBlock());
            var p = sim.GetUnit("p");
            Check(heavyShown && any && info.Impact == ImpactType.Heavy && Mathf.Abs(info.Amount - expect) < 0.05f && Mathf.Abs(windup - 0.75f) < 0.06f && !p.HasStatus(StatusIds.Density) && sim.ImpactOf(p, strike) == ImpactType.Light,
                  "Compression: shown Heavy, lands Heavy for " + (any ? info.Amount.ToString("0.0") : "-") + " after " + windup.ToString("0.00") + "s, then spent");
        }

        // --- Dictation: only on the squad's own Makina.
        {
            var dict = Ability("dictation", "dictation", TargetType.Ally, 16f, 0f, 0f);
            dict.IsRanged = true; dict.ChannelSeconds = 2.5f;
            dict.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Hastened, Duration = 2.5f }.Mult(StatId.ActionSpeed, 3.5f));
            var sim = DSim(Made("s", Team.Player, 0, 0, 100f, null, dict), Made("m", Team.Player, 3, 0, 50f, d => d.Makina = true), Dummy("a", Team.Player, -3, 0), Dummy("e", Team.Enemy, 30, 30));
            string whyAlly, whyMakina;
            bool ally = sim.CanUse(sim.GetUnit("s"), dict, sim.GetUnit("a"), out whyAlly), makina = sim.CanUse(sim.GetUnit("s"), dict, sim.GetUnit("m"), out whyMakina);
            RunTo(sim, 1f, ThenIdle(UnitCommand.UseAction("s", dict, "m")));
            Check(!ally && makina && sim.GetUnit("m").HasStatus(StatusIds.Hastened) && sim.GetUnit("s").Phase == UnitPhase.Channeling, "Dictation: refused on a plain ally (" + whyAlly + "), hastes the Makina while channeling");
        }

        // --- Two-Fitted Warp: the ally is sent and takes strain.
        {
            var warp = Ability("two_fitted_warp", "warp", TargetType.Ally, 15f, 0.1f, 0.1f);
            warp.IsRanged = true; warp.CannotTargetSelf = true; warp.DestinationRange = 10f; warp.StrainOnTarget = 15f;
            var sim = DSim(Made("s", Team.Player, 0, 0, 100f, null, warp), Dummy("a", Team.Player, 3, 0), Dummy("e", Team.Enemy, 30, 30));
            RunTo(sim, 0.5f, ThenIdle(UnitCommand.UseActionOn("s", warp, "a", new Vector3(3, 0, 8))));
            var a = sim.GetUnit("a");
            Check(Mathf.Abs(a.Position.z - 8f) < 0.6f && Mathf.Abs(Gained(sim, "a") - 15f) < 0.01f, "Two-Fitted Warp: sent to z=" + a.Position.z.ToString("0.0") + ", +" + Gained(sim, "a") + " strain");
        }

        // --- The Fractal: Iterate stacks MASS ACCUMULATION; Collapsing Boundary channels longer per stack, holds enemies down, then it breaks.
        {
            var iterate = Ability("iterate", "iterate", TargetType.Self, 0f, 0.75f, 1.5f);
            iterate.StrainOnSelf = 20f;
            var collapse = Ability("collapsing_boundary", "collapsing_boundary", TargetType.Self, 0f, 0.5f, 0f);
            collapse.Shape = AreaShape.Circle; collapse.AreaRadius = 6f; collapse.ChannelSeconds = 1.5f;
            var sim = DSim(Made("f", Team.Player, 0, 0, 50f, d => { d.Makina = true; d.MaxStrain = 80f; }, iterate, collapse), Dummy("p", Team.Player, -20, 0), Dummy("e", Team.Enemy, 3, 0), Dummy("o", Team.Enemy, 12, 0));
            int step = 0; bool heldDown = true, farFree = true;
            Func<Unit, UnitCommand> decide = u =>
            {
                if (u.Id != "f") return UnitCommand.Idle(u.Id, 0.1f);
                step++;
                return step <= 2 ? UnitCommand.UseAction("f", iterate, "f") : step == 3 ? UnitCommand.UseAction("f", collapse, "f") : UnitCommand.Wait("f", 0.2f);
            };
            float channelFrom = -1f;
            bool maxed = false, heldAtMax = false;
            RunTo(sim, 10f, decide, () =>
            {
                var f = sim.GetUnit("f");
                if (f.Phase == UnitPhase.Channeling && channelFrom < 0f) channelFrom = sim.Now;
                if (f.Phase == UnitPhase.Channeling && !maxed && sim.Now > channelFrom + 0.2f) { maxed = true; sim.AddStrain(f, f.MaxStrain); }   // at max strain mid-channel
                if (maxed && channelFrom >= 0f && sim.Now > channelFrom + 2f && sim.Now < channelFrom + 2.3f && f.IsAlive && f.Phase == UnitPhase.Channeling) heldAtMax = true;
                if (f.Phase == UnitPhase.Channeling && sim.Now > channelFrom + 0.1f)
                {
                    if (sim.GetUnit("e").Phase != UnitPhase.Stunned) heldDown = false;
                    if (sim.GetUnit("o").Phase == UnitPhase.Stunned) farFree = false;
                }
            });
            var mass = Ev(sim, EventType.StatusApplied).Count(x => x.TargetId == "f" && (string)x.Payload == StatusIds.MassAccumulation);
            var ch = Ev(sim, EventType.ChannelStarted).Where(x => x.ActorId == "f").Select(x => ((ChannelInfo)x.Payload).Seconds).DefaultIfEmpty(0f).First();
            Check(mass == 2 && Mathf.Abs(ch - 2.5f) < 0.01f && heldDown && farFree && heldAtMax && !sim.GetUnit("f").IsAlive,
                  "The Fractal: 2 stacks, a " + ch.ToString("0.0") + "s channel holding the near enemy down (not the far one), not broken by max strain until it ends, then it breaks");
        }
    }
}
