using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void Tie(UnitGrowth g, ActionDefinition a, ActionDefinition b)
    {
        g.Followups[a.Id] = new GrantedFollowup { Kind = FollowupGrant.Auto, PartnerId = b.Id };
        g.Followups[b.Id] = new GrantedFollowup { Kind = FollowupGrant.Auto, PartnerId = a.Id };
    }

    static void RoundCBTests()
    {
        Console.WriteLine("\nRound CB: late kills, Collapsing Boundary's impacts, HIDDEN and stuns, Immutable Tether, crowded melee, Follow's range, DENSITY's windup");

        // --- A kill after the tick's actions have landed (a scheduled strike) downs its target there and then: no one is asked for orders with it at 0 health.
        {
            int late = 0, killed = 0;
            for (int k = 0; k < 12; k++)
            {
                var p = Dummy("p", Team.Player, 0, 0);
                var sim = DSim(p, Dummy("w", Team.Enemy, 0, 5, 5f), Dummy("e", Team.Enemy, 0, 20));
                sim.ScheduleStrike(new AttackEffect { Source = p, Definition = TestStrike(), TargetId = "w", IgnoreRange = true, IgnoreCover = true, Unerring = true }, 0.2f + k * BattleSimulation.TickLength);
                RunTo(sim, 1f, u => UnitCommand.Idle(u.Id, BattleSimulation.TickLength));
                var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "w"); var death = Ev(sim, EventType.Death).FirstOrDefault(x => x.TargetId == "w");
                if (hit.TargetId == null || death.TargetId == null) continue;
                killed++;
                if (death.SimTime > hit.SimTime + 1e-4f) late++;
            }
            Check(killed == 12 && late == 0, "Late kills: " + killed + " of 12 killed, " + late + " downed a tick or more after the blow");
        }

        // --- Collapsing Boundary: every pulse is a Heavy impact: it breaks a windup, and unravels at max strain.
        {
            var collapse = Ability("collapsing_boundary", "collapsing_boundary", TargetType.Self, 0f, 0.5f, 0f);
            collapse.Shape = AreaShape.Circle; collapse.AreaRadius = 6f; collapse.ChannelSeconds = 1.5f; collapse.Impact = ImpactType.Heavy;
            var strike = TestStrike(3f, 4f); strike.InterruptedByStun = false;
            var sim = DSim(Made("f", Team.Player, 0, 0, 50f, d => d.Makina = true, collapse), Dummy("a", Team.Player, 4, 2), Made("e", Team.Enemy, 3, 0, 300f, null, strike), Dummy("o", Team.Enemy, 12, 0));
            bool given = false, struck = false;
            RunTo(sim, 1.9f, u =>
            {
                if (u.Id == "f" && !given) { given = true; return UnitCommand.UseAction("f", collapse, "f"); }
                if (u.Id == "e" && !struck) { struck = true; return UnitCommand.UseAction("e", strike, "a"); }
                return UnitCommand.Idle(u.Id, 0.1f);
            }, () => { var e = sim.GetUnit("e"); if (sim.Now > 1f && Ev(sim, EventType.Unravel).Count() == 0) e.Strain = e.MaxStrain; });
            var hits = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == collapse.Id).ToList();
            int stuns = Ev(sim, EventType.Stun).Count(x => x.TargetId == "e" && x.ActorId == "f");
            bool broke = Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "e" && ((InterruptInfo)x.Payload).Reason == "heavy impact");
            Check(hits.Count >= 5 && hits.All(x => ((DamageInfo)x.Payload).Impact == ImpactType.Heavy && ((DamageInfo)x.Payload).Amount == 0f) && stuns >= hits.Count && broke && Ev(sim, EventType.Unravel).Any(x => x.TargetId == "e")
                  && !Ev(sim, EventType.Damage).Any(x => x.TargetId == "o" || x.TargetId == "a"),
                  "Collapsing Boundary: " + hits.Count + " Heavy impacts with " + stuns + " stuns, no damage, breaking a windup and unravelling at max strain");
        }

        // --- HIDDEN ends on a stun that lands, not on one the unit is immune to.
        {
            var sim = DSim(Dummy("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5), Dummy("m", Team.Enemy, 5, 5));
            foreach (var id in new[] { "e", "m" })
                sim.ApplyStatus(sim.GetUnit(id), new StatusEffect { Id = StatusIds.Hidden, SourceId = id, ExpiresAt = 50f, Flags = StatusFlags.Untargetable | StatusFlags.BreaksOnDamage }, sim.GetUnit(id));
            sim.ApplyStatus(sim.GetUnit("m"), new StatusEffect { Id = "steady", SourceId = "m", ExpiresAt = 50f, Flags = StatusFlags.StunImmune }, sim.GetUnit("m"));
            sim.ApplyStatus(sim.GetUnit("e"), new StatusEffect { Id = "seal", SourceId = "e", ExpiresAt = 50f, Flags = StatusFlags.BreaksOnDamage }, sim.GetUnit("e"));
            foreach (var id in new[] { "e", "m" }) sim.StunUnit(sim.GetUnit(id), 0.5f, sim.GetUnit("p"));
            Check(!sim.GetUnit("e").IsHidden && sim.GetUnit("m").IsHidden && sim.GetUnit("e").HasStatus("seal"), "HIDDEN: gone on a stun, kept through one that doesn't land; other statuses damage breaks stay");
        }

        // --- Immutable Tether: each of the pair leads to the other, once.
        {
            var a = TestStrike(0.2f, 3f); a.Id = "a"; var b = TestStrike(0.2f, 3f); b.Id = "b";
            Func<ActionDefinition, ActionDefinition, float, Action<BattleSimulation>, UnitCommand, BattleSimulation> go = (first, second, seconds, each, cmd) =>
            {
                var sim = DSim(Grown("p", 0, 0, Grow(g => Tie(g, first, second)), first, second), Dummy("e", Team.Enemy, 0, 2, 5000f), Dummy("far", Team.Enemy, 0, 25, 5000f));
                RunTo(sim, seconds, ThenIdle(cmd), () => { if (each != null) each(sim); });
                return sim;
            };
            var near = go(a, b, 2.5f, null, UnitCommand.UseAction("p", a, "e"));
            Check(Starts(near, "p", "a").Count == 1 && Starts(near, "p", "b").Count == 1 && DamageFrom(near, "e", "b") > 0f, "Immutable Tether: a leads to b at the same enemy, and b to nothing more");
            var back = go(a, b, 2.5f, null, UnitCommand.UseAction("p", b, "e"));
            Check(Starts(back, "p", "a").Count == 1 && Starts(back, "p", "b").Count == 1, "Immutable Tether: and b to a");

            // The enemy is thrown out of reach by the first: the unit goes after it.
            bool moved = false;
            var chase = go(a, b, 5f, s => { if (!moved && DamageFrom(s, "e", "a") > 0f) { moved = true; s.GetUnit("e").Position = new Vector3(0, 0, 12); } }, UnitCommand.UseAction("p", a, "e"));
            Check(moved && DamageFrom(chase, "e", "b") > 0f && Starts(chase, "p", "b").Count == 1, "Immutable Tether: out of reach, it chases and strikes (b started " + Starts(chase, "p", "b").Count + ")");

            // A long shot leading to a strike: walks in.
            var shot = TestStrike(0.2f, 30f); shot.Id = "shot"; shot.IsRanged = true;
            var walk = go(shot, b, 9f, null, UnitCommand.UseAction("p", shot, "far"));
            Check(DamageFrom(walk, "far", "b") > 0f && DamageFrom(walk, "e", "b") <= 0f, "Immutable Tether: a long shot leads to a melee strike on the unit shot, walked to");

            // Used on itself, or at a point: the follow-up goes for the nearest enemy to it; a point-aimed one for the enemy just struck, chasing it into range.
            var self = Ability("self", "status_spell", TargetType.Self, 0f, 0.2f, 0.2f);
            var fromSelf = go(self, b, 3f, null, UnitCommand.UseAction("p", self, "p"));
            Check(DamageFrom(fromSelf, "e", "b") > 0f, "Immutable Tether: from a use on itself, the nearest enemy");
            var blast = Ability("blast", "area_attack", TargetType.Position, 6f, 0.2f, 0.2f);
            blast.Shape = AreaShape.Circle; blast.AreaRadius = 2f; blast.Damage = 10f;
            var toPoint = go(shot, blast, 9f, null, UnitCommand.UseAction("p", shot, "far"));
            Check(DamageFrom(toPoint, "far", "blast") > 0f, "Immutable Tether: a point-aimed follow-up walks into range of the enemy shot and lands on it");
            var fromPoint = go(blast, b, 4f, null, UnitCommand.UseActionAt("p", blast, new Vector3(0, 0, 3)));
            Check(DamageFrom(fromPoint, "e", "b") > 0f, "Immutable Tether: from a point-aimed use, the enemy nearest the point");

            // The enemy falls to the first: nothing hangs, and a cut-short follow-up doesn't cost the next use its own.
            int uses = 0;
            var sim2 = DSim(Grown("p", 0, 0, Grow(g => Tie(g, a, b)), a, b), Dummy("e", Team.Enemy, 0, 2, 5000f));
            bool stunned = false;
            RunTo(sim2, 6f, u =>
            {
                if (u.Id == "p" && (uses == 0 || (uses == 1 && stunned && sim2.Now > 2.5f))) { uses++; return UnitCommand.UseAction("p", uses == 1 ? a : b, "e"); }
                return UnitCommand.Idle(u.Id, 0.1f);
            }, () => { if (!stunned && Starts(sim2, "p", "b").Count == 1) { stunned = true; sim2.StunUnit(sim2.GetUnit("p"), 0.5f, sim2.GetUnit("e")); } });
            Check(stunned && Starts(sim2, "p", "a").Count == 2 && Starts(sim2, "p", "b").Count == 2, "Immutable Tether: after a follow-up cut short by a stun, the next b still leads to a");
        }

        // --- Closing in on a target with others packed round it: straight at it, never off to the side or back and forth.
        {
            float worstSide = 0f, worstBack = 0f; int landed = 0, tries = 0;
            foreach (float gap in new[] { 1.2f, 1.6f, 2f, 2.4f, 2.8f })
                foreach (float ox in new[] { -0.6f, 0f, 0.7f })
                {
                    var strike = TestStrike(0.6f, 3.2f);
                    // 'o' stands by the target, on the attacker's side: just where the step in would end.
                    var sim = DSim(Made("p", Team.Player, 0, 0, 200f, null, strike), Dummy("e", Team.Enemy, 0, 3f, 5000f), Dummy("o", Team.Enemy, ox, 3f - gap, 5000f));
                    float z = 0f;
                    tries++;
                    RunTo(sim, 1f, ThenIdle(UnitCommand.UseAction("p", strike, "e")), () =>
                    {
                        var p = sim.GetUnit("p");
                        worstSide = Mathf.Max(worstSide, Mathf.Abs(p.Position.x)); worstBack = Mathf.Max(worstBack, z - p.Position.z); z = p.Position.z;
                    });
                    if (DamageFrom(sim, "e", strike.Id) > 0f) landed++;
                }
            Check(landed == tries && worstSide < 0.05f && worstBack < 0.02f, "Crowded melee: " + landed + "/" + tries + " landed, " + worstSide.ToString("0.00") + "m off the line, " + worstBack.ToString("0.00") + "m back");
        }

        // --- The same after chasing in: it goes toward the target and stops, no sliding back off it.
        {
            float longest = 0f, slowest = 0f; int landed = 0, tries = 0;
            foreach (float gap in new[] { 0.9f, 1.2f, 1.6f, 2f })
                foreach (float ox in new[] { -0.9f, -0.4f, 0f, 0.5f, 1f })
                {
                    var strike = TestStrike(0.6f, 2f);
                    var sim = DSim(Made("p", Team.Player, 0, -8, 200f, null, strike), Dummy("e", Team.Enemy, 0, 3f, 5000f), Dummy("o", Team.Enemy, ox, 3f - gap, 5000f));
                    float walked = 0f; Vector3 at = sim.GetUnit("p").Position;
                    tries++;
                    RunTo(sim, 8f, ThenIdle(UnitCommand.UseActionWhenInRange("p", strike, "e")), () =>
                    {
                        var p = sim.GetUnit("p");
                        walked += BattleSimulation.FlatDistance(at, p.Position); at = p.Position;
                    });
                    longest = Mathf.Max(longest, walked);
                    if (DamageFrom(sim, "e", strike.Id) > 0f) { landed++; slowest = Mathf.Max(slowest, Ev(sim, EventType.Damage).First(x => x.TargetId == "e").SimTime); }
                }
            Check(landed == tries && longest < 13f && slowest < 4f, "Crowded melee, chased into: " + landed + "/" + tries + " landed, at most " + longest.ToString("0.0") + "m walked for the 9.3m there, struck by " + slowest.ToString("0.0") + "s at the latest");
        }

        // --- Follow: lent only within its own range of the FATED enemy, and at that enemy.
        {
            var lead = Ability("lead", "lead", TargetType.Enemy, 8f, 0.2f, 0.2f); lead.Damage = 10f;
            var follow = Ability("follow", "follow", TargetType.Enemy, 7f, 0.2f, 0.2f); follow.Damage = 10f;
            lead.LinkedAction = follow; lead.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Fated, Duration = 5f });
            var sim = DSim(DuelistWith("d", 0, 0, lead), Dummy("near", Team.Player, 5, 3), Dummy("mid", Team.Player, 12, 3), Dummy("e", Team.Enemy, 0, 3, 5000f));
            RunTo(sim, 1f, ThenIdle(UnitCommand.UseAction("d", lead, "e")));
            var n = sim.GetUnit("near"); var m = sim.GetUnit("mid");
            bool lent = n.Actions.Contains(follow), hidden = !m.Actions.Contains(follow), aimed = sim.Grants.TargetFor(n, follow) == sim.GetUnit("e") && sim.Grants.TargetFor(m, follow) == null;
            m.Position = new Vector3(6, 0, 3);
            RunTo(sim, 1.2f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(lent && hidden && aimed && m.Actions.Contains(follow), "Follow: lent in its range of the marked enemy, not out of it, and again once there; its target is that enemy");
        }

        // --- DENSITY: the windup says Heavy; the next one doesn't.
        {
            var strike = TestStrike(0.3f, 3f);
            var comp = Ability("compression", "compression", TargetType.AnyUnit, 15f, 0.5f, 0.3f);
            var sim = DSim(Made("p", Team.Player, 0, 0, 100f, null, strike, comp), Dummy("e", Team.Enemy, 0, 2, 5000f));
            sim.ApplyStatus(sim.GetUnit("p"), new StatusEffect { Id = StatusIds.Density, SourceId = "p", FromAction = comp, ExpiresAt = 50f, Flags = StatusFlags.HeavyAbilities }, sim.GetUnit("p"));
            int uses = 0;
            RunTo(sim, 2.5f, u => u.Id == "p" && uses++ < 2 ? UnitCommand.UseAction("p", strike, "e") : UnitCommand.Idle(u.Id, 0.1f));
            var heavy = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "p" && ((ActionStartedInfo)x.Payload).ActionId == strike.Id).Select(x => ((ActionStartedInfo)x.Payload).Heavy).ToList();
            Check(heavy.Count == 2 && heavy[0] && !heavy[1], "DENSITY: its ability starts as a Heavy windup (" + string.Join(", ", heavy) + ")");
        }
    }
}
