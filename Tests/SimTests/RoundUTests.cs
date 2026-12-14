using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundUTests()
    {
        Console.WriteLine("\nRound U: the tutorial's battle rules (scripted end, idle enemies, spawning, order events, dodge and health floor)");

        // --- HoldVictory: the last enemy falling doesn't end it; FinishBattle does.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI()) { HoldVictory = true };
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "slash"), "e") : UnitCommand.Wait(u.Id, 0.5f), 30);
            bool dead = !sim.GetUnit("e").IsAlive, going = sim.Outcome == BattleOutcome.InProgress;
            float ranTo = sim.Now;
            sim.FinishBattle(BattleOutcome.PlayerVictory);
            sim.FinishBattle(BattleOutcome.PlayerDefeat);   // ignored: already over
            Check(dead && going && ranTo > 5f && sim.Outcome == BattleOutcome.PlayerVictory && Ev(sim, EventType.BattleEnd).Count() == 1,
                "HoldVictory: the enemy is down and the battle still runs at " + ranTo.ToString("0.0") + "s; FinishBattle ends it as a win (once)");
        }

        // --- Without HoldVictory nothing changes: the last kill ends it.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            Run(sim, u => UnitCommand.UseAction(u.Id, A(u, "slash"), "e"), 30);
            Check(sim.Outcome == BattleOutcome.PlayerVictory, "Ordinary battles still end on the last kill");
        }

        // --- SpawnUnitNow: the unit is on the field at once, with its UnitSpawned at the current time.
        {
            var st = new BattleState(); st.Units.Add(U(squad.Melee, "f", Team.Player, 0, 0));
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI()) { HoldVictory = true };
            sim.RunUntilDecision(5f);
            float at = sim.Now;
            sim.SpawnUnitNow(gunner, Team.Enemy, new Vector3(0, 0, 10));
            var spawned = Ev(sim, EventType.UnitSpawned).ToList();
            var u = spawned.Count == 1 ? sim.GetUnit(spawned[0].TargetId) : null;
            Check(u != null && u.Team == Team.Enemy && u.IsAlive && Math.Abs(spawned[0].SimTime - at) < 1e-4f && (u.Position - new Vector3(0, 0, 10)).magnitude < 1.5f,
                "SpawnUnitNow: an enemy stands at the spot right away, UnitSpawned at " + (spawned.Count > 0 ? spawned[0].SimTime.ToString("0.00") : "-") + "s");
        }

        // --- SpawnUnitNow with a loadout: a squad member joins mid-battle with only those abilities (and its basic attack,
        //     Block and Dash), and a fork made from the journal brings it in the same way.
        {
            var st = new BattleState(); st.Units.Add(U(squad.Melee, "f", Team.Player, 0, 0));
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI()) { HoldVictory = true };
            sim.RunUntilDecision(2f);
            var keep = squad.Melee.Actions.First(a => a != null && a.Id != squad.Melee.BasicAttack.Id && a.BehaviorId != "dash" && a.BehaviorId != "block");
            sim.SpawnUnitNow(squad.Melee, Team.Player, new Vector3(4, 0, 0), new[] { keep });
            var id = Ev(sim, EventType.UnitSpawned).Last().TargetId;
            var u = sim.GetUnit(id);
            var fork = sim.Fork();
            var forked = fork.GetUnit(id);
            bool kit = u != null && u.Actions.Contains(keep) && u.Actions.Contains(squad.Melee.BasicAttack)
                       && !u.Actions.Any(a => a != keep && squad.Melee.Actions.Contains(a) && a != squad.Melee.BasicAttack && a.BehaviorId != "dash" && a.BehaviorId != "block" && a.BehaviorId != "vault");
            Check(kit && u.PlayerOrdered && forked != null && forked.Actions.Count == u.Actions.Count,
                "SpawnUnitNow with a loadout: " + (u != null ? u.Actions.Count : 0) + " abilities, ordered by the player, the same in a fork");
        }

        // --- Scripted orders: a held enemy (HoldEnemies) takes the orders submitted for it, in order, then idles again.
        {
            var e = U(gunner, "e", Team.Enemy, 0, 6);
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), e });
            var sim = new BattleSimulation(st, 3) { HoldEnemies = true, HoldVictory = true, PlayerHealthFloor = 0.5f };
            sim.RunUntilDecision(1f);
            sim.SubmitCommand(UnitCommand.UseAction("e", rifle, "f"));
            sim.SubmitCommand(UnitCommand.UseAction("e", rifle, "f"));
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 30);
            int shots = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "rifle_shot");
            Check(shots == 2, "Scripted orders: a held enemy fires the 2 shots it was given (" + shots + "), and nothing more");
        }

        // --- PlaceCover: a low wall between a shooter and its target lowers the target's exposure, for the rest of the battle,
        //     and a fork made from the journal has it too.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), U(gunner, "e", Team.Enemy, 0, 10) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI()) { HoldVictory = true };
            float before = sim.Visibility.GetExposure(sim.GetUnit("e"), sim.GetUnit("f"), false);
            sim.Walls.PlaceCover(new Vector3(0, 0, 1f), Vector3.right, 3f, 1.4f, 0.5f);
            Run(sim, u => UnitCommand.Wait(u.Id, 1f), 30);
            float after = sim.Visibility.GetExposure(sim.GetUnit("e"), sim.GetUnit("f"), false);
            var fork = sim.Fork();
            float forked = fork.Visibility.GetExposure(fork.GetUnit("e"), fork.GetUnit("f"), false);
            var raised = Ev(sim, EventType.WallRaised).ToList();
            Check(before > 0.99f && after < 0.5f && after > 0f && Math.Abs(forked - after) < 1e-4f && sim.Now > 10f && raised.Count == 1 && ((WallInfo)raised[0].Payload).ActionId == null,
                "PlaceCover: exposure " + before.ToString("0.00") + " -> " + after.ToString("0.00") + " behind it after " + sim.Now.ToString("0") + "s (fork " + forked.ToString("0.00") + ")");
        }

        // --- DevRestoreTeam ends a stun as well.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI()) { HoldVictory = true };
            sim.RunUntilDecision(1f);
            sim.ApplyStun(sim.GetUnit("f"), 30f, null);
            float stunnedAt = sim.Now;
            sim.DevRestoreTeam(Team.Player);
            var seg = sim.RunUntilDecision(5f);
            Check(seg.End == SegmentEnd.DecisionNeeded && sim.Now - stunnedAt < 1f, "DevRestoreTeam: a 30s stun ends at once (orders again after " + (sim.Now - stunnedAt).ToString("0.00") + "s)");
        }

        // --- The idle style: an "idle" enemy (the training dummy) never acts or moves, even next to a player unit.
        {
            Check(UnitAIs.Create(IdleAI.Style) is IdleAI, "AI style \"idle\" is IdleAI");
            var e = U(gunner, "e", Team.Enemy, 0, 3); e.AIProfile = IdleAI.Style;
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), e });
            var sim = new BattleSimulation(st, 3);   // the default AIRouter
            var start = e.Position;
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 25);
            bool acted = sim.Timeline.Events.Any(x => x.ActorId == "e" && (x.Type == EventType.Damage || x.Type == EventType.MoveStarted || x.Type == EventType.Dash));   // its idles show as ActionStarted waits
            Check(!acted && (sim.GetUnit("e").Position - start).magnitude < 0.01f && sim.Now > 5f, "Idle enemy: no action or move in " + sim.Now.ToString("0.0") + "s");
        }

        // --- CommandSubmitted (player orders only) and MoveCancelled.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "a", Team.Player, 0, 0), U(squad.Sharpshooter, "b", Team.Player, 3, 0), Dummy("e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var seen = new List<UnitCommand>();
            var cancelled = new List<string>();
            sim.CommandSubmitted += c => seen.Add(c);
            sim.MoveCancelled += u => cancelled.Add(u.Id);
            bool sent = false, stopped = false;
            Run(sim, u =>
            {
                if (u.Id == "a" && !sent) { sent = true; return UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 20)); }
                if (u.Id == "b" && sent && !stopped && sim.GetUnit("a").Phase == UnitPhase.Moving) { stopped = sim.CancelMove("a"); }
                return UnitCommand.Wait(u.Id, 0.3f);
            }, 20);
            Check(seen.Count > 2 && seen.All(c => c.UnitId == "a" || c.UnitId == "b") && seen.Any(c => c.Type == CommandType.Move) && stopped && cancelled.SequenceEqual(new[] { "a" }),
                "Order events: " + seen.Count + " player orders seen (none of the enemy's), one walk stopped");
        }

        // --- A held Focus (stoppable 5s Wait): another unit's turn can stop it, and the unit asks for orders at once; a plain one can't be.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "a", Team.Player, 0, 0), U(squad.Sharpshooter, "b", Team.Player, 3, 0), Dummy("e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var stoppedEvents = new List<string>();
            sim.WaitStopped += u => stoppedEvents.Add(u.Id);
            bool sent = false, plainBlocked = false, stopped = false; float stoppedAt = -1f, askedAgainAt = -1f;
            Run(sim, u =>
            {
                if (u.Id == "a" && !sent) { sent = true; return UnitCommand.Wait(u.Id, 5f, true); }
                if (u.Id == "a" && stopped && askedAgainAt < 0f) askedAgainAt = sim.Now;
                if (u.Id == "b" && sent && !stopped && sim.Now > 1f)
                {
                    string why;
                    plainBlocked = !sim.CanStopWait("b", out why);   // b itself is not waiting now
                    stopped = sim.Plans.Stop("a");
                    stoppedAt = sim.Now;
                }
                return UnitCommand.Wait(u.Id, 0.3f);
            }, 20);
            Check(stopped && plainBlocked && stoppedEvents.SequenceEqual(new[] { "a" }) && askedAgainAt >= 0f && askedAgainAt - stoppedAt < 0.2f,
                "Held Focus: stopped from another unit's turn at " + stoppedAt.ToString("0.0") + "s (5s ordered), asked for orders again at " + askedAgainAt.ToString("0.0") + "s");
            // An ordinary Focus isn't on the stop menu.
            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(squad.Melee, "a", Team.Player, 0, 0), U(squad.Sharpshooter, "b", Team.Player, 3, 0), Dummy("e", Team.Enemy, 0, 30) });
            var sim2 = new BattleSimulation(st2, 3, enemyAI: new WaitAI());
            bool sent2 = false, canStopPlain = false;
            Run(sim2, u =>
            {
                if (u.Id == "a" && !sent2) { sent2 = true; return UnitCommand.Wait(u.Id, 5f); }
                if (u.Id == "b" && sent2 && sim2.Now > 1f && sim2.Now < 4f) { string why; canStopPlain |= sim2.Plans.CanStop("a", out why); }
                return UnitCommand.Wait(u.Id, 0.3f);
            }, 6);
            Check(!canStopPlain, "Plain Focus: not on the stop menu");
        }

        // --- PlayersAlwaysDodge: every attack on the squad is dodged (and offers a dash); off again, they land.
        {
            Func<bool, BattleSimulation> fight = always =>
            {
                var p = U(squad.Melee, "f", Team.Player, 0, 0); p.BaseDodge = 0f;
                var st = new BattleState(); st.Units.AddRange(new[] { p, U(enemies.Wraith, "w", Team.Enemy, 0, 3) });
                var sim = new BattleSimulation(st, 3) { HoldVictory = true, PlayersAlwaysDodge = always, DevInvulnerablePlayers = false };
                Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 40);
                return sim;
            };
            var on = fight(true);
            int dodges = Ev(on, EventType.Dodge).Count(x => x.TargetId == "f"), hits = Ev(on, EventType.Damage).Count(x => x.TargetId == "f");
            int dashes = Ev(on, EventType.Dash).Count(x => x.ActorId == "f" && !((DashInfo)x.Payload).Forced);
            var off = fight(false);
            Check(dodges >= 3 && dashes >= dodges && Ev(off, EventType.Damage).Count(x => x.TargetId == "f") > 0,
                "Always dodge: " + dodges + " attacks dodged, each with a dash (" + dashes + "; " + hits + " landed anyway, a dash that didn't get out of reach); without it no dodges");
        }

        // --- PlayerHealthFloor: damage stops at the floor's share of max health.
        {
            var p = U(squad.Melee, "f", Team.Player, 0, 0); p.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, U(enemies.Wraith, "w1", Team.Enemy, 0, 3), U(enemies.Wraith, "w2", Team.Enemy, 2, 3), U(enemies.Wraith, "w3", Team.Enemy, -2, 3) });
            var sim = new BattleSimulation(st, 3) { HoldVictory = true, PlayerHealthFloor = 0.5f };
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 120);
            var f = sim.GetUnit("f");
            float taken = Ev(sim, EventType.Damage).Where(x => x.TargetId == "f").Sum(x => ((DamageInfo)x.Payload).Amount);
            Check(f.IsAlive && Math.Abs(f.Health - 0.5f * f.MaxHealth) < 0.01f && taken > 0f && sim.Outcome == BattleOutcome.InProgress,
                "Health floor 50%: the Fighter is held at " + f.Health.ToString("0.0") + " / " + f.MaxHealth.ToString("0") + " after " + taken.ToString("0") + " damage");
        }

        // --- DevGrantTeamStatus: an UNKILLABLE squad stays on 1 health against three Wraiths, and a fork made from the journal agrees.
        {
            var p = U(squad.Melee, "f", Team.Player, 0, 0); p.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, U(enemies.Wraith, "w1", Team.Enemy, 0, 3), U(enemies.Wraith, "w2", Team.Enemy, 2, 3), U(enemies.Wraith, "w3", Team.Enemy, -2, 3) });
            var sim = new BattleSimulation(st, 3) { HoldVictory = true };
            sim.RunUntilDecision(0.1f);
            sim.DevGrantTeamStatus(Team.Player, StatusIds.Unkillable, StatusFlags.Unkillable);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 120);
            var f = sim.GetUnit("f");
            var fork = sim.Fork();
            bool shown = f.Statuses.Any(x => x.Id == StatusIds.Unkillable);
            Check(f.IsAlive && f.Health <= 1.01f && shown && fork.GetUnit("f").IsAlive && Math.Abs(fork.GetUnit("f").Health - f.Health) < 1e-4f,
                "Unkillable squad: the Fighter is held at " + f.Health.ToString("0.0") + " health after " + sim.Now.ToString("0") + "s of three Wraiths (fork agrees)");
        }

        // --- DevEndRecovery: a unit recovering from an attack is ready at once.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI()) { HoldVictory = true };
            var f = sim.GetUnit("f");
            float recovering = -1f;
            for (int i = 0; i < 40 && recovering < 0f; i++)
            {
                var seg = sim.RunUntilDecision(0.1f);
                if (f.Phase == UnitPhase.Recovery) { recovering = sim.Now; break; }
                if (seg.End == SegmentEnd.DecisionNeeded) foreach (var d in seg.Decisions) sim.SubmitCommand(d.UnitId == "f" && f.ActiveAction == null ? UnitCommand.UseActionWhenInRange("f", f.Actions.First(a => a != null && a.Id == f.BasicAttackId), "e") : UnitCommand.Wait(d.UnitId, 0.1f));
            }
            float endsWas = f.PhaseEndsAt;
            sim.DevEndRecovery("f");
            var next = sim.RunUntilDecision(5f);
            Check(recovering >= 0f && endsWas - recovering > 0.1f && next.End == SegmentEnd.DecisionNeeded && sim.Now - recovering < 0.1f,
                "DevEndRecovery: orders again " + (sim.Now - recovering).ToString("0.00") + "s into a recovery that had " + (endsWas - recovering).ToString("0.00") + "s left");
        }
    }
}
