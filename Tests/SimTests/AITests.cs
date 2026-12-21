using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    static void AITests()
    {
        Console.WriteLine("\nEnemy AI tests");

        // --- Block: a heavy strike winding up on a waiting Fighter is met with a guard that is up when it lands.
        {
            var p = U(brawler, "p", Team.Player, 0, 0);
            var e = U(squad.Melee, "e", Team.Enemy, 0, 1.4f); e.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 41, enemyAI: FirstWaitThenAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, heavy, "e") : UnitCommand.Wait(u.Id, 5f), 6);
            var hitAt = Ev(sim, EventType.Damage).Concat(Ev(sim, EventType.Miss)).Where(x => x.ActorId == "p").Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            var blocks = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "block").Select(x => x.SimTime).ToList();
            Check(blocks.Count > 0, "the Fighter blocks the heavy strike (" + blocks.Count + " blocks)");
            if (blocks.Count > 0)
                Check(blocks[0] <= hitAt && blocks[0] >= hitAt - TestKits.BlockSeconds, "the guard is up when it lands (block at " + blocks[0].ToString("0.00") + "s, hit at " + hitAt.ToString("0.00") + "s)");
        }

        // --- Dash: a Sharpshooter about to be struck in melee dashes out of reach and the strike whiffs.
        {
            var p = U(brawler, "p", Team.Player, 0, 0);
            var e = U(squad.Sharpshooter, "e", Team.Enemy, 0, 1.4f);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 42, enemyAI: FirstWaitThenAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, heavy, "e") : UnitCommand.Wait(u.Id, 5f), 6);
            bool dashed = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "dash" && x.SimTime < 0.9f);
            bool whiffed = Ev(sim, EventType.Miss).Any(x => x.ActorId == "p" && ((MissInfo)x.Payload).Reason == "out_of_range");
            Check(dashed, "the Sharpshooter dashes during the windup");
            Check(whiffed, "the strike whiffs out of range");
        }

        // --- Kiting: a gunner with a brawler next to it backs off past KeepDistance, then shoots.
        {
            var p = U(brawler, "p", Team.Player, 0, 0); p.BaseDodge = 1f;
            var e = U(gunner, "e", Team.Enemy, 0, 3);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 43);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 30);
            var ai = new BasicEnemyAI();
            bool shot = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "rifle_shot");
            Check(Ev(sim, EventType.MoveStarted).Any(x => x.ActorId == "e" && x.SimTime < 0.1f), "the gunner backs off first instead of shooting point blank");
            Check(shot, "and shoots once clear");
            float d = Vector3.Distance(sim.GetUnit("e").Position, sim.GetUnit("p").Position);
            Check(d >= ai.Defaults.KeepDistance - 0.5f, "it keeps its distance (" + d.ToString("0.0") + "m)");
        }

        // --- Kiting stops when the brawler is stunned: shoot it instead.
        {
            var p = U(brawler, "p", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 3);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 44);
            var sp = sim.State.GetUnit("p"); sp.Phase = UnitPhase.Stunned; sp.PhaseEndsAt = 3f;
            var cmd = new BasicEnemyAI().Decide(sim, sim.GetUnit("e"));
            Check(cmd.Type == CommandType.Action && cmd.TargetUnitId == "p", "a gunner next to a stunned brawler shoots it (" + cmd.Type + ")");
        }

        // --- Melee picks the combo: a stunned target a bit further away beats a fresh one next to it.
        {
            var near = U(gunner, "near", Team.Player, 0, 2.5f);
            var far = U(gunner, "far", Team.Player, 3, 5f);
            var e = U(brawler, "e", Team.Enemy, 0, 0);
            var st = new BattleState(); st.Units.AddRange(new[] { near, far, e });
            var sim = new BattleSimulation(st, 45);
            var f = sim.State.GetUnit("far"); f.Phase = UnitPhase.Stunned; f.PhaseEndsAt = 3f;
            var cmd = new BasicEnemyAI().Decide(sim, sim.GetUnit("e"));
            Check(cmd.TargetUnitId == "far", "the brawler goes for the stunned target (" + cmd.TargetUnitId + ")");
            f.PhaseEndsAt = 0.5f;   // wears off before it could land
            cmd = new BasicEnemyAI().Decide(sim, sim.GetUnit("e"));
            Check(cmd.TargetUnitId == "near", "but not when the stun ends before the hit would land (" + cmd.TargetUnitId + ")");
        }

        // --- Melee approach: from far off with an enemy shooter watching, it hops to a spot the shooter can't see.
        {
            var g = U(gunner, "g", Team.Player, 0, 0);
            var e = U(brawler, "e", Team.Enemy, 5, 20);
            var st = new BattleState(); st.Units.AddRange(new[] { g, e });
            st.Occluders.Add(new Occluder { Id = "rock", Position = new Vector3(3f, 0f, 14f), Radius = 1.8f, Height = 3f });
            var sim = new BattleSimulation(st, 46);
            var cmd = new BasicEnemyAI().Decide(sim, sim.GetUnit("e"));
            Check(cmd.Type == CommandType.Move, "it moves in hops rather than charging in the open (" + cmd.Type + ")");
            if (cmd.Type == CommandType.Move)
            {
                var ghost = sim.GetUnit("e").Snapshot(); ghost.Position = cmd.TargetPos;
                Check(!sim.Visibility.HasLineOfSight(sim.GetUnit("g"), ghost), "to a spot out of the gunner's sight (" + cmd.TargetPos + ")");
                Check(Vector3.Distance(cmd.TargetPos, g.Position) < Vector3.Distance(e.Position, g.Position) - 1f, "that is still closer");
            }
        }
    }

    /// <summary>Waits 0.5s on its first decision (so the player acts first), then plays BasicEnemyAI.</summary>
    static IUnitAI FirstWaitThenAI()
    {
        var ai = new BasicEnemyAI(); bool first = true;
        return new FuncAI((s, u) => { if (first) { first = false; return UnitCommand.Wait(u.Id, 0.5f); } return ai.Decide(s, u); });
    }

    /// <summary>The real enemy AI against random players: it must never crash or stall a battle.</summary>
    static void AIBattles(int count)
    {
        Console.WriteLine("\nBattles vs BasicEnemyAI (" + count + ")");
        var outcomes = new Dictionary<BattleOutcome, int>();
        int exceptions = 0, unfinished = 0, blocks = 0, dashes = 0, whiffs = 0, stuck = 0;
        double total = 0;
        for (int seed = 0; seed < count; seed++)
        {
            try
            {
                var st = new BattleState();
                st.Units.Add(U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11));
                st.Units.Add(U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f));
                st.Units.Add(U(squad.Tank, "P_tk", Team.Player, 2, -8));
                st.Units.Add(U(squad.Melee, "P_mf", Team.Player, 6, -8.5f));
                st.Units.Add(U(squad.Sharpshooter, "E_ss", Team.Enemy, -5, 10));
                st.Units.Add(U(gunner, "E_g2", Team.Enemy, 5, 10));
                st.Units.Add(U(squad.Melee, "E_mf", Team.Enemy, -2, 8));
                st.Units.Add(U(squad.Tank, "E_tk", Team.Enemy, 2, 8));
                if (seed % 2 == 0) st.Terrain = ArenaTerrain();
                var playerAI = new RandomAI(seed * 7 + 3);
                var sim = new BattleSimulation(st, seed + 1000);
                Run(sim, u => playerAI.Decide(sim, u), 3000);
                if (sim.Outcome == BattleOutcome.InProgress) unfinished++;
                if (sim.Outcome == BattleOutcome.InProgress && sim.State.Units.Any(x => x.IsAlive && x.Team == Team.Player && (x.RedirectPending || (x.Hovering && !x.Hover.OutlastsActions) || x.Phase == UnitPhase.Channeling))) stuck++;
                outcomes[sim.Outcome] = outcomes.TryGetValue(sim.Outcome, out var n) ? n + 1 : 1;
                total += sim.Now;
                foreach (var e in sim.Timeline.Events)
                {
                    if (e.Type == EventType.ActionStarted && e.ActorId.StartsWith("E_"))
                    {
                        var id = ((ActionStartedInfo)e.Payload).ActionId;
                        if (id == "block") blocks++;
                        if (id == "dash") dashes++;
                    }
                    if (e.Type == EventType.Miss && e.TargetId != null && e.TargetId.StartsWith("E_") && ((MissInfo)e.Payload).Reason == "out_of_range") whiffs++;
                }
            }
            catch (Exception ex)
            {
                exceptions++;
                if (exceptions <= 3) Console.WriteLine("  seed " + seed + ": " + ex);
            }
        }
        Console.WriteLine("  outcomes: " + string.Join(", ", outcomes.Select(kv => kv.Key + "=" + kv.Value)) + ", avg " + (total / count).ToString("0.0") + "s");
        Console.WriteLine("  enemy blocks " + blocks + ", dashes " + dashes + ", player attacks whiffed out of range " + whiffs);
        Check(exceptions == 0, "no exceptions");
        // An AI-played summon chasing a ranged enemy that keeps running from it, with the random squad never finishing it off,
        // can go on for ever: a few such chases are allowed, a unit stuck in a mechanic (redirect, flight, channel) never is.
        Check(stuck == 0 && unfinished <= 8, "battles finish (" + unfinished + " endless AI chases, " + stuck + " stuck)");
    }
}
