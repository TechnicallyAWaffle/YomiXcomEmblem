using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>Executions (ExecutionSystem): the last enemy's mark, what sets one off, the roles, every class's abilities, and the end.</summary>
static partial class Program
{
    static ActionDefinition Exec(string id, string behavior, float delay, params (string, float)[] numbers)
    {
        var a = Fake.Make<ActionDefinition>();
        a.Id = id; a.DisplayName = id; a.BehaviorId = behavior; a.ProjectileRadius = 0.2f;
        a.Params = new List<BehaviorParam>();
        if (delay > 0f) a.Params.Add(new BehaviorParam("delay", delay));   // finishers have none
        foreach (var n in numbers) a.Params.Add(new BehaviorParam(n.Item1, n.Item2));
        return a;
    }

    static TestKits.Squad ExecutionSquad()
    {
        var s = TestKits.Create(null, rifle);
        var fractal = Fake.Make<UnitDefinition>(); fractal.Id = "fractal"; fractal.DisplayName = "Fractal"; fractal.Makina = true; fractal.MaxHealth = 50f; fractal.Actions = new List<ActionDefinition>();
        var monolith = Fake.Make<UnitDefinition>(); monolith.Id = "monolith"; monolith.DisplayName = "Monolith"; monolith.Makina = true; monolith.MaxHealth = 50f; monolith.Actions = new List<ActionDefinition>();
        void Set(UnitDefinition d, ActionDefinition a, ActionDefinition b, ActionDefinition c) { d.ExecutionStarter = a; d.ExecutionFollowup = b; d.ExecutionFinisher = c; }
        Set(s.Melee, Exec("x_uppercut", "exec_uppercut", 0.2f), Exec("x_flurry", "exec_flurry", 0.2f, ("count", 10f), ("seconds", 1f), ("behind", 1f)), Exec("x_wall", "exec_wall_strike", 0f));
        Set(s.Sharpshooter, Exec("x_shot", "exec_power_shot", 0.2f), Exec("x_skirmish", "exec_skirmish", 0.2f), Exec("x_sky", "exec_sky_shot", 0f));
        var barrage = Exec("x_barrage", "exec_barrage", 0.2f); barrage.ProjectileHoming = ProjectileHoming.Target;
        Set(s.Paradigm, Exec("x_lift", "exec_lift", 0.2f), barrage, Exec("x_cataclysm", "exec_cataclysm", 0f));
        var ascent = Exec("x_ascent", "exec_ascent", 0f); ascent.AirRiseSeconds = 0.4f; ascent.AirHoldSeconds = 0.2f; ascent.AirSlamSeconds = 0.2f; ascent.DisplaceDistance = 6f;
        Set(s.Tank, Exec("x_leap", "exec_leap_slam", 0.2f), Exec("x_toss", "exec_toss", 0.2f), ascent);
        Set(s.Duelist, Exec("x_triple", "exec_slashes", 0.2f, ("teleports", 1f)), Exec("x_dashes", "exec_dash_flurry", 0.2f), Exec("x_pass", "exec_pass", 0f));
        var fold = Exec("x_fractal", "exec_fractal", 0.2f); fold.SummonUnit = fractal;
        var crush = Exec("x_monolith", "exec_monolith", 0f); crush.SummonUnit = monolith;
        Set(s.Strategist, fold, Exec("x_warp", "exec_warp_back", 0.2f), crush);
        var volley = Exec("x_volley", "exec_barrage", 0.2f, ("count", 5f), ("seconds", 0.75f)); volley.DivergedVersion = Exec("x_maul", "exec_maul", 0.2f);
        Set(s.Forsaken, Exec("x_slam", "exec_ground_slam", 0.2f), volley, Exec("x_rend", "exec_rend", 0f));
        return s;
    }

    static BattleSimulation ExecBattle(int seed, Unit foe, Action<BattleState> setup, params Unit[] squadUnits)
    {
        var st = new BattleState(); st.Units.AddRange(squadUnits); st.Units.Add(foe);
        if (setup != null) setup(st);
        return new BattleSimulation(st, seed, enemyAI: new ScriptAI { F = u => UnitCommand.Idle(u.Id, 0.1f) });
    }

