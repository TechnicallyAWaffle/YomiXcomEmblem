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
        Console.WriteLine("\nRound BU: melee cones, chasing shots, step height, flying enemies");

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

        NextWaveTests();
        FlyerTests();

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

    /// <summary>A battle with a 2m high block from z = 5 to z = 11.</summary>
    static BattleSimulation LedgeSim(params Unit[] units)
    {
        var st = State(units);
        st.Terrain.Blocks.Add(Block(-6, 5, 6, 11, 2f));
        return new BattleSimulation(st, 7, enemyAI: new ScriptAI()) { HoldVictory = true };
    }

    static void NextWaveTests()
    {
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
            var sim = LedgeSim(Runner("p", Team.Player, 0, pz), Flyer("e", 0, 0));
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
            var sim = LedgeSim(Runner("p", Team.Player, 20, -20), Flyer("e", 0, 0), Flyer("low", 4, 8, 4f, 2.5f, 1.5f));
            float start = sim.GetUnit("e").Position.y, over = 0f;
            RunTo(sim, 8f, ThenIdle(UnitCommand.MoveTo("e", new Vector3(0, 0, 14))), () => { var q = sim.GetUnit("e").Position; if (Mathf.Abs(q.z - 10f) < 0.3f) over = q.y; });
            var e = sim.GetUnit("e").Position;
            Check(Mathf.Abs(start - 4f) < 0.01f && Mathf.Abs(over - 4f) < 0.01f && Mathf.Abs(e.z - 14f) < 0.1f && Mathf.Abs(e.y - 4f) < 0.01f && Mathf.Abs(sim.GetUnit("low").Position.y - 3.5f) < 0.01f,
                "Flyer: 4m up, over a 2m ledge (" + over.ToString("0.0") + "m) and back down (" + e + "); clearance before highest height (" + sim.GetUnit("low").Position.y + ")");
        }

        // --- Onto a ledge: straight up the diagonal, at its move speed along it.
        {
            var sim = LedgeSim(Runner("p", Team.Player, 20, -20), Flyer("e", 0, 0));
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
                var st = State(Runner("p", Team.Player, 20, -20), Flyer("e", 0, 0, 3f, 10f, 1.5f));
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
            var sim = LedgeSim(Runner("p", Team.Player, 0, -3), Flyer("e", 0, 0));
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
            var sim = LedgeSim(Runner("p", Team.Player, 0, -20), Flyer("e", 0, 0));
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

        // --- Melee gets at one out of reach on a Transcended Move.
        {
            var p = Runner("p", Team.Player, 0, -6);
            var sim = LedgeSim(p, Flyer("e", 0, 0));
            RunTo(sim, 4f, ThenIdle(UnitCommand.UseActionWhenInRange("p", p.Actions[0], "e")));
            Check(Ev(sim, EventType.TranscendedFlight).Count() == 1 && Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"), "Flyer: a melee order flies at it and strikes it in the air");
        }
    }

    static BattleState State(params Unit[] units) { var st = new BattleState(); st.Units.AddRange(units); return st; }
}
