using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    class LastStandProbe : BasicEnemyAI
    {
        public bool Stand(BattleSimulation sim, Unit u) { return StandsGround(sim, u); }
        public UnitCommand RestFor(BattleSimulation sim, Unit u) { return Rest(sim, u); }
    }

    /// <summary>Stuns 'target' for 5s once, then waits (to set up combos).</summary>
    class Stunner : IUnitAI
    {
        public static ActionDefinition Zap;
        bool done;
        public UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (done) return UnitCommand.Wait(unit.Id, 5f);
            done = true;
            return UnitCommand.UseAction(unit.Id, Zap, "p");
        }
    }

    static void RoundGTests()
    {
        Console.WriteLine("\nRound G: move speed, Certainty in Wrath, Caster, Brutebeast, last stands");
        var zap = Fake.Make<ActionDefinition>();
        zap.Id = "zap5"; zap.Range = 50f; zap.Windup = 0.1f; zap.Recovery = 0.1f; zap.Damage = 1f; zap.BaseAccuracy = 5f; zap.StunDuration = 5f;
        Stunner.Zap = zap;

        // --- Action speed statuses scale movement too.
        {
            var u = U(squad.Melee, "f", Team.Player, 0, 0);
            float base_ = u.EffectiveMoveSpeed();
            u.Statuses.Add(new StatusEffect { Id = StatusIds.Quickened, ExpiresAt = 99f , Modifiers = new List<Modifier> { Modifier.Mult(StatId.ActionSpeed, 1.5f) } });
            float quick = u.EffectiveMoveSpeed();
            u.Statuses.Add(new StatusEffect { Id = StatusIds.MentalCurrents, ExpiresAt = 99f , Modifiers = new List<Modifier> { Modifier.Mult(StatId.MoveSpeed, 1.4f) } });
            Check(Math.Abs(quick / base_ - 1.5f) < 1e-3f && Math.Abs(u.EffectiveMoveSpeed() / base_ - 2.1f) < 1e-3f, "Quickened (x1.5 action speed) moves x1.5 too, stacking with move speed (" + (quick / base_).ToString("0.00") + ")");
        }

        // --- Certainty (Final Cut) in Wrath: usable, and a kill extends Wrath by 3s.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 12f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "wrath"), u.Id) : n == 2 ? UnitCommand.UseAction(u.Id, A(u, "final_cut"), "e") : UnitCommand.Wait(u.Id, 0.5f), 5);
                return s;
            }, s => !s.GetUnit("e").IsAlive);
            var fu = sim.GetUnit("f");
            var wrathOn = Ev(sim, EventType.StatusApplied).First(x => x.TargetId == "f" && (string)x.Payload == StatusIds.Wrath);
            var wrath = fu.GetStatus(StatusIds.Wrath);
            bool cut = Starts(sim, "f").Any(i => i.ActionId == "final_cut");
            Check(cut && !sim.GetUnit("e").IsAlive && wrath != null && Math.Abs(wrath.ExpiresAt - wrathOn.SimTime - 9f) < 0.05f,
                "Certainty: used during Wrath, the kill extends Wrath to 9s (" + (wrath != null ? (wrath.ExpiresAt - wrathOn.SimTime).ToString("0.0") : "none") + ")");
        }

        // --- Kinetic Blast: knocks the target back 3m.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Caster, "c", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "kinetic_blast"), "e") : UnitCommand.Wait(u.Id, 2f), 3);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => x.TargetId == "e"));
            var push = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "e" && ((DashInfo)x.Payload).Forced);
            float d = push.Type == EventType.Dash ? Vector3.Distance(((DashInfo)push.Payload).From, ((DashInfo)push.Payload).To) : 0f;
            Check(Math.Abs(d - 3f) < 0.2f && sim.GetUnit("e").Position.z > 12.5f, "Kinetic Blast: knocked straight back " + d.ToString("0.0") + "m");
        }

        // --- Distort Space: a 3m-wide heavy blast at a point, stunning everyone in it.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Caster, "c", Team.Player, 0, 0), Dummy("a", Team.Enemy, 0, 8), Dummy("b", Team.Enemy, 1.2f, 8), Dummy("far", Team.Enemy, 4f, 8) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "distort_space"), new Vector3(0, 0, 8)) : UnitCommand.Wait(u.Id, 2f), 3);
                return s;
            }, s => Ev(s, EventType.Damage).Count(x => x.ActorId == "c") == 2);
            var hits = Ev(sim, EventType.Damage).Where(x => x.ActorId == "c").Select(x => (DamageInfo)x.Payload).ToList();
            var hitIds = Ev(sim, EventType.Damage).Where(x => x.ActorId == "c").Select(x => x.TargetId).OrderBy(x => x).ToList();
            var stuns = Ev(sim, EventType.Stun).Where(x => x.ActorId == "c").ToList();
            Check(hitIds.SequenceEqual(new[] { "a", "b" }) && hits.All(h => h.Impact == ImpactType.Heavy && Math.Abs(h.Amount - 17f) < 0.5f) &&
                  stuns.Count == 2 && stuns.All(x => Math.Abs(((StunInfo)x.Payload).Duration - 0.6f) < 0.05f),
                "Distort Space: hits the two in the circle (" + string.Join(",", hitIds) + "), heavy, 17 damage, 0.6s stun");
        }

        // --- Ravage opens its follow-up (50% slower and harder), which is spent when used.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Brutebeast, "b", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 500f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "ravage"), "e") : n == 2 ? UnitCommand.UseAction(u.Id, A(u, "ravage_followup"), "e") : UnitCommand.Wait(u.Id, 3f), 4);
                return s;
            }, s => Ev(s, EventType.Damage).Count(x => x.ActorId == "b") == 2);
            string why;
            var fresh = new BattleSimulation(new BattleState { Units = { U(enemies.Brutebeast, "b", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f) } }, 1, enemyAI: new WaitAI());
            bool lockedAtFirst = !fresh.CanAfford(fresh.GetUnit("b"), A(fresh.GetUnit("b"), "ravage_followup"), out why);
            var starts = Starts(sim, "b").ToList();
            var dmg = Ev(sim, EventType.Damage).Where(x => x.ActorId == "b").Select(x => (DamageInfo)x.Payload).ToList();
            var follow = starts.FirstOrDefault(i => i.ActionId == "ravage_followup");
            Check(lockedAtFirst, "Ravage Follow-up: locked until Ravage (" + why + ")");
            Check(follow.ActionId != null && Math.Abs(follow.Windup - 1.35f) < 0.01f && Math.Abs(follow.Recovery - 1.05f) < 0.01f &&
                  dmg.Count == 2 && Math.Abs(dmg[1].Amount / dmg[0].Amount - 1.5f) < 0.02f && !sim.GetUnit("b").HasStatus(StatusIds.RavageReady),
                "Ravage Follow-up: after Ravage, 1.35s windup, 1.05s recovery, 1.5x damage, and spent");
        }

        // --- Charge: drags an enemy; slammed into a wall it takes 30 heavy damage and a 1.25s stun. In the open: no damage.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Brutebeast, "b", Team.Player, 0, 18), Dummy("e", Team.Enemy, 0, 21) });
            var sim = new BattleSimulation(st, 70, paths: new BoxedPaths(), enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "charge"), new Vector3(0, 0, 24)) : UnitCommand.Wait(u.Id, 3f), 3);
            var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.ActorId == "b");
            var stun = Ev(sim, EventType.Stun).FirstOrDefault(x => x.ActorId == "b" && x.TargetId == "e");
            var e = sim.GetUnit("e");
            Check(hit.Type == EventType.Damage && ((DamageInfo)hit.Payload).Impact == ImpactType.Heavy && Math.Abs(((DamageInfo)hit.Payload).Amount - 30f) < 0.5f &&
                  stun.Type == EventType.Stun && Math.Abs(((StunInfo)stun.Payload).Duration - 1.25f) < 0.05f && e.Position.z > 24.5f,
                "Charge: pinned on the wall at z=" + e.Position.z.ToString("0.0") + ", 30 heavy damage, 1.25s stun");

            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(enemies.Brutebeast, "b", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 3) });
            var open = new BattleSimulation(st2, 71, paths: new BoxedPaths(), enemyAI: new WaitAI());
            n = 0;
            Run(open, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "charge"), new Vector3(0, 0, 5)) : UnitCommand.Wait(u.Id, 3f), 3);
            var b = open.GetUnit("b"); var e2 = open.GetUnit("e");
            Check(!Ev(open, EventType.Damage).Any(x => x.ActorId == "b") && Math.Abs(b.Position.z - 9f) < 0.3f && e2.Position.z > b.Position.z + 0.8f && e2.Position.z < 10.5f,
                "Charge: in the open it runs 9m (to z=" + b.Position.z.ToString("0.0") + "), drags the enemy ahead (z=" + e2.Position.z.ToString("0.0") + "), no damage");
        }

        // --- Last stand: the chance grows with the enemies' weakness, a stand is for good, and it stops resting.
        {
            var probe = new LastStandProbe();
            int weakStands = 0, strongStands = 0;
            float weakChance = 0f, strongChance = 0f;
            for (int i = 0; i < 300; i++)
            {
                foreach (bool weak in new[] { true, false })
                {
                    var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Brutebeast, "brute" + i, Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 5) });
                    var sim = new BattleSimulation(st, 80, enemyAI: new WaitAI());
                    var p = sim.GetUnit("p");
                    if (weak) { p.Health = p.MaxHealth * 0.1f; p.Strain = p.MaxStrain; }
                    var u = sim.GetUnit("brute" + i);
                    if (weak) weakChance = probe.ChanceToStand(sim, u); else strongChance = probe.ChanceToStand(sim, u);
                    if (probe.Stand(sim, u)) { if (weak) weakStands++; else strongStands++; }
                }
            }
            Check(Math.Abs(strongChance - 0.04f) < 1e-3f && Math.Abs(weakChance - (0.04f + 0.3f * 0.94f)) < 1e-3f,
                "Last stand chance: " + strongChance.ToString("0.00") + " against a fresh enemy, " + weakChance.ToString("0.00") + " against a nearly dead, maxed-strain one");
            Check(strongStands < 30 && weakStands > 70 && weakStands < 130, "Last stand rolls: " + strongStands + "/300 vs fresh, " + weakStands + "/300 vs weak");

            var st3 = new BattleState(); st3.Units.AddRange(new[] { U(enemies.Brutebeast, "x", Team.Enemy, 0, 0), U(brawler, "p", Team.Player, 0, 3) });
            var s3 = new BattleSimulation(st3, 81, enemyAI: new WaitAI());
            var x = s3.GetUnit("x"); x.Strain = x.MaxStrain * 0.9f;
            var noRoll = new LastStandProbe(); noRoll.Defaults.LastStandChance = 0f; noRoll.Defaults.LastStandWeaknessBonus = 0f;   // so the first call can't stand
            bool restedBefore = noRoll.RestFor(s3, x) != null;
            s3.ApplyStatus(x, new StatusEffect { Id = StatusIds.LastStand, SourceId = "x", ExpiresAt = float.MaxValue  }, x);
            Check(restedBefore && probe.RestFor(s3, x) == null && probe.Stand(s3, x), "Last stand: a unit that would rest at high strain fights on instead, for good");
        }

        // --- Last stands happen in real fights: high-strain units next to a battered squad.
        {
            int stands = 0, runs = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var st = new BattleState();
                st.Units.Add(U(enemies.Skirmisher, "k" + seed, Team.Enemy, 0, 0));
                var p = U(brawler, "p", Team.Player, 0, 2.5f); p.Health = 15f; p.Strain = 100f;
                st.Units.Add(p);
                var sim = new BattleSimulation(st, 200 + seed);
                var k = sim.GetUnit("k" + seed);   // a new id each time: the roll is fixed per unit and time window
                k.Strain = k.MaxStrain * 0.8f;
                k.StrainRecoveryPerSecond = 0f;
                Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 12);
                if (Ev(sim, EventType.StatusApplied).Any(e => e.TargetId == k.Id && (string)e.Payload == StatusIds.LastStand)) stands++;
                if (Ev(sim, EventType.MoveStarted).Any(e => e.ActorId == k.Id)) runs++;
            }
            Check(stands > 0 && runs > 0, "Last stand in a fight: " + stands + "/40 stood their ground, " + runs + "/40 ran");
        }

        // --- Brutebeast AI: Charges an enemy standing in front of a wall.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Brutebeast, "b", Team.Enemy, 0, 17), Dummy("p", Team.Player, 0, 21) });
            var sim = new BattleSimulation(st, 72, paths: new BoxedPaths());
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 6);
            var first = Starts(sim, "b").Select(i => i.ActionId).FirstOrDefault();
            Check(first == "charge" && Ev(sim, EventType.Damage).Any(x => x.ActorId == "b" && ((DamageInfo)x.Payload).Amount > 29f), "Brutebeast AI: opens with a Charge that pins the target on the wall (" + first + ")");
        }

        // --- Brutebeast AI: the follow-up only as a combo.
        {
            UnitAIs.Register("test_stunner", new Stunner());
            var stunner = U(gunner, "z", Team.Enemy, -3, 0); stunner.AIProfile = "test_stunner";
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Brutebeast, "b", Team.Enemy, 0, 0), stunner, Dummy("p", Team.Player, 0, 1.6f, 2000f) });
            var sim = new BattleSimulation(st, 73);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 10);
            var used = Starts(sim, "b").Select(i => i.ActionId).ToList();

            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(enemies.Brutebeast, "b", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 1.6f, 2000f) });
            var plain = new BattleSimulation(st2, 74);
            Run(plain, u => UnitCommand.Wait(u.Id, 0.5f), 30);
            var usedPlain = Starts(plain, "b").Select(i => i.ActionId).ToList();
            Check(used.Contains("ravage_followup"), "Brutebeast AI: follows Ravage up on a target stunned long enough (" + string.Join(",", used.Take(4)) + ")");
            // Every follow-up it did take landed inside a stun (a heavy hit at max strain unravels the target, which can set one up).
            var stuns = Ev(plain, EventType.Stun).Where(x => x.TargetId == "p").ToList();
            var follows = Ev(plain, EventType.ActionStarted).Where(x => x.ActorId == "b" && ((ActionStartedInfo)x.Payload).ActionId == "ravage_followup").ToList();
            bool allCombos = follows.All(f => stuns.Any(s => s.SimTime <= f.SimTime + 1e-3f && s.SimTime + ((StunInfo)s.Payload).Duration >= f.SimTime + ((ActionStartedInfo)f.Payload).Windup));
            Check(usedPlain.Count(a => a == "ravage") >= 3 && allCombos, "Brutebeast AI: a follow-up only when it combos (" + usedPlain.Count(a => a == "ravage") + " Ravages, " + follows.Count + " follow-ups, all inside a stun: " + allCombos + ")");
        }

        // --- Caster AI: Distort Space on a target that stays put.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Caster, "c", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 4) });   // Kinetic Blast (always hits) knocks it 3m back a hit: start close enough for Distort Space (10m) to stay in reach
            var sim = new BattleSimulation(st, 75);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 8);
            var used = Starts(sim, "c").Select(i => i.ActionId).ToList();
            Check(used.Contains("distort_space") && used.Contains("kinetic_blast"), "Caster AI: casts Distort Space and Kinetic Blast (" + string.Join(",", used.Distinct()) + ")");
        }
    }

    /// <summary>The squad against the scene's default enemies: two Casters and two Brutebeasts.</summary>
    static void CasterBruteBattles(int count)
    {
        Console.WriteLine("\nBattles vs Casters and Brutebeasts (" + count + ")");
        var used = new Dictionary<string, int>();
        int exceptions = 0, unfinished = 0, wallSlams = 0, lastStands = 0;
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
                st.Units.Add(U(enemies.Caster, "E_c1", Team.Enemy, -5, 10));
                st.Units.Add(U(enemies.Caster, "E_c2", Team.Enemy, 5, 10));
                st.Units.Add(U(enemies.Brutebeast, "E_b1", Team.Enemy, -2, 8));
                st.Units.Add(U(enemies.Brutebeast, "E_b2", Team.Enemy, 2, 8));
                if (seed % 2 == 0) st.Terrain = ArenaTerrain();
                var sim = new BattleSimulation(st, 1300 + seed, seed % 3 == 0 ? new BoxOcclusion() : null, new BoxedPaths());
                var players = new AIRouter();
                Run(sim, u => players.Decide(sim, u), 3000);
                if (sim.Outcome == BattleOutcome.InProgress) unfinished++;
                outcomes[sim.Outcome] = outcomes.TryGetValue(sim.Outcome, out var o) ? o + 1 : 1;
                foreach (var e in sim.Timeline.Events)
                {
                    if (e.Type == EventType.ActionStarted && e.ActorId.StartsWith("E_"))
                    {
                        var id = ((ActionStartedInfo)e.Payload).ActionId;
                        used[id] = used.TryGetValue(id, out var c) ? c + 1 : 1;
                    }
                    if (e.Type == EventType.Damage && ((DamageInfo)e.Payload).ActionId == "charge") wallSlams++;
                    if (e.Type == EventType.StatusApplied && (string)e.Payload == StatusIds.LastStand) lastStands++;
                }
            }
            catch (Exception ex) { exceptions++; if (exceptions <= 3) Console.WriteLine("  seed " + seed + ": " + ex); }
        }
        Console.WriteLine("  outcomes: " + string.Join(", ", outcomes.Select(kv => kv.Key + "=" + kv.Value)));
        Console.WriteLine("  enemy actions: " + string.Join(", ", used.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value)));
        Console.WriteLine("  wall slams: " + wallSlams + ", last stands (both sides): " + lastStands);
        Check(exceptions == 0, "no exceptions");
        Check(unfinished == 0, "every battle finished (" + unfinished + " unfinished)");
        string[] all = { "kinetic_blast", "distort_space", "ravage", "charge" };
        var never = all.Where(a => !used.ContainsKey(a)).ToList();
        Check(never.Count == 0, "the Caster's and Brutebeast's abilities got used" + (never.Count > 0 ? " (never: " + string.Join(", ", never) + ")" : ""));
        Check(wallSlams > 0, "Charges slammed someone into a wall (" + wallSlams + ")");
    }
}