    /// <summary>'by' hits 'target' for 'damage' (all the dice in its favour), then everyone idles until the battle is over.</summary>
    static BattleSimulation Blow(BattleSimulation sim, string by, string target, float damage, float until = 25f, Action each = null)
    {
        var hit = TestStrike(); hit.Damage = damage;
        sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit(by), Definition = hit, TargetId = target, IgnoreRange = true, IgnoreCover = true, Unerring = true }, 0.2f);
        RunTo(sim, until, u => UnitCommand.Idle(u.Id, 0.1f), each ?? (() => { }));
        return sim;
    }

    static List<(string who, ExecutionTurnInfo turn, float at)> Turns(BattleSimulation sim) { return Ev(sim, EventType.ExecutionTurn).Select(e => (e.ActorId, (ExecutionTurnInfo)e.Payload, e.SimTime)).ToList(); }
    static float MarkOf(BattleSimulation sim) { var m = Ev(sim, EventType.ExecutionMark).ToList(); return m.Count > 0 ? (float)m.Last().Payload : 0f; }

    static float BattleSimulation_Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

    static void RoundCCTests()
    {
        Console.WriteLine("\nRound CC: executions");
        var s = ExecutionSquad();
        var classes = new[] { s.Melee, s.Sharpshooter, s.Paradigm, s.Tank, s.Duelist, s.Strategist, s.Forsaken };
        Func<int, UnitDefinition[], Unit[]> team = (n, defs) => Enumerable.Range(0, n).Select(i => U(defs[i], "p" + i, Team.Player, -6 + 4 * i, 0)).ToArray();
        var four = new[] { s.Melee, s.Tank, s.Paradigm, s.Duelist };

        // --- The mark: 25% for each living unit; none with two enemies left, or a boss; none for a class without its abilities.
        for (int n = 1; n <= 4; n++)
        {
            var sim = ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), null, team(n, four));
            RunTo(sim, 0.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(Mathf.Abs(MarkOf(sim) - 0.25f * n) < 1e-4f && sim.Executions.Threshold == 0.25f * n && !sim.Executions.Running, "Mark: " + n + " alive, executed at " + MarkOf(sim) * 100f + "%, nothing until it is hit");
        }
        {
            var sim = ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), st => st.Units.Add(Dummy("e2", Team.Enemy, 5, 10, 1000f)), team(4, four));
            Blow(sim, "p0", "e", 500f, 1f);
            Check(MarkOf(sim) == 0f && !Ev(sim, EventType.ExecutionStarted).Any(), "Mark: none with two enemies left, and no execution");
            Blow(sim, "p0", "e2", 5000f, 3f);
            Check(Ev(sim, EventType.ExecutionMark).Any(x => x.TargetId == "e") && !sim.Executions.Running && sim.GetUnit("e").IsAlive, "Mark: it comes once the other falls, already below the threshold; it waits for a blow");
            Blow(sim, "p0", "e", 1f, 40f);
            Check(sim.Outcome == BattleOutcome.PlayerVictory && Ev(sim, EventType.ExecutionStarted).Count() == 1, "Execution: the first blow after that sets it off");
        }
        {
            var boss = Dummy("e", Team.Enemy, 0, 10, 1000f); boss.IsBoss = true;
            var sim = Blow(ExecBattle(5, boss, null, team(4, four)), "p0", "e", 5000f, 3f);
            Check(MarkOf(sim) == 0f && !Ev(sim, EventType.ExecutionStarted).Any() && sim.Outcome == BattleOutcome.PlayerVictory, "Boss: never marked, dies of the blow");
            var plain = Blow(ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), null, Dummy("p0", Team.Player, 0, 0)), "p0", "e", 5000f, 3f);
            Check(!Ev(plain, EventType.ExecutionStarted).Any() && plain.Outcome == BattleOutcome.PlayerVictory, "A squad with no execution abilities just kills it");
        }

        // --- What sets it off: at or under the threshold only; from the squad only; on the way it stays standing.
        {
            var sim = ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), null, team(2, four));
            Blow(sim, "p0", "e", 400f, 1.5f);
            Check(!Ev(sim, EventType.ExecutionStarted).Any(), "Two alive: 60% left is over the threshold of 50%");
            Blow(sim, "p1", "e", 200f);
            Check(Turns(sim).Count == 2 && Turns(sim)[0].who == "p1" && Turns(sim)[0].turn.Role == ExecutionRole.Starter && Turns(sim)[1].turn.Role == ExecutionRole.Finisher && sim.Outcome == BattleOutcome.PlayerVictory, "Two alive: whoever takes it under starts, the other finishes");
        }
        {
            var maker = team(4, new[] { s.Strategist, s.Melee, s.Tank, s.Paradigm });
            var makina = Dummy("m", Team.Player, 3, 3); makina.IsMakina = true;
            var sim = ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), st => st.Units.Add(makina), maker);
            sim.GetUnit("m").AddState(new SummonedState { SummonerId = "p0" });
            RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool share = MarkOf(sim) == 1f;
            Blow(sim, "m", "e", 9999f);
            Check(share && Turns(sim)[0].who == "p0" && Turns(sim)[0].turn.Role == ExecutionRole.Starter, "A Makina's blow counts as its Strategist's (and it doesn't count as a unit alive)");
        }

        // --- Four alive, the whole thing: roles, order, the enemy helpless and alive to the end, the squad beyond harm, nothing shown.
        {
            var orders = new HashSet<string>(); bool ok = true, safe = true, still = true;
            for (int seed = 1; seed <= 12; seed++)
            {
                var foe = Dummy("e", Team.Enemy, 0, 10, 1000f); foe.BaseDodge = 0.5f; foe.Block = 0.5f;
                var sim = ExecBattle(seed, foe, null, team(4, four));
                sim.ApplyStatus(sim.GetUnit("e"), new StatusEffect { Id = "ward", SourceId = "e", ExpiresAt = 99f, Flags = StatusFlags.Unkillable }, sim.GetUnit("e"));
                sim.GetUnit("p2").Health = 1f;
                bool hurt = false;
                Blow(sim, "p0", "e", 50f, 30f, () =>
                {
                    var e = sim.GetUnit("e");
                    if (!sim.Executions.Running || !e.IsAlive) return;
                    if (e.Phase != UnitPhase.Stunned || e.EffectiveDodge() != 0f || e.EffectiveBlock() != 0f || e.Statuses.Count > 0) still = false;
                    foreach (var id in new[] { "p0", "p1", "p2", "p3" }) { var p = sim.GetUnit(id); if (!p.IsUnstoppable || p.HasFlag(StatusFlags.Unstoppable) || p.HasFlag(StatusFlags.Unkillable)) safe = false; }
                    if (!hurt) { hurt = true; sim.GetUnit("p2").Health = 0f; }
                });
                var turns = Turns(sim);
                orders.Add(string.Join(" ", turns.Select(t => t.who)));
                float start = Ev(sim, EventType.ExecutionStarted).First().SimTime;
                ok &= turns.Count == 4 && turns[0].who == "p0" && turns.Select(t => t.who).Distinct().Count() == 4
                      && turns.Select(t => t.turn.Role).SequenceEqual(new[] { ExecutionRole.Starter, ExecutionRole.Followup, ExecutionRole.Followup, ExecutionRole.Finisher })
                      && Ev(sim, EventType.Death).Single().TargetId == "e" && Ev(sim, EventType.Death).Single().ActorId == turns[3].who && sim.Outcome == BattleOutcome.PlayerVictory
                      && Ev(sim, EventType.Damage).Where(x => x.SimTime > start).All(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId.StartsWith("x_")) && !Ev(sim, EventType.StatusApplied).Any(x => x.SimTime >= start);
                safe &= Enumerable.Range(0, 4).All(i => sim.GetUnit("p" + i).IsAlive);
            }
            Check(ok, "Four alive: starter, two followups, finisher; it dies once, by the finisher; nobody else is hurt, no statuses");
            Check(orders.Count >= 4, "Followups and finisher are random (" + orders.Count + " orders over 12 seeds)");
            Check(still, "The enemy: stunned throughout, no Dodge, no Block, no statuses");
            Check(safe, "The squad: Unkillable and Unstoppable with no status to show it");
        }

        // --- Every class in every role (against an enemy on the ground, and one the starter leaves in the air), with its spec'd timing.
        {
            var bad = new List<string>(); var late = new List<string>(); var idle = new List<string>(); var away = new List<string>(); int trios = 0; var uneven = new List<string>(); var hitCounts = new SortedDictionary<string, string>(); var log = new List<string>();
            foreach (var a in classes) foreach (var b in classes) foreach (var c in classes)
            {
                if (a == b || b == c || a == c) continue;
                for (int seed = 1; seed <= 8; seed++)
                {
                    var sim = ExecBattle(seed, Dummy("e", Team.Enemy, 0, 10, 1000f), null, team(3, new[] { a, b, c }));
                    float up = 0f;
                    Blow(sim, "p0", "e", 500f, 40f, () => { foreach (var u in sim.State.Units) if (float.IsNaN(u.Position.x + u.Position.y) || u.Position.y < -0.01f) up = -1f; });
                    var turns = Turns(sim);
                    float began = Ev(sim, EventType.ExecutionStarted).First().SimTime;
                    var rushes = Ev(sim, EventType.TranscendedFlight).ToList();
                    trios++;
                    string who = string.Join(">", turns.Select(t => t.turn.ActionId));
                    foreach (var g in rushes.GroupBy(r => r.ActorId)) if (g.Count() > 1) late.Add(who + " " + g.Key);
                    foreach (var r in Ev(sim, EventType.ExecutionReady)) { float early = turns.First(t => t.who == r.ActorId).at - r.SimTime; if (early > 0.0701f) idle.Add(who + " " + r.ActorId + " " + early.ToString("0.00") + "s early"); }
                    // The hits: each part its share of what the enemy had as it started, evenly over them; all of it, together.
                    float had = 1000f - ((DamageInfo)Ev(sim, EventType.Damage).First(x => !((DamageInfo)x.Payload).ActionId.StartsWith("x_")).Payload).Amount, sum = 0f;
                    for (int i = 0; i < turns.Count; i++)
                    {
                        var hits = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId.StartsWith("x_") && x.ActorId == turns[i].who).Select(x => ((DamageInfo)x.Payload).Amount).ToList();
                        float share = turns[i].turn.Role == ExecutionRole.Followup ? 0.5f : 0.25f;
                        if (hits.Count == 0 || Mathf.Abs(hits.Sum() - share * had) > 0.05f || hits.Max() - hits.Min() > 0.01f) uneven.Add(who + " " + turns[i].turn.ActionId + ": " + hits.Count + " hits, " + hits.Sum().ToString("0.0") + " of " + had);
                        hitCounts[turns[i].turn.ActionId] = hitCounts.TryGetValue(turns[i].turn.ActionId, out var n) ? (n.Split('/').Contains(hits.Count.ToString()) ? n : n + "/" + hits.Count) : hits.Count.ToString();
                        sum += hits.Sum();
                    }
                    if (Mathf.Abs(sum - had) > 0.1f) uneven.Add(who + " total " + sum + " of " + had);
                    foreach (var r in rushes) if (!Ev(sim, EventType.ExecutionReady).Any(x => x.ActorId == r.ActorId && x.SimTime <= turns.First(t => t.who == r.ActorId).at + 0.001f)) away.Add(string.Join(">", turns.Select(t => t.turn.ActionId)) + " " + r.ActorId);
                    string name = string.Join(">", turns.Select(t => t.turn.ActionId));
                    float total = turns.Count > 0 ? Ev(sim, EventType.ExecutionEnded).Select(e => e.SimTime).FirstOrDefault() - turns[0].at : 0f;
                    bool landed = sim.State.Units.Where(u => u.IsAlive).All(u => u.Position.y < 0.05f && u.GetState<StagedState>() == null && u.Phase == UnitPhase.Ready);
                    if (up < 0f || turns.Count != 3 || sim.Outcome != BattleOutcome.PlayerVictory || total > 12f || total < 1f || !landed) bad.Add(name + " (" + turns.Count + " turns, " + total.ToString("0.0") + "s, landed " + landed + ")");
                    if (turns.Count == 3) for (int i = 0; i < 3; i++) log.Add(turns[i].turn.ActionId + "|" + ((i < 2 ? turns[i + 1].at : Ev(sim, EventType.Death).First().SimTime) - turns[i].at).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            Check(bad.Count == 0, "Every trio of classes: plays to the end, everyone back on the ground" + (bad.Count > 0 ? ": " + bad.Count + ", " + string.Join("; ", bad.Take(5)) : ""));
            Check(idle.Count == 0, "Everyone arrives right on their turn, not before (" + trios + " executions)" + (idle.Count > 0 ? ": not " + idle.Count + ", " + string.Join("; ", idle.Distinct().Take(8)) : ""));
            Check(late.Count == 0, "The enemy is where it was expected every time: nobody sets off again" + (late.Count > 0 ? ": " + late.Count + ", " + string.Join("; ", late.Take(8)) : ""));
            Console.WriteLine("    hits: " + string.Join(", ", hitCounts.Select(h => h.Key + " " + h.Value)));
            Check(uneven.Count == 0, "The hits take 25%, 50% and 25% of the enemy's health, evenly" + (uneven.Count > 0 ? ": not " + uneven.Count + ", " + string.Join("; ", uneven.Take(8)) : ""));
            Check(away.Count == 0, "Everyone is in place by their turn" + (away.Count > 0 ? ": not " + away.Count + ", " + string.Join("; ", away.Take(8)) : ""));
            foreach (var g in log.Select(l => l.Split('|')).GroupBy(l => l[0]).OrderBy(g => g.Key))
            {
                var t = g.Select(l => float.Parse(l[1], System.Globalization.CultureInfo.InvariantCulture)).ToList();
                Console.WriteLine("    " + g.Key + ": " + t.Min().ToString("0.00") + " - " + t.Max().ToString("0.00") + "s to the next");
            }
            Check(log.Select(l => l.Split('|')[0]).Distinct().Count() == 21, "All 21 abilities played (" + log.Select(l => l.Split('|')[0]).Distinct().Count() + ")");
            Func<string, float, bool> took = (id, sec) => log.Where(l => l.StartsWith(id + "|")).All(l => Mathf.Abs(float.Parse(l.Split('|')[1], System.Globalization.CultureInfo.InvariantCulture) - sec) < 0.051f);
            Check(took("x_uppercut", 0.7f) && took("x_shot", 0.7f) && took("x_lift", 0.533f) && took("x_leap", 0.7f) && took("x_triple", 0.7f), "Starters take their time, half as fast again, and their delay after it (0.75/1.5+0.2, the Caster 0.5/1.5+0.2)");
        }

        // --- The shares with two followups, one unit's partner missing, and one alone; a blow that would kill leaves a quarter for it.
        for (int n = 1; n <= 4; n++)
        {
            var sim = Blow(ExecBattle(3, Dummy("e", Team.Enemy, 0, 10, 1000f), null, team(n, four)), "p0", "e", 5000f);
            var by = Turns(sim).Select(t => Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId.StartsWith("x_") && x.ActorId == t.who).Sum(x => ((DamageInfo)x.Payload).Amount) / 250f).ToList();
            var want = n == 1 ? new[] { 1f } : n == 2 ? new[] { 0.25f, 0.75f } : n == 3 ? new[] { 0.25f, 0.5f, 0.25f } : new[] { 0.25f, 0.25f, 0.25f, 0.25f };
            Check(by.Count == n && by.Zip(want, (x, y) => Mathf.Abs(x - y) < 0.001f).All(x => x), "Shares, " + n + " alive, after a killing blow left a quarter: " + string.Join(" ", by.Select(x => x.ToString("0.00"))));
        }

        // --- A Composed Forsaken: NEUROSIS first, then the Diverged ability; as a followup it stays Composed, or fights Diverged if it is.
        {
            var sim = Blow(ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), null, U(s.Forsaken, "p0", Team.Player, 0, 0)), "p0", "e", 800f);
            Check(Turns(sim).Count == 1 && Turns(sim)[0].turn.Role == ExecutionRole.Finisher && Ev(sim, EventType.FormChanged).Count() == 1 && sim.Outcome == BattleOutcome.PlayerVictory, "One alive: only the finisher; a Composed Forsaken diverges for it");
        }

        foreach (bool air in new[] { false, true })
        {
            // Diverged already, following up: it mauls, or swarms an enemy the starter left in the air.
            int seen = 0; bool right = true;
            for (int seed = 1; seed <= 8; seed++)
            {
                var sim = ExecBattle(seed, Dummy("e", Team.Enemy, 0, 10, 1000f), null, team(3, new[] { air ? s.Melee : s.Sharpshooter, s.Forsaken, s.Duelist }));
                ForsakenRules.SetForm(sim, sim.GetUnit("p1"), true);
                sim.ApplyStatus(sim.GetUnit("p1"), new StatusEffect { Id = StatusIds.Diverged, SourceId = "p1", ExpiresAt = 99f }, sim.GetUnit("p1"));
                sim.GetUnit("p1").Strain = 50f;
                Blow(sim, "p0", "e", 500f);
                if (Turns(sim)[1].who != "p1") continue;
                seen++;
                right &= Turns(sim)[1].turn.ActionId == "x_maul" && Ev(sim, EventType.ProjectileLaunched).Any() == air && !Ev(sim, EventType.FormChanged).Any(x => x.SimTime > 0.1f);
            }
            Check(seen > 0 && right, "A Diverged Forsaken following up " + (air ? "swarms an enemy in the air" : "mauls one on the ground"));
        }

        // --- A prediction doesn't play one, nor lose the mark.
        {
            var strike = TestStrike(0.2f, 30f); strike.Damage = 100f;
            var foe = Dummy("e", Team.Enemy, 0, 10, 1000f);
            var sim = ExecBattle(5, foe, null, team(4, four));
            RunTo(sim, 0.3f, u => UnitCommand.Idle(u.Id, 0.1f));
            var fork = sim.Fork(); fork.NoExecutions = true;
            float before = Ev(fork, EventType.ExecutionMark).Count();
            fork.ScheduleStrike(new AttackEffect { Source = fork.GetUnit("p0"), Definition = strike, TargetId = "e", IgnoreRange = true, IgnoreCover = true, Unerring = true }, 0.1f);
            RunTo(fork, 1.3f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(before == 1 && Ev(fork, EventType.ExecutionMark).Count() == 1 && !Ev(fork, EventType.ExecutionStarted).Any() && fork.GetUnit("e").Health < 1000f, "A prediction: the blow, no execution, the mark stays");
        }

        // --- The world stands still: a blast and a projectile on the way are gone; Temperance's clock and cooldowns wait.
        {
            var sim = ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), null, team(4, four));
            sim.Temperance.Start(3f);
            Blow(sim, "p0", "e", 50f, 30f);
            Check(!Ev(sim, EventType.TemperanceArrived).Any() && sim.Outcome == BattleOutcome.PlayerVictory, "Temperance doesn't arrive in the middle of one");
        }

        // --- The Fighter's finisher finds a wall, and knocks the enemy up against it; with none, 30m.
        {
            var sim = Blow(ExecBattle(5, Dummy("e", Team.Enemy, 0, 10, 1000f), st => st.Occluders.Add(new Occluder { Id = "rock", Position = new Vector3(8f, 0f, 10f), Radius = 1.5f, Height = 4f }), U(s.Melee, "p0", Team.Player, 0, 0)), "p0", "e", 800f);
            var free = Blow(ExecBattle(5, Dummy("e", Team.Enemy, 0, 0, 1000f), null, U(s.Melee, "p0", Team.Player, 0, 4)), "p0", "e", 800f);
            Console.WriteLine("    wall: ends at " + sim.GetUnit("e").Position + ", none: " + free.GetUnit("e").Position);
            Check(BattleSimulation_Flat(sim.GetUnit("e").Position, new Vector3(6.2f, 0f, 10f)) < 1.2f, "Wall strike: up against the rock 8m away");
            Check(free.GetUnit("e").Position.magnitude > 29f, "Wall strike: 30m with no wall");
        }

        // --- The same battle twice, and a fork from its journal: the same execution to the tick.
        {
            Func<BattleSimulation> make = () => Blow(ExecBattle(9, Dummy("e", Team.Enemy, 0, 10, 1000f), null, team(4, four)), "p0", "e", 50f, 30f);
            Func<BattleSimulation, string> print = x => string.Join("\n", x.Timeline.Events.Select(e => e.SimTime.ToString("0.000") + e.Type + e.ActorId + e.TargetId));
            Check(print(make()) == print(make()), "Deterministic");
        }
    }
}
