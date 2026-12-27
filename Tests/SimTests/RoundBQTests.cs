using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBQTests()
    {
        Console.WriteLine("\nRound BQ: map objectives (Fifth Notion, Obliterator, Convergence), ally abilities on neutrals, shields hold channels");
        Func<Unit, UnitCommand> waitAll = u => UnitCommand.Wait(u.Id, 0.2f);

        // --- Ally abilities go on neutral units too (not on enemies).
        {
            var allyDef = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, squad.Strategist, squad.Duelist }
                .SelectMany(c => c.Actions).First(a => a != null && a.Targeting == TargetType.Ally && !a.CannotTargetSelf);
            var p = U(squad.Tank, "p", Team.Player, 0, 0);
            if (!p.Actions.Contains(allyDef)) p.Actions.Add(allyDef);
            var neutral = Dummy("n", Team.Rogue, 1.5f, 0); var foe = Dummy("f", Team.Enemy, -1.5f, 0);
            var sim = DSim(p, neutral, foe);
            string why1, why2;
            bool onNeutral = sim.CanUse(sim.GetUnit("p"), allyDef, sim.GetUnit("n"), out why1);
            bool onFoe = sim.CanUse(sim.GetUnit("p"), allyDef, sim.GetUnit("f"), out why2);
            Check(onNeutral && !onFoe, "Ally abilities: " + allyDef.DisplayName + " can go on a neutral unit (" + (why1 ?? "ok") + "), not on an enemy (" + why2 + ")");
        }

        // --- A shielded, channeling unit: a hit its shield soaks whole keeps the channel; one past it breaks it.
        {
            var o = U(enemies.Obliterator, "o", Team.Enemy, 0, 0);
            var p = U(squad.Tank, "p", Team.Player, 0, 3); p.MaxHealth = p.Health = 5000f;
            var hitter = U(squad.Melee, "h", Team.Enemy, 0, 4.4f);
            var sim = DSim(o, p, hitter);
            p = sim.GetUnit("p");
            var overwrite = enemies.Obliterator.ProximityAction;
            bool ordered = false, hit1 = false, hit2 = false; bool keptAfterSoak = false, brokeAfter = false; float soakAt = -1f;
            RunTo(sim, 6f, u =>
            {
                if (u.Id == "p" && !ordered && u.Actions.Contains(overwrite)) { ordered = true; return UnitCommand.UseAction(u.Id, overwrite, u.Id); }
                if (u.Id == "h" && ordered && !hit1 && sim.IsChanneling(p))
                {
                    hit1 = true; soakAt = sim.Now;
                    sim.ApplyStatus(p, new StatusEffect { Id = StatusIds.Shielded, SourceId = p.Id, ExpiresAt = sim.Now + 10f, Shield = 500f }, p);
                    return UnitCommand.UseAction(u.Id, A(u, u.BasicAttackId), "p");
                }
                if (u.Id == "h" && hit1 && !hit2 && sim.Now > soakAt + 1.5f)
                {
                    keptAfterSoak = sim.IsChanneling(p);
                    hit2 = true;
                    p.Statuses.RemoveAll(s => s.Id == StatusIds.Shielded);
                    return UnitCommand.UseAction(u.Id, A(u, u.BasicAttackId), "p");
                }
                if (u.Id == "h" && hit2 && !brokeAfter) brokeAfter = !sim.IsChanneling(p);
                return UnitCommand.Wait(u.Id, 0.1f);
            });
            bool landed = Ev(sim, EventType.Damage).Count(e => e.TargetId == "p") >= 2 || Ev(sim, EventType.ShieldChanged).Any(e => e.ActorId == "p");
            Check(ordered && keptAfterSoak && landed, "Shields: a hit the shield soaked whole leaves the channel running (" + keptAfterSoak + "; " + string.Join(" | ", sim.Timeline.Events.Where(x => (x.ActorId == "p" || x.TargetId == "p") && x.SimTime < soakAt + 1.6f && x.SimTime > soakAt - 0.1f).Select(x => x.SimTime.ToString("0.00") + " " + x.Type + (x.Type == EventType.ChannelEnded ? " " + ((ChannelInfo)x.Payload).Reason : ""))) + ")");
            Check(brokeAfter || !sim.IsChanneling(p), "Shields: with no shield left, the next hit breaks the channel");
        }

        // --- Obliterator: Overwrite for the squad within 5m only; PURGE MINDS stuns everyone alike.
        {
            var o = U(enemies.Obliterator, "o", Team.Enemy, 0, 0);
            var near = U(squad.Tank, "near", Team.Player, 0, 3); var mid = U(squad.Tank, "mid", Team.Player, 12.5f, 0); var far = U(squad.Tank, "far", Team.Player, 0, 30);
            foreach (var u in new[] { near, mid, far }) u.MaxHealth = u.Health = 5000f;
            var sim = DSim(o, near, mid, far);
            var purge = enemies.Obliterator.Actions[0];
            RunTo(sim, 7.6f, u =>
            {
                string no;
                return u.Id == "o" && sim.CanUse(u, purge, u, out no) ? UnitCommand.UseAction(u.Id, purge, u.Id) : UnitCommand.Wait(u.Id, 0.1f);
            });
            float first = Ev(sim, EventType.ActionStarted).Where(e => e.ActorId == "o" && ((ActionStartedInfo)e.Payload).ActionId == purge.Id).Select(e => e.SimTime).DefaultIfEmpty(-1f).First();
            Check(first >= 5f && first < 5.3f, "PURGE MINDS: on cooldown as the battle starts, first cast at " + first.ToString("0.0") + "s");
            var overwrite = enemies.Obliterator.ProximityAction;
            Check(sim.GetUnit("near").Actions.Contains(overwrite) && !sim.GetUnit("far").Actions.Contains(overwrite) && !sim.GetUnit("mid").Actions.Contains(overwrite),
                "Obliterator: Overwrite for squad units within 5m only");
            Func<string, float> stun = id => Ev(sim, EventType.Stun).Where(e => e.TargetId == id).Select(e => ((StunInfo)e.Payload).Duration).DefaultIfEmpty(0f).Max();
            Check(new[] { "near", "mid", "far" }.All(id => Math.Abs(stun(id) - 2f) < 0.05f),
                "PURGE MINDS: " + stun("near").ToString("0.00") + "s at 3m, " + stun("mid").ToString("0.00") + "s at 12.5m, " + stun("far").ToString("0.00") + "s at 30m");
        }

        // --- Overwrite: the channel fills the Obliterator's strain; at max it goes over to the squad; an Unravel sends it back.
        {
            var o = U(enemies.Obliterator, "o", Team.Enemy, 0, 0);
            var p = U(squad.Tank, "p", Team.Player, 0, 3); p.MaxHealth = p.Health = 5000f;
            var e = Dummy("e", Team.Enemy, 0, -20, 5000f);
            var sim = DSim(o, p, e);
            o = sim.GetUnit("o");
            var overwrite = enemies.Obliterator.ProximityAction;
            bool ordered = false; float flippedAt = -1f;
            RunTo(sim, 8f, u =>
            {
                if (flippedAt < 0f && o.Team == Team.Player) flippedAt = sim.Now;
                if (u.Id == "p" && !ordered && u.Actions.Contains(overwrite)) { ordered = true; return UnitCommand.UseAction(u.Id, overwrite, u.Id); }
                return UnitCommand.Wait(u.Id, 0.1f);
            });
            bool over = o.Team == Team.Player && o.AIControlled && o.IsAlive;
            bool channelDone = !sim.IsChanneling(sim.GetUnit("p"));
            Check(ordered && over && channelDone, "Overwrite: the Obliterator goes over to the squad at max strain (" + (flippedAt >= 0f ? "by " + flippedAt.ToString("0.0") + "s" : "never") + ", strain " + o.Strain.ToString("0") + "/" + o.MaxStrain + ", team " + o.Team + "; " + string.Join(" | ", sim.Timeline.Events.Where(x => x.ActorId == "p" && x.Type != EventType.StrainChanged).Take(8).Select(x => x.SimTime.ToString("0.00") + " " + x.Type + (x.Type == EventType.ChannelEnded ? " " + ((ChannelInfo)x.Payload).Reason : x.Type == EventType.ActionStarted ? " " + ((ActionStartedInfo)x.Payload).ActionId : ""))) + "), and the channel ends");
            // On the squad's side, PURGE MINDS stuns the enemies, not the squad.
            sim.ForceAction(o, enemies.Obliterator.Actions[0], o.Id);
            int before = Ev(sim, EventType.Stun).Count();
            RunTo(sim, sim.Now + 2.3f, waitAll);
            var stunned = Ev(sim, EventType.Stun).Skip(before).Select(x => x.TargetId).ToList();
            Check(stunned.Contains("e") && !stunned.Contains("p"), "Gone over: PURGE MINDS stuns the enemies (" + string.Join(", ", stunned) + "), not the squad");
            sim.UnravelUnit(o, sim.GetUnit("e"));
            Check(o.Team == Team.Enemy && !o.AIControlled && o.Strain < 1f, "An Unravel sends the Obliterator back to the enemies (strain " + o.Strain.ToString("0") + ")");
        }

        // --- Fifth Notion: a carrier struck 3s in; BROKEN ASCENSION's boons; its killer is struck in turn and Temperance comes sooner.
        {
            var m = U(enemies.Monarch, "m", Team.Enemy, 0, 15); var b = U(enemies.Brutebeast, "b", Team.Enemy, 5, 15);
            var p = U(squad.Tank, "p", Team.Player, 0, 0); p.MaxHealth = p.Health = 5000f;
            var sim = DSim(m, b, p);
            sim.Temperance.Start(60f);
            var asc = enemies.FifthNotion.Actions[0];
            sim.StartFifthNotion(enemies.Monarch, asc, 3f, 15f);
            m = sim.GetUnit("m");
            float baseHealth = m.MaxHealth, baseStrain = m.MaxStrain, baseMove = m.EffectiveMoveSpeed();
            RunTo(sim, 2.9f, waitAll);
            bool notYet = m.ActiveAction == null || m.ActiveAction.Definition != asc;
            RunTo(sim, 3.2f, waitAll);
            bool struck = m.ActiveAction != null && m.ActiveAction.Definition == asc && m.IsUnstoppable && Ev(sim, EventType.SkyBeam).Any(x => x.TargetId == "m");
            RunTo(sim, 6.5f, waitAll);
            bool boons = Math.Abs(m.MaxHealth - baseHealth - 150f) < 0.01f && Math.Abs(m.MaxStrain - baseStrain - 100f) < 0.01f && Math.Abs(m.EffectiveMoveSpeed() / baseMove - 1.5f) < 0.01f
                         && m.HasStatus(BrokenAscensionBehavior.StatusId) && sim.State.ExtraActions.Contains(asc);
            Check(notYet && struck, "Fifth Notion: the Monarch is struck by the beam at 3s and casts BROKEN ASCENSION, UNSTOPPABLE");
            Check(boons, "BROKEN ASCENSION: +150 max health (" + baseHealth + " -> " + m.MaxHealth + "), +100 max strain (" + baseStrain + " -> " + m.MaxStrain + "), walking x1.5, from its action speed alone (" + (m.EffectiveMoveSpeed() / baseMove).ToString("0.00") + ", status " + m.HasStatus(BrokenAscensionBehavior.StatusId) + ", known " + sim.State.ExtraActions.Contains(asc) + "), for the battle");
            float arrives = sim.Temperance.ArrivesAt;
            m.LastAttackerId = "p"; m.Health = 0f;
            RunTo(sim, sim.Now + 0.1f, waitAll);
            p = sim.GetUnit("p");
            Check(!m.IsAlive && Math.Abs(arrives - sim.Temperance.ArrivesAt - 15f) < 0.01f && p.ActiveAction != null && p.ActiveAction.Definition == asc,
                "Its death: Temperance 15s sooner (" + (arrives - sim.Temperance.ArrivesAt).ToString("0") + "s), and its killer is struck and casts it");
        }

        // --- The builder: Fifth Notion only with an enemy of 5+ points, costing 2 + half of it, the carrier on the field from the start.
        {
            var fifthOpt = Opt(enemies.FifthNotion, 2, 1, 1); fifthOpt.Rules.Add(new MissionRule { Id = FifthNotionRule.Id });
            var monarch = Opt(enemies.Monarch, 6, 1, 1);
            var caster = Opt(enemies.Caster, 3, 1, 4);
            var with = new MissionBuilderSettings { StartingPoints = 30, PointsPerMission = 0, ObjectivesMin = 1, ObjectivesMax = 1, MaxObjectives = 1, FirstWavePoints = 5, FirstWavePointsPerMission = 0,
                                                    Enemies = new List<SpawnOption> { caster, monarch }, Objectives = new List<SpawnOption> { fifthOpt } };
            int picked = 0; bool costOk = true, carrierFirst = true, budget = true;
            for (int seed = 0; seed < 30; seed++)
            {
                var plan = MissionBuilder.Build(with, 3, new List<string> { "a" }, id => 0, new MissionRunState(), new System.Random(seed));
                var o = plan.Objectives.FirstOrDefault(x => x.UnitId == fifthOpt.UnitId);
                if (o == null) continue;
                picked++;
                costOk &= o.CarrierUnitId == monarch.UnitId && MissionBuilder.CarrierObjectiveCost(fifthOpt, monarch) == 5 && o.SpawnPoint == -1;
                carrierFirst &= plan.Enemies.Any(e => e.UnitId == monarch.UnitId && e.ArriveAfter == 0f);
                int enemyPts = plan.Enemies.Sum(e => e.Count * (e.UnitId == monarch.UnitId ? 6 : 3));
                budget &= plan.PointsSpent == enemyPts + 5 && plan.PointsSpent <= plan.Points;
            }
            var without = new MissionBuilderSettings { StartingPoints = 30, PointsPerMission = 0, ObjectivesMin = 1, ObjectivesMax = 1, MaxObjectives = 1,
                                                       Enemies = new List<SpawnOption> { caster }, Objectives = new List<SpawnOption> { fifthOpt } };
            int never = Enumerable.Range(0, 20).Sum(seed => MissionBuilder.Build(without, 3, new List<string> { "a" }, id => 0, new MissionRunState(), new System.Random(seed)).Objectives.Count);
            Check(picked == 30 && costOk && carrierFirst && budget, "Builder: Fifth Notion carried by the Monarch, for 2 + 3 points, the Monarch in the first wave (" + picked + "/30)");
            Check(never == 0, "Builder: with no enemy of 5+ points, no Fifth Notion");
        }

        // --- Convergence's storm: sight in and out cut; the fallen inside rise as Wraiths at half; Wraiths never; an Unravel blows it away.
        {
            var c = U(enemies.Convergence, "c", Team.Rogue, 0, 0);
            var p = U(squad.Sharpshooter, "p", Team.Player, 0, 10); var q = U(squad.Melee, "q", Team.Player, 0, 40); var r = U(squad.Melee, "r", Team.Player, 0, -40);
            var s1 = U(squad.Melee, "s1", Team.Player, 40, 40); var s2 = U(squad.Melee, "s2", Team.Player, 40, -40);
            var e = U(enemies.Brutebeast, "e", Team.Enemy, 0, -10);
            foreach (var u in new[] { p, q, r, s1, s2 }) u.MaxHealth = u.Health = 5000f;
            var sim = DSim(c, p, q, r, s1, s2, e);
            Func<string, string, bool> sight = (a, bb) => sim.Visibility.HasLineOfSight(sim.GetUnit(a), sim.GetUnit(bb));
            Check(!sight("p", "q") && !sight("q", "p") && sight("p", "e") && !sight("q", "r") && sight("s1", "s2"),
                "Mnemonic Storm: no sight in or out of it, nor across it; inside, and past it, as usual");
            RunTo(sim, 0.2f, waitAll);
            bool announced = Ev(sim, EventType.StormChanged).Any(x => x.ActorId == "c" && ((StormInfo)x.Payload).Active);
            e = sim.GetUnit("e");
            float eMax = e.MaxHealth, eStrain = e.MaxStrain;
            e.Health = 0f;
            RunTo(sim, 0.4f, waitAll);
            var risen = sim.State.Units.Where(u => u.Definition == enemies.Wraith && u.IsAlive).ToList();
            Check(announced && risen.Count == 1 && risen[0].Team == Team.Enemy && Math.Abs(risen[0].MaxHealth - eMax * 0.5f) < 0.01f && Math.Abs(risen[0].MaxStrain - eStrain * 0.5f) < 0.01f,
                "Mnemonic Storm: a Brutebeast falling in it rises as a Wraith with half its health and strain (" + (risen.Count > 0 ? risen[0].MaxHealth.ToString("0") : "none") + ")");
            if (risen.Count > 0) { risen[0].Health = 0f; RunTo(sim, 0.6f, waitAll); }
            Check(sim.State.Units.Count(u => u.Definition == enemies.Wraith) == 1, "Mnemonic Storm: a Wraith falling in it stays down");
            sim.UnravelUnit(sim.GetUnit("c"), sim.GetUnit("p"));
            RunTo(sim, 0.8f, waitAll);
            bool down = !sim.StormUp(sim.GetUnit("c")) && sight("p", "q");
            var e2 = U(enemies.Caster, "e2", Team.Enemy, 0, -5); sim.State.Units.Add(e2); e2.Health = 0f;
            RunTo(sim, 1f, waitAll);
            bool noRise = sim.State.Units.Count(u => u.Definition == enemies.Wraith) == 1;
            RunTo(sim, 5.5f, waitAll);
            Check(down && noRise && sim.StormUp(sim.GetUnit("c")) && Ev(sim, EventType.StormChanged).Count(x => x.ActorId == "c") >= 3,
                "Unravelled: the storm is gone for the stun (no sight cut, nobody rises), then reforms");
        }

        // --- ANAMNESIS: a killing blow instead casts it; shielded, it channels Wraiths beside it every 0.5s, then dies.
        {
            var c = U(enemies.Convergence, "c", Team.Rogue, 0, 0);
            var p = U(squad.Tank, "p", Team.Player, 0, 40); p.MaxHealth = p.Health = 5000f;
            var sim = DSim(c, p);
            c = sim.GetUnit("c");
            c.LastAttackerId = "p"; c.Health = 0f;
            RunTo(sim, 0.1f, waitAll);
            bool held = c.IsAlive && c.ActiveAction != null && c.ActiveAction.Definition == enemies.Convergence.LastStandAction;
            RunTo(sim, 1f, waitAll);
            bool shielded = c.ShieldTotal() > 49f && sim.IsChanneling(c);
            RunTo(sim, 12f, waitAll);
            int wraiths = sim.State.Units.Count(u => u.Definition == enemies.Wraith && u.Team == Team.Enemy);
            Check(held && shielded, "ANAMNESIS: cast instead of dying, then a 50 shield and the channel");
            Check(!c.IsAlive && wraiths >= 18 && wraiths <= 22, "ANAMNESIS: " + wraiths + " Wraiths over the 10s channel (one every 0.5s), then it dies");
        }

        // --- Convergence comes onto the field HIDDEN for its first 10s (nobody can target it), then it can be.
        {
            var c = U(enemies.Convergence, "c", Team.Rogue, 0, 0);
            var p = U(squad.Tank, "p", Team.Player, 0, 40); p.MaxHealth = p.Health = 5000f;
            var sim = DSim(c, p);
            c = sim.GetUnit("c");
            RunTo(sim, 0.2f, waitAll);
            bool hidden = c.IsHidden && !sim.IsTargetableBy(c, sim.GetUnit("p"));
            RunTo(sim, 10.3f, waitAll);
            Check(hidden && !c.IsHidden && sim.IsTargetableBy(c, sim.GetUnit("p")), "Convergence: HIDDEN for its first 10s, then targetable");
        }

        // --- A charge whose reach grows with it (Howling End): the reach shown is the reach it has now.
        {
            var howling = squad.Forsaken.Actions.Concat(squad.Forsaken.Actions.Where(a => a != null && a.DivergedVersion != null).Select(a => a.DivergedVersion)).First(a => a != null && a.BehaviorId == "howling_end");
            var b = ActionBehaviors.Get("howling_end");
            var f = U(squad.Forsaken, "f", Team.Player, 0, 0);
            var sim = DSim(f, Dummy("e", Team.Enemy, 0, 30));
            Check(Math.Abs(b.ChargeRangeScale(howling, 0f) - 1f) < 1e-4f && Math.Abs(b.ChargeRangeScale(howling, 1f) - 3f) < 1e-4f && Math.Abs(b.ChargeRangeScale(howling, 0.5f) - 2f) < 1e-4f
                  && Math.Abs(sim.ReachNow(sim.GetUnit("f"), howling) - sim.GetUnit("f").ActionStat(howling, ActionStat.Range)) < 1e-4f,
                "Howling End: its reach grows with the charge, x1 to x3 (not charging: its own Range)");
        }

        // --- Convergence goes where its storm takes in the most units, of either side, within 30m of the centre (a start outside heads in).
        {
            var c = U(enemies.Convergence, "c", Team.Rogue, 45, 0); c.Definition.StormRadius = 10.8f;
            var lone = Dummy("lone", Team.Player, 28, 0, 50000f);
            var crowd = new[] { Dummy("a1", Team.Player, -20, 0, 50000f), Dummy("a2", Team.Enemy, -20, 14, 50000f), Dummy("a3", Team.Enemy, -11, 6, 50000f) };
            var sim = DSim(new[] { c, lone }.Concat(crowd).ToArray());
            sim.State.Terrain.AreaMin = new Vector2(-60f, -60f); sim.State.Terrain.AreaMax = new Vector2(60f, 60f);
            c = sim.GetUnit("c");
            var ai = new StormAI(); float arrived = -1f, strayed = 0f; bool left = false;
            RunTo(sim, 45f, u => u.Id == "c" ? ai.Decide(sim, u) : UnitCommand.Wait(u.Id, 0.2f), () =>
            {
                bool all = crowd.All(o => BattleSimulation_Flat(sim.GetUnit(o.Id).Position, c.Position) <= c.Definition.StormRadius);
                if (all && arrived < 0f) arrived = sim.Now;
                if (!all && arrived >= 0f) left = true;
                float d = new Vector2(c.Position.x, c.Position.z).magnitude;
                if (sim.Now > 10f) strayed = Mathf.Max(strayed, d);
            });
            Check(arrived > 0f && !left && strayed <= 30.5f, "Convergence: past the lone unit to the three together, by " + arrived.ToString("0") + "s, and stays on them (within " + strayed.ToString("0.0") + "m of the centre)");
            c.Definition.StormRadius = 25f;
        }
    }
}
