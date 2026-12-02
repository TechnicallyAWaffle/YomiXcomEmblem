using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static SquadAssets.Enemies enemies;

    class StandStill : IUnitAI { public UnitCommand Decide(BattleSimulation sim, Unit unit) { return UnitCommand.Wait(unit.Id, 0.5f); } }

    static IEnumerable<ActionStartedInfo> Starts(BattleSimulation sim, string actor) { return Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == actor).Select(x => (ActionStartedInfo)x.Payload); }

    /// <summary>Was 'id' marked at time t (from the status events)?</summary>
    static bool MarkedAt(BattleSimulation sim, string id, float t)
    {
        bool marked = false;
        foreach (var e in sim.Timeline.Events)
        {
            if (e.SimTime > t + 1e-4f) break;
            if (e.Type == EventType.StatusApplied && e.TargetId == id && (string)e.Payload == StatusIds.Marked) marked = true;
            if (e.Type == EventType.StatusExpired && e.ActorId == id && (string)e.Payload == StatusIds.Marked && e.SimTime < t - 1e-4f) marked = false;   // expiring on the very tick the snipe started: the AI still saw it
        }
        return marked;
    }

    static void EnemyTests()
    {
        Console.WriteLine("\nEnemy types: Sniper, Assassin, Skirmisher, Healer (AI profiles)");
        UnitAIs.Register("test_still", new StandStill());

        // --- The default AI plays each unit by its profile.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Sniper, "s", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 12) });
            var sim = new BattleSimulation(st, 60);
            Check(sim.EnemyAI is AIRouter && sim.GetUnit("s").AIProfile == "sniper" && ((AIRouter)sim.EnemyAI).For(sim.GetUnit("s")) is SniperAI, "the default enemy AI routes by AIProfile (sniper -> SniperAI)");
        }

        // --- Sniper: marks first, and only ever snipes a marked target.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Sniper, "s", Team.Enemy, 0, 0), Dummy("p", Team.Player, 1, 13, 1000f), Dummy("q", Team.Player, -2, 16, 1000f) });
            var sim = new BattleSimulation(st, 61);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 60);
            var shots = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "s").ToList();
            var first = shots.Select(x => ((ActionStartedInfo)x.Payload).ActionId).FirstOrDefault(id => id.StartsWith("sniper_"));
            var snipes = shots.Where(x => ((ActionStartedInfo)x.Payload).ActionId == "sniper_snipe").ToList();
            Check(first == "sniper_marking_shot", "Sniper: opens with Marking Shot (" + first + ")");
            Check(snipes.Count >= 2 && snipes.All(x => MarkedAt(sim, x.TargetId, x.SimTime)), "Sniper: snipes " + snipes.Count + " times, every one at a marked target");
        }

        // --- Sniper keeps its distance from a brawler walking at it.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Sniper, "s", Team.Enemy, 0, 0), U(brawler, "b", Team.Player, 0, 7) });
            var sim = new BattleSimulation(st, 62);
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 2)) : UnitCommand.Wait(u.Id, 0.5f), 12);
            // Kept off: by stepping back, or (better) by its shots holding the brawler away; and it keeps shooting meanwhile.
            int shots = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "s" && ((ActionStartedInfo)x.Payload).ActionId.StartsWith("sniper_"));
            bool struckS = Ev(sim, EventType.Damage).Any(x => x.TargetId == "s" && x.ActorId == "b");
            Check(!struckS && shots >= 3 && Vector3.Distance(sim.GetUnit("s").Position, sim.GetUnit("b").Position) > 4f,
                "Sniper: keeps a brawler off (" + Vector3.Distance(sim.GetUnit("s").Position, sim.GetUnit("b").Position).ToString("0.0") + "m apart, never struck) while shooting (" + shots + " shots)");
        }

        // --- Assassin: goes for the ranged target past a nearer brawler, closing in with Polystep / Dash / Hidden Strike.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Assassin, "a", Team.Enemy, 0, 0), U(brawler, "b", Team.Player, 2, 6), U(gunner, "g", Team.Player, -6, 15) });
            var sim = new BattleSimulation(st, 63, enemyAI: null);
            foreach (var p in sim.State.Units) if (p.Team == Team.Player) p.AIProfile = "test_still";
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 20);
            var aimed = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "a" && x.TargetId != null && x.TargetId != "a").Select(x => x.TargetId).FirstOrDefault();
            var used = Starts(sim, "a").Select(i => i.ActionId).ToList();
            Check(aimed == "g", "Assassin: goes for the shooter first, not the nearer brawler (" + aimed + ")");
            Check(used.Contains("hidden_strike") && (used.Contains("polystep") || used.Contains("dash")), "Assassin: closes in (" + string.Join(",", used.Distinct()) + ")");
            var hide = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "a" && (string)x.Payload == StatusIds.Hidden);
            var hs = Ev(sim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == "a" && ((ActionStartedInfo)x.Payload).ActionId == "hidden_strike");
            var unhide = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "a" && (string)x.Payload == StatusIds.Hidden && x.SimTime >= hs.SimTime);
            Check(hide.Type == EventType.StatusApplied && Math.Abs(hide.SimTime - hs.SimTime) < 1e-3f && unhide.Type == EventType.StatusExpired && unhide.SimTime - hs.SimTime > 0.8f && unhide.SimTime - hs.SimTime < 1f,
                "Assassin: hidden for Hidden Strike's windup only");
        }

        // --- Assassin at high strain with a brawler on it: Polysteps away.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Assassin, "a", Team.Enemy, 0, 0), U(brawler, "b", Team.Player, 0, 1.6f) });
            var sim = new BattleSimulation(st, 64);
            sim.GetUnit("a").Strain = 85f; sim.GetUnit("b").AIProfile = "test_still";
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 4);
            var blink = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "a" && ((DashInfo)x.Payload).Blink);
            Check(blink.Type == EventType.Dash && Vector3.Distance(((DashInfo)blink.Payload).To, sim.GetUnit("b").Position) > 6f, "Assassin: at high strain it Polysteps away from the brawler");
        }

        // --- Skirmisher: chains Flowing Death, each windup 0.1s shorter down to 0.1s, counting stacks.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Skirmisher, "k", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 1.5f, 2000f) });
            var sim = new BattleSimulation(st, 65);
            sim.GetUnit("k").StrainRecoveryPerSecond = 40f;   // keep it from resting, so the chain runs long
            Run(sim, u => UnitCommand.Wait(u.Id, 5f), 20);
            var windups = Starts(sim, "k").Where(i => i.ActionId == "flowing_death").Select(i => i.Windup).Take(6).ToList();
            var want = new[] { 0.5f, 0.4f, 0.3f, 0.2f, 0.1f, 0.1f };
            Check(windups.Count == 6 && windups.Zip(want, (a, b) => Math.Abs(a - b) < 0.01f).All(x => x), "Skirmisher: Flowing Death windups " + string.Join(", ", windups.Select(w => w.ToString("0.0"))));
            int top = Ev(sim, EventType.StatusStacks).Where(x => x.ActorId == "k").Select(x => ((StatusStacksInfo)x.Payload).Stacks).DefaultIfEmpty(0).Max();
            Check(top >= 6, "Skirmisher: the flow stacks are reported (up to x" + top + ")");
        }

        // --- Skirmisher: an attack winding up on it is met with Mental Currents.
        {
            var slow = Fake.Make<ActionDefinition>();
            slow.Id = "slow_blow"; slow.Range = 30f; slow.Windup = 1.2f; slow.Recovery = 3f; slow.Damage = 5f; slow.BaseAccuracy = 1f;
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Skirmisher, "k", Team.Enemy, 0, 0), U(gunner, "p", Team.Player, 0, 1.6f) });
            var sim = new BattleSimulation(st, 66);
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, slow, "k") : UnitCommand.Wait(u.Id, 5f), 6);
            var blow = Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "p");
            var mc = Ev(sim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == "k" && ((ActionStartedInfo)x.Payload).ActionId == "mental_currents");
            Check(mc.Type == EventType.ActionStarted && mc.SimTime < blow.SimTime + 1.2f, "Skirmisher: uses Mental Currents before the blow lands");
        }

        // --- Healer: charges Deluge of Creation to full on a hurt ally, healing 10 x 3.
        {
            var ally = U(brawler, "al", Team.Enemy, 3, 0); ally.Health = 50f; ally.AIProfile = "test_still";
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Healer, "h", Team.Enemy, 0, 0), ally, Dummy("p", Team.Player, 0, 30) });
            var sim = new BattleSimulation(st, 67);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 10);
            var charge = Ev(sim, EventType.ChargeStarted).FirstOrDefault(x => x.ActorId == "h");
            var heal = Ev(sim, EventType.Heal).FirstOrDefault(x => x.ActorId == "h");
            Check(charge.Type == EventType.ChargeStarted && heal.Type == EventType.Heal && heal.TargetId == "al" && Math.Abs((float)heal.Payload - 30f) < 0.5f && heal.SimTime - charge.SimTime >= 2.99f,
                "Healer: full 3s charge, heals the hurt ally for 30 (" + (heal.Type == EventType.Heal ? ((float)heal.Payload).ToString("0") + " after " + (heal.SimTime - charge.SimTime).ToString("0.0") + "s" : "no heal") + ")");
        }

        // --- Healer: in danger mid-charge it lets the heal go early; a brawler next to it gets Repelled.
        {
            var ally = U(brawler, "al", Team.Enemy, 3, 0); ally.Health = 50f; ally.AIProfile = "test_still";
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Healer, "h", Team.Enemy, 0, 0), ally, U(brawler, "b", Team.Player, 0, 12) });
            var sim = new BattleSimulation(st, 68);
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 1.5f)) : UnitCommand.Wait(u.Id, 0.5f), 12);
            var charge = Ev(sim, EventType.ChargeStarted).FirstOrDefault(x => x.ActorId == "h");
            var heal = Ev(sim, EventType.Heal).FirstOrDefault(x => x.ActorId == "h");
            var repel = Ev(sim, EventType.Damage).FirstOrDefault(x => x.ActorId == "h" && ((DamageInfo)x.Payload).ActionId == "repel");
            var push = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "b" && x.SimTime >= repel.SimTime - 1e-4f);
            Check(charge.Type == EventType.ChargeStarted && heal.Type == EventType.Heal && heal.SimTime - charge.SimTime < 2.9f, "Healer: releases early when a brawler closes in (" + (heal.SimTime - charge.SimTime).ToString("0.0") + "s)");
            Check(repel.Type == EventType.Damage && push.Type == EventType.Dash && Vector3.Distance(((DashInfo)push.Payload).From, ((DashInfo)push.Payload).To) > 6f, "Healer: Repels the brawler ~8m away");
        }
    }

    /// <summary>A walled field (the scene's 40 x 50m ground): paths and dashes stop at its edge, as the navmesh does.</summary>
    class BoxedPaths : IPathService
    {
        const float HalfX = 20f, HalfZ = 25f;
        static Vector3 In(Vector3 p) { return new Vector3(Mathf.Clamp(p.x, -HalfX, HalfX), p.y, Mathf.Clamp(p.z, -HalfZ, HalfZ)); }
        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> path) { path.Clear(); path.Add(In(from)); path.Add(In(to)); return true; }
        public Vector3 ClampDash(Vector3 from, Vector3 desired) { return In(desired); }
    }

    /// <summary>The squad (played by the default AI) against the new enemy types.</summary>
    static void EnemyBattles(int count)
    {
        Console.WriteLine("\nBattles vs the enemy types (" + count + ")");
        var used = new Dictionary<string, int>();
        int exceptions = 0, unfinished = 0, unmarkedSnipes = 0, topStacks = 0, fullHeals = 0;
        var outcomes = new Dictionary<BattleOutcome, int>();
        for (int seed = 0; seed < count; seed++)
        {
            try
            {
                var st = new BattleState();
                st.Units.Add(U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11));
                st.Units.Add(U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f));
                st.Units.Add(U(squad.Tank, "P_tk", Team.Player, 2, -8));
                st.Units.Add(U(squad.Melee, "P_mf", Team.Player, 6, -8.5f));
                st.Units.Add(U(enemies.Sniper, "E_sn", Team.Enemy, -5, 12));
                st.Units.Add(U(enemies.Healer, "E_he", Team.Enemy, 4, 12));
                st.Units.Add(U(enemies.Assassin, "E_as", Team.Enemy, -2, 8));
                st.Units.Add(U(enemies.Skirmisher, "E_sk", Team.Enemy, 2, 8));
                if (seed % 2 == 0) st.Terrain = ArenaTerrain();
                var sim = new BattleSimulation(st, 900 + seed, seed % 3 == 0 ? new BoxOcclusion() : null, new BoxedPaths());
                var players = new AIRouter();
                Run(sim, u => players.Decide(sim, u), 3000);
                if (sim.Outcome == BattleOutcome.InProgress && ++unfinished <= 4)
                {
                    Console.WriteLine("  unfinished seed " + seed + " t=" + sim.Now.ToString("0") + ":");
                    foreach (var u in sim.State.Units.Where(x => x.IsAlive))
                    {
                        var last = sim.Timeline.Events.Where(x => x.ActorId == u.Id && x.Type == EventType.ActionStarted).Skip(Math.Max(0, sim.Timeline.Events.Count(x => x.ActorId == u.Id && x.Type == EventType.ActionStarted) - 6)).Select(x => ((ActionStartedInfo)x.Payload).ActionId);
                        Console.WriteLine("    " + u.Id + " hp=" + u.Health.ToString("0") + " strain=" + u.Strain.ToString("0") + " " + u.Phase + " at " + u.Position + " hidden=" + u.IsHidden + " last: " + string.Join(",", last));
                    }
                }
                outcomes[sim.Outcome] = outcomes.TryGetValue(sim.Outcome, out var o) ? o + 1 : 1;
                // A windup a dodge cut short starts again after the dash (the same snipe): judge it by when it was first started.
                float snipeFrom = -1f; bool resumes = false;
                foreach (var e in sim.Timeline.Events)
                {
                    if (e.Type == EventType.ActionInterrupted && e.ActorId == "E_sn") resumes = ((InterruptInfo)e.Payload).Reason == "dodge";
                    if (e.Type == EventType.ActionStarted && e.ActorId.StartsWith("E_"))
                    {
                        var id = ((ActionStartedInfo)e.Payload).ActionId;
                        used[id] = used.TryGetValue(id, out var c) ? c + 1 : 1;
                        if (id == "sniper_snipe")
                        {
                            if (!resumes || snipeFrom < 0f) snipeFrom = e.SimTime;
                            if (!MarkedAt(sim, e.TargetId, snipeFrom)) unmarkedSnipes++;
                        }
                        if (e.ActorId == "E_sn") resumes = false;
                    }
                    if (e.Type == EventType.StatusStacks) topStacks = Math.Max(topStacks, ((StatusStacksInfo)e.Payload).Stacks);
                    if (e.Type == EventType.Heal && e.ActorId == "E_he" && (float)e.Payload > 29.5f) fullHeals++;
                }
            }
            catch (Exception ex) { exceptions++; if (exceptions <= 3) Console.WriteLine("  seed " + seed + ": " + ex); }
        }
        Console.WriteLine("  outcomes: " + string.Join(", ", outcomes.Select(kv => kv.Key + "=" + kv.Value)));
        Console.WriteLine("  enemy actions: " + string.Join(", ", used.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value)));
        Check(exceptions == 0, "no exceptions");
        Check(unfinished == 0, "every battle finished (" + unfinished + " unfinished)");
        string[] all = { "sniper_snipe", "sniper_marking_shot", "sniper_rifle_shot", "assassin_strike", "polystep", "hidden_strike", "skirmisher_strike", "flowing_death", "mental_currents", "repel", "deluge_of_creation" };
        var never = all.Where(a => !used.ContainsKey(a)).ToList();
        Check(never.Count == 0, "every enemy ability got used" + (never.Count > 0 ? " (never: " + string.Join(", ", never) + ")" : ""));
        Check(unmarkedSnipes == 0, "the Sniper never sniped an unmarked target (" + unmarkedSnipes + ")");
        Check(topStacks >= 4, "the Skirmisher chained Flowing Death (up to x" + topStacks + ")");
        Check(fullHeals > 0, "the Healer landed full-charge heals (" + fullHeals + ")");
    }
}
