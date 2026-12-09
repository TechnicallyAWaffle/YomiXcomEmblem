using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A plain melee strike: 'windup' seconds, reaching 'range', as 'TestStrike' units use it.</summary>
    static ActionDefinition TestStrike(float windup = 0.5f, float range = 2f)
    {
        var d = Fake.Make<ActionDefinition>();
        d.Id = "test_strike"; d.IsRanged = false; d.Range = range; d.Windup = windup; d.Recovery = 0.2f; d.Damage = 10f; d.BaseAccuracy = 1f; d.Targeting = TargetType.Enemy;
        return d;
    }

    static void RoundBUTests()
    {
        Console.WriteLine("\nRound BU: melee cones, chasing shots, step height, vaults, flying enemies");

        // --- A melee strike commits to a cone 0.1s before it lands: a target that dashes out of it is missed, one that dashes
        //     straight away (still in the cone) or doesn't dodge is hit.
        foreach (var way in new[] { new Vector3(3, 0, 1), new Vector3(0, 0, 1.9f), Vector3.zero })
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var strike = TestStrike(); f.Actions.Add(strike);
            var d = Dummy("e", Team.Enemy, 0, 1.2f, 5000f); d.BaseDodge = 0f;
            var sim = DSim(f, d);
            bool moved = false;
            RunTo(sim, 0.9f, ThenIdle(UnitCommand.UseAction("f", strike, "e")), () =>
            {
                if (!moved && way != Vector3.zero && sim.Now > 0.43f) { moved = true; sim.SlideUnitTo(sim.GetUnit("e"), way, 0.05f); }
            });
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "e"), misses = Ev(sim, EventType.Miss).Count(x => x.TargetId == "e");
            bool out_ = way.x > 0f;
            Check(out_ ? hits == 0 && misses == 1 : hits == 1, "Melee cone: target " + (way == Vector3.zero ? "stays: hit" : out_ ? "leaves to the side: missed" : "backs straight off: hit") + " (" + hits + " hits, " + misses + " misses)");
        }

        // --- Already out of reach when it commits: a plain miss, nothing to dodge.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var strike = TestStrike(); f.Actions.Add(strike);
            var d = Dummy("e", Team.Enemy, 0, 1.2f, 5000f); d.BaseDodge = 1f;
            var sim = DSim(f, d);
            bool moved = false;
            RunTo(sim, 0.9f, ThenIdle(UnitCommand.UseAction("f", strike, "e")), () =>
            {
                if (!moved && sim.Now > 0.3f) { moved = true; sim.TeleportUnit(sim.GetUnit("e"), new Vector3(0, 0, 12), null); }
            });
            Check(!Ev(sim, EventType.Dodge).Any() && Ev(sim, EventType.Miss).Any(x => x.TargetId == "e") && !Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"),
                "Melee cone: a target already gone isn't hit, and has nothing to dodge");
        }

        // --- Dodging doesn't pause a windup.
        {
            var p = U(squad.Melee, "p", Team.Player, 0, 0); p.BaseDodge = 1f;
            var slow = TestStrike(1f); p.Actions.Add(slow);
            var e = U(brawler, "e", Team.Enemy, 0, 1.2f); e.MaxHealth = e.Health = 5000f; e.BaseDodge = 0f;
            var quick = TestStrike(0.3f); e.Actions.Insert(0, quick);
            bool struck = false;
            var sim = new BattleSimulation(State(p, e), 5, enemyAI: new FuncAI((s, u) => { if (struck) return UnitCommand.Wait(u.Id, 5f); struck = true; return UnitCommand.UseAction(u.Id, quick, "p"); }));
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction("p", slow, "e") : UnitCommand.Wait(u.Id, 1f), 12);
            var dodge = Ev(sim, EventType.Dodge).FirstOrDefault(x => x.TargetId == "p");
            var start = Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "p");
            var done = Ev(sim, EventType.ActionResolved).FirstOrDefault(x => x.ActorId == "p");
            float windup = ((ActionStartedInfo)start.Payload).Windup;
            Check(dodge.TargetId == "p" && done.ActorId == "p" && Mathf.Abs(done.SimTime - start.SimTime - windup) < 0.03f,
                "Dodge: the windup it interrupts nothing of lands on time (" + (done.SimTime - start.SimTime).ToString("0.00") + "s of " + windup.ToString("0.00") + "s)");
        }

        VaultTests();
        FlyerTests();
        VaultBattles(24);

        // --- The route grid: quick enough, and it gets around everything on the arena.
        {
            var t = ArenaTerrain();
            var paths = new TerrainPaths(new StraightLinePathService(), t);
            var path = new List<Vector3>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool ok = paths.TryGetPath(new Vector3(-18, 0, 0), new Vector3(18, 0, 0), path);
            double build = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            for (int i = 0; i < 50; i++) ok &= paths.TryGetPath(new Vector3(-18, 0, -3 + i * 0.1f), new Vector3(18, 0, 3), path);
            double each = watch.Elapsed.TotalMilliseconds / 50;
            watch.Restart();
            bool up = true;
            for (int i = 0; i < 50; i++) up &= paths.TryGetPath(new Vector3(-18, 0, 0), new Vector3(-12, 1.2f, 4), path);
            Check(ok && up, "Routes: across the arena and up onto its low ledges (first " + build.ToString("0.0") + "ms, then " + each.ToString("0.00") + "ms each, up " + (watch.Elapsed.TotalMilliseconds / 50).ToString("0.00") + "ms)");
        }
    }

    /// <summary>The universal Vault, as its asset has it.</summary>
    static ActionDefinition TestVault()
    {
        var d = Fake.Make<ActionDefinition>();
        d.Id = "vault"; d.BehaviorId = "vault"; d.IsRanged = false; d.Range = 15f; d.Windup = 0.75f; d.Recovery = 0.5f; d.StrainOnSelf = 10f; d.Targeting = TargetType.Position;
        return d;
    }

    static Unit Vaulter(string id, Team team, float x, float z)
    {
        var u = U(squad.Melee, id, team, x, z);
        u.BaseDodge = 0f; u.MaxHealth = u.Health = 5000f;
        u.Actions.Insert(0, TestStrike(0.2f)); u.Actions.Add(TestVault());
        return u;
    }

    /// <summary>A battle with a 2m high block from z = 5 to z = 11.</summary>
    static BattleSimulation LedgeSim(params Unit[] units)
    {
        var st = State(units);
        st.Terrain.Blocks.Add(Block(-6, 5, 6, 11, 2f));
        return new BattleSimulation(st, 7, enemyAI: new ScriptAI()) { HoldVictory = true };
    }

    static void VaultTests()
    {
        // --- Onto a ledge: windup, leap, recovery after landing; no orders in the air.
        {
            var p = Vaulter("p", Team.Player, 0, 0);
            var sim = LedgeSim(p, Dummy("e", Team.Enemy, 20, 20, 5000f));
            float top = 0f, readyAt = -1f, asked = -1f;
            bool given = false;
            RunTo(sim, 4f, u =>
            {
                if (u.Id != "p") return null;
                if (!given) { given = true; return UnitCommand.UseActionAt("p", u.VaultAction(), new Vector3(0, 2, 8)); }
                if (u.Vault != null && asked < 0f) asked = sim.Now;
                if (u.Vault == null && readyAt < 0f) readyAt = sim.Now;
                return UnitCommand.Idle("p", 0.1f);
            }, () => top = Mathf.Max(top, sim.GetUnit("p").Position.y));
            var leap = Ev(sim, EventType.Vault).Single(); var land = Ev(sim, EventType.Landed).Single();
            float strain = Ev(sim, EventType.StrainChanged).First(x => x.ActorId == "p").Payload is StrainInfo si ? si.Amount : 0f;
            var arc = ((VaultInfo)leap.Payload).Arc;
            Check(Mathf.Abs(leap.SimTime - 0.75f) < 0.05f && Mathf.Abs(strain - 10f) < 0.01f && top > 3f && Mathf.Abs(land.SimTime - leap.SimTime - arc.Seconds) < 0.03f,
                "Vault: 0.75s windup, 10 strain, then up (" + top.ToString("0.0") + "m) and onto the ledge in " + arc.Seconds.ToString("0.00") + "s");
            Check(asked < 0f && Mathf.Abs(readyAt - land.SimTime - 0.5f) < 0.05f && Mathf.Abs(sim.GetUnit("p").Position.y - 2f) < 0.01f,
                "Vault: no orders in the air, the next " + (readyAt - land.SimTime).ToString("0.00") + "s after the landing (" + sim.GetUnit("p").Position + ")");
        }

        // --- Off at full speed, slower up to its highest point, faster down again.
        foreach (var to in new[] { new Vector3(0, 2, 8), new Vector3(12, 0, 0), new Vector3(0, 0, -5) })
        {
            var sim = LedgeSim(Vaulter("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20, 20, 5000f));
            var arc = sim.Vaults.Plan(sim.GetUnit("p"), Vector3.zero, to);
            var speeds = new List<float>(); int top = 0, slow = 0;
            for (int i = 0; i < 40; i++)
            {
                speeds.Add(Vector3.Distance(arc.At(i / 40f), arc.At((i + 1) / 40f)));
                if (arc.At(i / 40f).y > arc.At(top / 40f).y) top = i;
                if (speeds[i] < speeds[slow]) slow = i;
            }
            bool falls = true; for (int i = 1; i <= slow; i++) falls &= speeds[i] <= speeds[i - 1] + 1e-4f;
            bool rises = true; for (int i = slow + 1; i < 40; i++) rises &= speeds[i] >= speeds[i - 1] - 1e-4f;
            Check(falls && rises && Mathf.Abs(slow - top) <= 3 && speeds[0] > 2f * speeds[slow] && speeds[39] > 1.4f * speeds[slow],
                "Vault to " + to + ": speed " + speeds[0].ToString("0.00") + " > " + speeds[slow].ToString("0.00") + " > " + speeds[39].ToString("0.00") + ", slowest at " + slow + " (top " + top + ")");
        }

        // --- An enemy that could walk vaults at its prey only with two others already on it; one that can't walk there vaults alone.
        foreach (int others in new[] { 0, 1, 2 })
            foreach (bool ledge in new[] { false, true })
            {
                if (ledge && others > 0) continue;
                var units = new List<Unit> { Dummy("p", Team.Player, 0, ledge ? 7 : -12, 5000f), Vaulter("v", Team.Enemy, 0, 0) };
                for (int i = 0; i < others; i++) { var o = Vaulter("o" + i, Team.Enemy, 18 - 36 * i, -12); o.Actions.RemoveAll(a => a.Id == "vault"); units.Add(o); }
                var st = State(units.ToArray()); st.Terrain.Blocks.Add(Block(-6, 5, 6, 11, 2f));
                var sim = new BattleSimulation(st, 7, enemyAI: new ScriptAI()) { HoldVictory = true };
                RunTo(sim, 2.5f, u => u.Id == "p" || (u.Id == "v" && sim.Now < 0.25f) ? UnitCommand.Idle(u.Id, 0.3f) : UnitCommand.UseActionWhenInRange(u.Id, u.Actions[0], "p"));
                bool vaulted = Ev(sim, EventType.Vault).Any(x => x.ActorId == "v");
                Check(vaulted == (ledge || others == 2), "Vault: an enemy " + (ledge ? "that can't walk to its prey" : "with " + others + " others on its prey") + (vaulted ? " vaults" : " walks") + " at it");
            }

        // --- One enemy left (not counting a map objective): the next wave comes a second later, the one after that when it was due.
        {
            var shrine = Made("shrine", Team.Enemy, 15, 15, 5000f, d => d.MapObjective = true);
            var sim = new BattleSimulation(State(Dummy("p", Team.Player, 0, 0, 5000f), Dummy("a", Team.Enemy, 10, 0, 50f), Dummy("b", Team.Enemy, -10, 0, 5000f), shrine), 7, enemyAI: new ScriptAI());
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 30f); sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 30f); sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 60f);
            bool killed = false; float early = -1f;
            RunTo(sim, 8f, u => UnitCommand.Idle(u.Id, 0.5f), () => { if (!killed && sim.Now > 2f) { killed = true; early = sim.Reinforcements.Pending[0].At; sim.GetUnit("a").Health = 0f; } });
            var came = Ev(sim, EventType.DropStarted).Select(x => x.SimTime).ToList();
            Check(early == 30f && came.Count == 2 && came.All(t => Mathf.Abs(t - 3.05f) < 0.15f) && sim.Reinforcements.Pending.Count == 1 && sim.Reinforcements.Pending[0].At == 60f,
                "Reinforcements: with one enemy left the next wave comes a second later (" + string.Join(", ", came.Select(t => t.ToString("0.00"))) + "), the last one still at 60s");
        }

        // --- A plan queued behind a vault goes on once it has landed and recovered.
        {
            var p = Vaulter("p", Team.Player, 0, 0);
            var guard = Fake.Make<ActionDefinition>(); guard.Id = "test_self"; guard.BehaviorId = "self_buff"; guard.Targeting = TargetType.Self; guard.Windup = 0.1f; guard.Recovery = 0.1f;
            p.Actions.Add(guard);
            var sim = LedgeSim(p, Dummy("e", Team.Enemy, 20, 20, 5000f));
            sim.SubmitCommand(UnitCommand.UseActionAt("p", p.VaultAction(), new Vector3(0, 2, 8)));
            sim.SubmitCommand(UnitCommand.UseAction("p", guard, "p"));
            RunTo(sim, 4f, u => UnitCommand.Idle(u.Id, 0.1f));
            float land = Ev(sim, EventType.Landed).Single().SimTime, used = Ev(sim, EventType.ActionStarted).Last(x => x.ActorId == "p" && ((ActionStartedInfo)x.Payload).ActionId == "test_self").SimTime;
            Check(Mathf.Abs(used - land - 0.5f) < 0.06f, "Vault: an ability queued behind it starts " + (used - land).ToString("0.00") + "s after the landing");
        }

        // --- A melee order on an enemy up on a ledge vaults at it and strikes before it lands; one that can be walked to is walked to.
        foreach (bool high in new[] { true, false })
        {
            var p = Vaulter("p", Team.Player, 0, 0);
            var e = Dummy("e", Team.Enemy, 0, high ? 7 : -7, 5000f); e.BaseDodge = 0f;
            var sim = LedgeSim(p, e);
            RunTo(sim, 4f, ThenIdle(UnitCommand.UseActionWhenInRange("p", p.Actions[0], "e")));
            var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e");
            var start = Ev(sim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == "p" && ((ActionStartedInfo)x.Payload).ActionId == "test_strike");
            var land = Ev(sim, EventType.Landed).FirstOrDefault();
            Check(hit.TargetId == "e" && Ev(sim, EventType.Vault).Any() == high && (!high || start.SimTime < land.SimTime),
                "Vault: a melee order on an enemy " + (high ? "on a ledge vaults at it, striking from the air (" + start.SimTime.ToString("0.00") + " < " + land.SimTime.ToString("0.00") + ")" : "on the level walks"));
        }

        // --- Hit in the air: straight down, stunned until it lands, fall damage; no dodging up there.
        {
            var p = Vaulter("p", Team.Player, 0, 0); p.BaseDodge = 1f;
            var sim = LedgeSim(p, Dummy("e", Team.Enemy, 20, 20, 5000f));
            Vector3 at = Vector3.zero; bool struck = false; float dodge = 1f;
            RunTo(sim, 3f, ThenIdle(UnitCommand.UseActionAt("p", p.VaultAction(), new Vector3(0, 2, 8))), () =>
            {
                var u = sim.GetUnit("p");
                if (struck || u.Vault == null || u.Position.z < 2f) return;
                struck = true; at = u.Position; dodge = u.EffectiveDodge();
                sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("e"), Definition = TestStrike(), TargetId = "p", IgnoreRange = true, Unerring = true }, 0f);
            });
            Vector3 d = sim.GetUnit("p").Position - at; d.y = 0f;
            Check(struck && dodge == 0f && d.magnitude < 0.6f && !Ev(sim, EventType.Landed).Any() && Ev(sim, EventType.Fall).Any() && Ev(sim, EventType.Damage).Any(x => x.TargetId == "p" && ((DamageInfo)x.Payload).ActionId == "fall"),
                "Vault: hit in mid-air (no dodge there) it falls straight down and is hurt (" + at + " > " + sim.GetUnit("p").Position + ")");
        }

        // --- An enemy in the middle of a vault is gone after once it lands.
        {
            var p = Vaulter("p", Team.Player, 0, 0);
            var e = Vaulter("e", Team.Enemy, 8, 0);
            var sim = LedgeSim(p, e);
            bool ordered = false, vaulted = false;
            RunTo(sim, 6f, u =>
            {
                if (u.Id == "e") { if (vaulted) return null; vaulted = true; return UnitCommand.UseActionAt("e", u.VaultAction(), new Vector3(8, 0, -12)); }
                if (!ordered && sim.GetUnit("e").Vault != null) { ordered = true; return UnitCommand.UseActionWhenInRange("p", u.Actions[0], "e"); }
                return UnitCommand.Idle(u.Id, 0.05f);
            });
            float land = Ev(sim, EventType.Landed).First().SimTime;
            var first = Ev(sim, EventType.MoveStarted).FirstOrDefault(x => x.ActorId == "p" && ((MoveInfo)x.Payload).Path.Count > 1 && Vector3.Distance(((MoveInfo)x.Payload).Path[0], ((MoveInfo)x.Payload).Path.Last()) > 0.5f);
            Check(ordered && first.ActorId == "p" && first.SimTime >= land - 0.02f && Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"), "Vault: an enemy in mid-vault is chased once it lands (" + first.SimTime.ToString("0.00") + ", landed " + land.ToString("0.00") + ")");
        }
    }

    /// <summary>Whole battles on the raised arena between AI sides that can vault: nobody gets stuck, and vaults are used, not spammed.</summary>
    static void VaultBattles(int count)
    {
        int unfinished = 0, vaults = 0, struck = 0, broken = 0, actions = 0, forks = 0;
        for (int seed = 0; seed < count; seed++)
        {
            var defs = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Melee, enemies.Sniper, enemies.Assassin, squad.Sharpshooter, squad.Melee };
            var st = new BattleState { Terrain = ArenaTerrain() };
            for (int i = 0; i < defs.Length; i++)
            {
                var u = U(defs[i], (i < 4 ? "P_" : "E_") + i, i < 4 ? Team.Player : Team.Enemy, -6 + 4 * (i % 4), i < 4 ? -10 : 10);
                u.Actions.Add(TestVault());
                st.Units.Add(u);
            }
            var sim = new BattleSimulation(st, 400 + seed, null, new BoxedPaths());
            var players = new AIRouter();
            Run(sim, u => players.Decide(sim, u), 3000);
            if (sim.Outcome == BattleOutcome.InProgress) unfinished++;
            vaults += Ev(sim, EventType.Vault).Count();
            struck += Ev(sim, EventType.Vault).Count(x => x.TargetId != null);
            broken += Ev(sim, EventType.Vault).Count() - Ev(sim, EventType.Landed).Count();
            actions += Ev(sim, EventType.ActionStarted).Count(x => ((ActionStartedInfo)x.Payload).ActionId != "idle" && ((ActionStartedInfo)x.Payload).ActionId != "wait");
        }
        Check(unfinished == 0 && vaults > 0 && vaults < actions / 4, "Vault: " + count + " AI battles with it: " + unfinished + " unfinished, " + vaults + " vaults (" + struck + " at someone, " + broken + " knocked down) of " + actions + " abilities");
    }

    static Unit Flyer(string id, float x, float z, float height = 4f, float max = 10f, float min = 1f)
    {
        var def = Fake.Make<UnitDefinition>();
        def.Flies = true; def.FlightHeight = height; def.MaxFlightHeight = max; def.MinGroundClearance = min;
        var u = Dummy(id, Team.Enemy, x, z, 5000f); u.Definition = def; u.BaseDodge = 0f;
        return u;
    }

    /// <summary>Shoves, pulls, teleports and swaps act on a flyer's height; it climbs back by itself.</summary>
    static void FlyerMovedTests()
    {
        // What 'move' does to a flyer 4m up at the origin, the player 'pz' metres in front of it: how low and high it got, where it was right after, and where it ended.
        Vector3 Moved(float pz, string what, System.Action<BattleSimulation, Unit, Unit> move, out float low, out float high, out bool hurt, out Unit player)
        {
            var sim = LedgeSim(Vaulter("p", Team.Player, 0, pz), Flyer("e", 0, 0));
            var e = sim.GetUnit("e"); var p = player = sim.GetUnit("p");
            float lo = 9f, hi = 0f; int n = 0; Vector3 after = Vector3.zero;
            RunTo(sim, 8f, u => null, () =>
            {
                if (n++ == 2) { move(sim, p, e); if (!sim.IsGliding(e)) after = e.Position; }
                if (n > 3 && after == Vector3.zero && !sim.IsGliding(e)) after = e.Position;
                lo = Mathf.Min(lo, e.Position.y); hi = Mathf.Max(hi, e.Position.y);
            });
            low = lo; high = hi; hurt = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e");
            Check(Mathf.Abs(e.Position.y - 4f) < 0.02f, "Flyer " + what + ": back at its height afterwards (" + e.Position.y.ToString("0.00") + "m)");
            return after;
        }
        ActionDefinition Displacing(DisplaceMode mode, float metres) { var d = TestStrike(); d.Displace = mode; d.DisplaceDistance = metres; return d; }
        float l, h; bool hit; Unit pl; Vector3 at;

        at = Moved(-4f, "pulled in", (s, p, e) => s.DisplaceUnit(e, p, Displacing(DisplaceMode.TowardSource, 10f)), out l, out h, out hit, out pl);
        Check(l < 0.1f && !hit && at.z < -2f && at.z > -3.5f, "Flyer: a long pull brings it down beside whoever pulls, unhurt (" + at + ")");
        at = Moved(-4f, "pulled a little", (s, p, e) => s.DisplaceUnit(e, p, Displacing(DisplaceMode.TowardSource, 2f)), out l, out h, out hit, out pl);
        Check(Mathf.Abs((at - new Vector3(0, 4, 0)).magnitude - 2f) < 0.15f && at.y < 3f, "Flyer: a 2m pull takes it 2m through the air, down too (" + at + ")");
        at = Moved(-0.1f, "pulled from overhead", (s, p, e) => s.DisplaceUnit(e, p, Displacing(DisplaceMode.TowardSource, 10f)), out l, out h, out hit, out pl);
        Check(l < 0.1f, "Flyer: pulled by someone right under it, it comes down (" + l.ToString("0.0") + "m)");
        at = Moved(-4f, "pushed away", (s, p, e) => s.DisplaceUnit(e, p, Displacing(DisplaceMode.AwayFromSource, 3f)), out l, out h, out hit, out pl);
        Check(Mathf.Abs(h - 6.1f) < 0.2f && Mathf.Abs(at.z - 2.1f) < 0.2f, "Flyer: pushed from below, it goes up and away (" + at + ", up to " + h.ToString("0.0") + "m)");
        at = Moved(-4f, "held while pushed", (s, p, e) => { s.ApplyStun(e, 0.4f, p); s.PushUnit(e, new Vector3(0, 0, 3), 0.3f, p); }, out l, out h, out hit, out pl);
        Check(h > 5f && !hit, "Flyer: stunned, a shove still carries it up (" + h.ToString("0.0") + "m)");
        at = Moved(-4f, "teleported", (s, p, e) => s.TeleportUnit(e, new Vector3(3, 0, 0), p), out l, out h, out hit, out pl);
        Check((at - new Vector3(3, 0, 0)).magnitude < 0.05f && !hit, "Flyer: teleported by another, it arrives on the ground, unhurt (" + at + ")");
        at = Moved(-4f, "blinking", (s, p, e) => s.TeleportUnit(e, new Vector3(3, 0, 0), e), out l, out h, out hit, out pl);
        Check(l > 3.95f, "Flyer: its own blink keeps it up there (" + at + ")");
        float start = 0f;
        at = Moved(-4f, "swapped", (s, p, e) => { s.SwapUnits(p, e, p); start = p.Position.y; }, out l, out h, out hit, out pl);
        Check((at - new Vector3(0, 0, -4)).magnitude < 0.05f && !hit && Mathf.Abs(start - 4f) < 0.01f && pl.Position.magnitude < 0.05f && pl.LastHitTag == "fall",
            "Flyer: swapped with one on the ground, it is down there and the other falls from " + start.ToString("0.0") + "m (" + pl.Position + ")");
    }

    static void FlyerTests()
    {
        // --- It flies over a ledge it clears without rising; its clearance counts for more than its highest height.
        {
            var sim = LedgeSim(Vaulter("p", Team.Player, 20, -20), Flyer("e", 0, 0), Flyer("low", 4, 8, 4f, 2.5f, 1.5f));
            float start = sim.GetUnit("e").Position.y, over = 0f;
            RunTo(sim, 8f, ThenIdle(UnitCommand.MoveTo("e", new Vector3(0, 0, 14))), () => { var q = sim.GetUnit("e").Position; if (Mathf.Abs(q.z - 10f) < 0.3f) over = q.y; });
            var e = sim.GetUnit("e").Position;
            Check(Mathf.Abs(start - 4f) < 0.01f && Mathf.Abs(over - 4f) < 0.01f && Mathf.Abs(e.z - 14f) < 0.1f && Mathf.Abs(e.y - 4f) < 0.01f && Mathf.Abs(sim.GetUnit("low").Position.y - 3.5f) < 0.01f,
                "Flyer: 4m up, over a 2m ledge (" + over.ToString("0.0") + "m) and back down (" + e + "); clearance before highest height (" + sim.GetUnit("low").Position.y + ")");
        }

        // --- Onto a ledge: straight up the diagonal, at its move speed along it.
        {
            var sim = LedgeSim(Vaulter("p", Team.Player, 20, -20), Flyer("e", 0, 0));
            var e = sim.GetUnit("e"); float bend = 0f, fast = 0f, at = 0f, speed = e.EffectiveMoveSpeed(); Vector3 from = e.Position, was = from, end = new Vector3(0, 6, 8);
            RunTo(sim, 6f, ThenIdle(UnitCommand.MoveTo("e", new Vector3(0, 0, 8))), () =>
            {
                var q = e.Position;
                bend = Mathf.Max(bend, Vector3.Cross(q - from, (end - from).normalized).magnitude);
                if (sim.Now > at) fast = Mathf.Max(fast, (q - was).magnitude / (sim.Now - at)); was = q; at = sim.Now;
            });
            Check((e.Position - end).magnitude < 0.02f && bend < 0.02f && Mathf.Abs(fast - speed) < 0.05f, "Flyer: onto a ledge in a straight diagonal (" + bend.ToString("0.00") + "m off it) at its move speed (" + fast.ToString("0.00") + " of " + speed.ToString("0.00") + ")");
        }

        // --- Over tall cover, which only Solids knows: never in it, whichever way it crosses; stopped over it, it stays above it.
        {
            int inside = 0, arrived = 0, runs = 0; float top = 0f;
            for (int a = 0; a < 12; a++)
            {
                var st = State(Vaulter("p", Team.Player, 20, -20), Flyer("e", 0, 0, 3f, 10f, 1.5f));
                var grid = new HeightGrid { MinX = -20, MinZ = -20, Cell = 0.25f, Width = 160, Depth = 160, Heights = new float[160 * 160] };
                for (int i = 0; i < 160; i++) for (int j = 0; j < 160; j++) { var c = grid.Center(i, j); float r = Mathf.Max(Mathf.Abs(c.x), Mathf.Abs(c.z)); if (r > 4f && r < 5f) grid.Heights[j * 160 + i] = 6.5f; }
                st.Terrain.Solids = grid;
                var sim = new BattleSimulation(st, 7, enemyAI: new ScriptAI()) { HoldVictory = true };
                var e = sim.GetUnit("e"); var dir = new Vector3(Mathf.Cos(a * 0.55f), 0f, Mathf.Sin(a * 0.55f)); bool cut = a % 3 == 2, stopped = false;
                RunTo(sim, 12f, ThenIdle(UnitCommand.MoveTo("e", dir * 11f)), () =>
                {
                    if (sim.Terrain.SolidTop(e.Position, e.BodyRadius * 0.9f) > e.Position.y + 0.01f) inside++;
                    top = Mathf.Max(top, e.Position.y);
                    if (cut && !stopped && sim.Terrain.SolidAt(e.Position.x, e.Position.z) > 6f) { stopped = true; sim.HaltWalk(e); }
                });
                runs++;
                Vector3 off = e.Position - dir * 11f; off.y = 0f;
                if (cut ? stopped && e.Position.y > 7.9f : off.magnitude < 0.1f && Mathf.Abs(e.Position.y - 3f) < 0.05f) arrived++;
            }
            Check(inside == 0 && arrived == runs && top < 10f, "Flyer: over 6.5m walls on its way, " + arrived + "/" + runs + " ended right, " + inside + " ticks inside, up to " + top.ToString("0.0") + "m");
        }

        FlyerMovedTests();

        // --- Damage doesn't bring it down, a shove moves it along; it dodges along the ground plane.
        {
            var sim = LedgeSim(Vaulter("p", Team.Player, 0, -3), Flyer("e", 0, 0));
            var e = sim.GetUnit("e"); e.BaseDodge = 1f;
            var tap = TestStrike(); tap.StunDuration = 0f;
            float dodge = e.EffectiveDodge(), low = 9f;
            int n = 0;
            RunTo(sim, 2f, u => null, () =>
            {
                low = Mathf.Min(low, e.Position.y);
                if (n++ == 2) sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("p"), Definition = tap, TargetId = "e", IgnoreRange = true, Unerring = true, HasPush = true, PushTo = new Vector3(3, 0, 0) }, 0f);
            });
            Check(dodge == 1f && low > 3.9f && Mathf.Abs(e.Position.x - 3f) < 0.1f && e.Health < 5000f, "Flyer: damage doesn't knock it down, a shove moves it along (" + e.Position + ")");
        }

        // --- Stunned it drops: briefly and it catches itself, long enough and it hits the ground, hurt; then it climbs back up.
        foreach (float stun in new[] { 0.4f, 2f })
        {
            var sim = LedgeSim(Vaulter("p", Team.Player, 0, -20), Flyer("e", 0, 0));
            var e = sim.GetUnit("e");
            float low = 9f, back = -1f; bool done = false;
            RunTo(sim, 6f, u => null, () =>
            {
                if (!done) { done = true; sim.ApplyStun(e, stun, sim.GetUnit("p")); }
                low = Mathf.Min(low, e.Position.y);
                if (back < 0f && sim.Now > stun && e.Position.y > 3.99f) back = sim.Now;
            });
            bool hurt = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fall");
            Check(stun > 1f ? low < 0.01f && hurt && Mathf.Abs(back - stun - 1.1f) < 0.25f : low > 1.5f && low < 3.5f && !hurt && back > 0f,
                "Flyer: stunned for " + stun + "s it drops to " + low.ToString("0.0") + "m" + (hurt ? ", hurt," : "") + " and is back up at " + back.ToString("0.00"));
        }

        // --- Melee gets at one out of reach by vaulting at it.
        {
            var p = Vaulter("p", Team.Player, 0, -6);
            var sim = LedgeSim(p, Flyer("e", 0, 0));
            RunTo(sim, 4f, ThenIdle(UnitCommand.UseActionWhenInRange("p", p.Actions[0], "e")));
            Check(Ev(sim, EventType.Vault).Count() == 1 && Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"), "Flyer: a melee order vaults at it and strikes it in the air");
        }
    }

    static BattleState State(params Unit[] units) { var st = new BattleState(); st.Units.AddRange(units); return st; }
}
