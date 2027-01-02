using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Nobody is left standing in someone who came to its landing while it slid there, was thrown down there, or was held there.</summary>
    static void ArrivalTests()
    {
        Func<Unit, UnitCommand> waitAll = u => UnitCommand.Wait(u.Id, 0.2f);
        Func<BattleSimulation, bool> apart = sim => BattleSimulation_Flat(sim.GetUnit("a").Position, sim.GetUnit("b").Position) >= sim.GetUnit("a").BodyRadius + sim.GetUnit("b").BodyRadius - 0.001f;

        // A shove whose landing someone took meanwhile.
        {
            var sim = DSim(Dummy("a", Team.Player, 0, 0, 5000f), Dummy("b", Team.Enemy, 20, 0, 5000f));
            var a = sim.GetUnit("a"); var b = sim.GetUnit("b");
            sim.PushUnit(a, new Vector3(6f, 0f, 0f), 0.5f, b);
            RunTo(sim, 0.2f, waitAll);
            b.Position = new Vector3(6.1f, 0f, 0f);
            RunTo(sim, 1f, waitAll);
            Check(apart(sim) && a.Position.x > 4f && Mathf.Abs(b.Position.x - 6.1f) < 0.01f, "Landing taken meanwhile: the one that slid in settles beside whoever stands there, who stays put");
        }
        // One stopped partway, on top of someone.
        {
            var sim = DSim(Dummy("a", Team.Player, 0, 0, 5000f), Dummy("b", Team.Enemy, 3, 0, 5000f));
            var a = sim.GetUnit("a");
            sim.PushUnit(a, new Vector3(6f, 0f, 0f), 1f, sim.GetUnit("b"));
            for (float t = 0.1f; t < 1f && a.Position.x < 2.7f; t += 0.025f) RunTo(sim, t, waitAll);
            bool inside = !apart(sim) && sim.IsGliding(a);
            sim.StopGlide(a);
            RunTo(sim, sim.Now + 0.4f, waitAll);
            Check(inside && apart(sim), "A slide stopped inside someone: it settles out of them");
        }
        // Held by Grasp and Impel against someone, then dropped as the holder is stunned.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), Dummy("a", Team.Player, 6, 0, 5000f), Dummy("b", Team.Enemy, 20, 0, 5000f));
            var t = sim.GetUnit("t"); var a = sim.GetUnit("a"); var b = sim.GetUnit("b"); bool cast = false;
            var grasp = t.Actions.First(x => x.BehaviorId == "grasp");
            Func<Unit, UnitCommand> plan = u => { if (u == t && !cast) { cast = true; return UnitCommand.UseAction("t", grasp, "a"); } return waitAll(u); };
            for (float at = 0.1f; at < 4f && !(a.HeldById == "t" && !sim.IsGliding(a)); at += 0.05f) RunTo(sim, at, plan);
            b.Position = a.Position + new Vector3(0.1f, 0f, 0f);
            RunTo(sim, sim.Now + 0.1f, plan);
            bool held = a.HeldById == "t" && !apart(sim);
            sim.StunUnit(t, 1f, b);
            RunTo(sim, sim.Now + 0.4f, plan);
            Check(held && a.HeldById == null && apart(sim), "Dropped inside someone: held it stays where it is carried, let go it settles out of them");
        }
    }

    /// <summary>
    /// Round MV: walks build up speed (BattleRules.MoveRampStartShare over MoveRampSeconds, kept from one walk to the next), and
    /// nothing but the player stops a player unit on one. Then Transcended Moves (TranscendedMoveSystem) and Void Move.
    /// </summary>
    static void MovementTests()
    {
        Console.WriteLine("\nRound MV: walks building up speed, Transcended Moves, Void Move");
        ArrivalTests();

        // --- The ramp itself: 25% of the speed, all of it after 0.25s, times Boost from then on; SecondsToCover undoes Distance.
        {
            var ramp = new WalkRamp { StartShare = 0.25f, Seconds = 0.25f };
            float d = ramp.Distance(4f, 0.25f), later = ramp.Distance(4f, 2f);
            bool shape = Mathf.Abs(d - 4f * 0.25f * 0.625f) < 1e-4f && Mathf.Abs(later - d - 4f * 1.75f) < 1e-4f
                         && Mathf.Abs(ramp.Distance(4f, 0.01f) / 0.01f - 1f) < 0.1f;   // starts at 1 m/s
            bool inverse = new[] { 0.2f, 1f, 2.5f, 10f }.All(len => new[] { 0f, 0.1f, 1f }.All(from =>
                Mathf.Abs(ramp.Covered(4f, from, from + ramp.SecondsToCover(4f, from, len)) - len) < 1e-3f));
            var boosted = new WalkRamp { StartShare = 0.25f, Seconds = 1f, Boost = 3f };
            shape &= Mathf.Abs(boosted.Distance(4f, 2f) - boosted.Distance(4f, 1f) - 12f) < 1e-4f && Mathf.Abs(boosted.Covered(4f, 0f, boosted.SecondsToCover(4f, 0f, 20f)) - 20f) < 1e-3f;
            bool none = Mathf.Abs(new WalkRamp { StartShare = 1f, Seconds = 0.25f }.SecondsToCover(4f, 0f, 8f) - 2f) < 1e-4f;
            var eased = new WalkRamp { StartShare = 0.25f, PeakShare = 0.75f, Seconds = 1f, Boost = 3f };   // a Transcended Move's: never at full speed until it is off
            bool peak = Mathf.Abs(eased.Distance(4f, 1f) - 2f) < 1e-4f && eased.Covered(4f, 0.99f, 1f) < 0.0301f && Mathf.Abs(eased.Distance(4f, 2f) - 14f) < 1e-4f
                && new[] { 0.2f, 1.5f, 10f }.All(len => Mathf.Abs(eased.Covered(4f, 0.1f, 0.1f + eased.SecondsToCover(4f, 0.1f, len)) - len) < 1e-3f);
            Check(shape && inverse && none && peak, "WalkRamp: 1 m/s rising to 4 m/s over 0.25s (" + d.ToString("0.00") + "m by then); SecondsToCover undoes it");
        }

        // --- A walk: where it is matches the ramp; a speed change goes on with it; the next walk ordered keeps it.
        {
            var p = Dummy("p", Team.Player, 0f, 0f);
            var sim = DSim(p, Dummy("e", Team.Enemy, 20f, 20f));
            var pu = sim.GetUnit("p");
            float speed = pu.EffectiveMoveSpeed();
            bool given = false;
            Func<Unit, UnitCommand> decide = u =>
            {
                if (u.Id != "p" || given) return UnitCommand.Idle(u.Id, 0.1f);
                given = true;
                sim.SubmitCommand(UnitCommand.MoveTo("p", new Vector3(0f, 0f, 6f)));   // starts now
                return UnitCommand.MoveTo("p", new Vector3(0f, 0f, 0f));               // queued behind it
            };
            RunTo(sim, 0.2f, decide);
            float at = pu.Position.z, want = sim.MoveRamp.Distance(speed, 0.2f);
            var first = (MoveInfo)Ev(sim, EventType.MoveStarted).First(x => x.ActorId == "p").Payload;
            Check(Mathf.Abs(at - want) < 0.05f && first.RampElapsed == 0f && Mathf.Abs(first.DistanceAt(0.2f) - want) < 1e-4f,
                "Ramp: 0.2s into a walk it is " + at.ToString("0.00") + "m along (" + want.ToString("0.00") + "m at " + speed.ToString("0.0") + " m/s building up), as the views play it");

            sim.ApplyStatus(pu, new StatusEffect { Id = "slowed_test", SourceId = "p", ExpiresAt = 0.7f, Modifiers = new List<Modifier> { Modifier.Mult(StatId.MoveSpeed, 0.5f) } }, pu);
            var resent = (MoveInfo)Ev(sim, EventType.MoveStarted).Last(x => x.ActorId == "p").Payload;
            Check(Mathf.Abs(resent.RampElapsed - 0.2f) < 1e-3f && Mathf.Abs(resent.Speed - speed * 0.5f) < 1e-3f,
                "Ramp: slowed mid-walk, the rest is sent at the new speed, still " + resent.RampElapsed.ToString("0.00") + "s into the build-up");

            RunTo(sim, 8f, decide);
            var starts = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "p").ToList();
            var back = starts.Select(x => (MoveInfo)x.Payload).LastOrDefault(m => m.Path[m.Path.Count - 1].z < 0.1f);
            Check(back.Path != null && Mathf.Abs(back.RampElapsed - sim.Rules.MoveRampSeconds) < 1e-4f && Mathf.Abs(pu.Position.z) < 0.05f,
                "Ramp: the next walk ordered (from its plan) sets off at full speed");
        }

        // --- Full speed is kept from walk to walk, whichever way they go and whoever orders them; anything else in between, or a stun, and the next builds up again.
        {
            Func<string, float[]> walks = between =>
            {
                var p = U(squad.Melee, "p", Team.Player, 0f, 0f);
                var sim = DSim(p, Dummy("e", Team.Enemy, 20f, 20f));
                var legs = new[] { new Vector3(3f, 0f, 0f), new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 3f) };   // out, straight back, off to the side
                int leg = 0; bool done = between == null;
                RunTo(sim, 6f, u =>
                {
                    if (u.Id != "p") return UnitCommand.Idle(u.Id, 0.2f);
                    if (leg == 1 && !done)
                    {
                        done = true;
                        if (between == "wait") return UnitCommand.Wait("p", 0.2f);
                        if (between == "block") return UnitCommand.UseActionAt("p", A(u, "block"), new Vector3(0f, 0f, 9f));
                        if (between == "stun") { sim.ApplyStun(u, 0.3f, null, true); return UnitCommand.Idle("p", 0.05f); }
                    }
                    return leg < legs.Length ? UnitCommand.MoveTo("p", legs[leg++]) : UnitCommand.Idle("p", 0.2f);
                });
                return Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "p").Select(x => ((MoveInfo)x.Payload).RampElapsed).ToArray();
            };
            float full = new BattleRules().MoveRampSeconds;
            Func<float[], float, bool> second = (r, want) => r.Length == 3 && r[0] == 0f && Mathf.Abs(r[1] - want) < 1e-4f && Mathf.Abs(r[2] - full) < 1e-4f;
            var straight = walks(null);
            Check(Mathf.Abs(full - 0.15f) < 1e-4f && second(straight, full), "Momentum: full speed after " + full + "s, and kept turning back and turning aside (" + string.Join(", ", straight) + ")");
            foreach (var what in new[] { "wait", "block", "stun" }) { var r = walks(what); Check(second(r, 0f), "Momentum: a " + what + " in between and the next walk builds up again (" + string.Join(", ", r) + ")"); }
        }

        // --- An enemy reacts before it Blocks an attack aimed at it: 50-100% of its ReactionSpeed after the windup starts; one too quick for that lands.
        {
            Func<float, int, float> raised = (windup, seed) =>
            {
                var strike = TestStrike(windup); strike.Id = "strike" + seed;
                var p = Dummy("p" + seed, Team.Player, 0f, 0f, 5000f); p.Actions.Add(strike);
                var e = U(squad.Melee, "e", Team.Enemy, 0f, 1.5f); e.ReactionSpeed = 0.4f; e.MaxHealth = e.Health = 5000f;
                var st = new BattleState(); st.Units.AddRange(new[] { p, e });
                var sim = new BattleSimulation(st, 3, enemyAI: FirstWaitThenAI()) { HoldVictory = true };
                float struck = -1f;
                while (sim.Now < 1.5f)   // the enemy plays its own AI; p strikes once
                {
                    if (sim.RunUntilDecision(0.05f).End != SegmentEnd.DecisionNeeded) continue;
                    if (struck >= 0f) { sim.SubmitCommand(UnitCommand.Idle(p.Id, 0.05f)); continue; }
                    struck = sim.Now;
                    sim.SubmitCommand(UnitCommand.UseAction(p.Id, strike, "e"));
                }
                var up = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "block").Select(x => x.SimTime - struck).ToList();
                return up.Count > 0 ? up[0] : -1f;
            };
            var times = Enumerable.Range(0, 8).Select(i => raised(0.5f, i)).ToList();
            Check(times.All(t => t >= 0.2f - 0.03f && t <= 0.4f + 0.03f) && times.Max() - times.Min() > 0.03f && raised(0.15f, 0) < 0f,
                "Block reaction: 0.4s to react, so its Block goes up " + times.Min().ToString("0.00") + "-" + times.Max().ToString("0.00") + "s into the windup; not at all against a 0.15s one");
        }

        // --- A player unit walks on through an enemy's circle and an attack winding up on it: only the player stops it.
        {
            var zone = ZoneAttack(3f, 4f);
            var shot = TestStrike(1f, 30f); shot.Id = "aimed_shot"; shot.IsRanged = true; shot.StunDuration = 0f;
            var e = Dummy("e", Team.Enemy, 0f, -15f, 5000f); e.Actions.Add(zone);
            var e2 = Dummy("e2", Team.Enemy, 0f, -10f, 5000f); e2.Actions.Add(shot);
            var p = Grown("p", -8f, 0f, new UnitGrowth(), TestStrike()); p.Strain = 0f; p.BaseDodge = 0f;
            var sim = DSim(p, e, e2);
            var did = new HashSet<string>();
            RunTo(sim, 5.5f, u =>
            {
                if (u.Id != "p" && u.Id == "e2" && sim.Now < 0.61f) return UnitCommand.Idle("e2", 0.05f);
                if (!did.Add(u.Id)) return UnitCommand.Idle(u.Id, 0.1f);
                return u.Id == "e" ? UnitCommand.UseActionAt("e", zone, Vector3.zero) : u.Id == "e2" ? UnitCommand.UseAction("e2", shot, "p") : UnitCommand.MoveTo("p", new Vector3(8f, 0f, 0f));
            });
            var ends = Ev(sim, EventType.MoveEnded).Where(x => x.ActorId == "p").ToList();
            Check(ends.Count == 1 && ((MoveEndedInfo)ends[0].Payload).Position.x > 7.9f && Ev(sim, EventType.ActionResolved).Any(x => x.ActorId == "e2"),
                "Danger: a player unit walks on through a circle and with an attack winding up on it, all the way");
        }

        TranscendedMoveTests();
    }

    /// <summary>A plain fighter with a quick strike, for Transcended Moves: no dodge, plenty of health.</summary>
    static Unit Runner(string id, Team team, float x, float z)
    {
        var u = U(squad.Melee, id, team, x, z);
        u.BaseDodge = 0f; u.MaxHealth = u.Health = 5000f; u.Strain = 0f;
        u.Actions.Insert(0, TestStrike(0.2f));
        return u;
    }

    static UnitCommand Transcend(string id, Vector3 to) { return UnitCommand.MoveTo(id, to).Transcended(); }

    static float StrainOf(BattleSimulation sim, string id) { return Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == id && ((StrainInfo)x.Payload).Amount > 0f).Sum(x => ((StrainInfo)x.Payload).Amount); }

    static void TranscendedMoveTests()
    {
        // --- Along the ground: 20 strain, up to 75% of its speed over 1s, then SpeedMultiplier times as fast; a jagged way, all of it on the ground; can't be stopped.
        {
            var sim = DSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 30, 30, 5000f));
            var p = sim.GetUnit("p"); float speed = p.EffectiveMoveSpeed();
            var to = new Vector3(0, 0, 24f);
            var preview = sim.TranscendedMoves.Plan(p, p.Position, to, out _);
            float top = 0f, slow = 0f, stray = 0f, high = 0f; Vector3 was = p.Position; float then = 0f; string why; bool cancels = false, status = false;
            RunTo(sim, 8f, ThenIdle(Transcend("p", to)), () =>
            {
                if (sim.Now <= then) return;
                float v = (p.Position - was).magnitude / (sim.Now - then); was = p.Position; then = sim.Now;
                if (sim.Now < sim.TranscendedMoves.WindupFor(preview) - 0.05f) slow = Mathf.Max(slow, v); else top = Mathf.Max(top, v);
                stray = Mathf.Max(stray, Mathf.Abs(p.Position.x)); high = Mathf.Max(high, p.Position.y);
                if (p.Phase == UnitPhase.Moving) { cancels |= sim.CanCancelMove("p", out why); status |= p.HasStatus(TranscendedMoveSystem.Status); }
            });
            var start = Ev(sim, EventType.MoveStarted).Single(x => x.ActorId == "p"); var end = Ev(sim, EventType.MoveEnded).First(x => x.ActorId == "p");
            var info = (MoveInfo)start.Payload;
            Check(Mathf.Abs(StrainOf(sim, "p") - 20f) < 0.01f && slow <= speed * 0.75f + 0.05f && slow > speed * 0.6f && Mathf.Abs(top - sim.Rules.TranscendedMoves.SpeedMultiplier * speed) < 0.2f,
                "Transcended Move: 20 strain, up to " + slow.ToString("0.0") + " m/s over the windup (it walks " + speed.ToString("0.0") + "), then " + top.ToString("0.0"));
            float metres = 0f; for (int i = 1; i < preview.Path.Count; i++) metres += (preview.Path[i] - preview.Path[i - 1]).magnitude;
            float winds = sim.TranscendedMoves.WindupFor(preview), brief = sim.TranscendedMoves.WindupFor(sim.TranscendedMoves.Plan(p, p.Position, p.Position + new Vector3(0, 0, -4f), out _, null, false));
            Check(Mathf.Abs(winds - 1f - 0.05f * metres) < 0.026f && Mathf.Abs(brief - 1.2f) < 0.026f, "Transcended Move: winds up 1s and 0.05s a metre: " + winds.ToString("0.00") + "s for " + metres.ToString("0.0") + "m, " + brief.ToString("0.00") + "s for 4m");
            Check(info.Path.Count >= 6 && stray > 0.35f && high < 0.01f && (p.Position - to).magnitude < 0.05f && info.Path.SequenceEqual(preview.Path) && preview.Plain.Count == 2,
                "Transcended Move: a jagged way of " + info.Path.Count + " points, straying " + stray.ToString("0.0") + "m, never off the ground; the same way as its preview");
            float took = end.SimTime - start.SimTime;
            Check(!cancels && status && !p.HasStatus(TranscendedMoveSystem.Status) && p.GetState<TranscendedMoveState>() == null && Mathf.Abs(took - sim.TranscendedMoves.SecondsFor(p, preview)) < 0.06f,
                "Transcended Move: it can't be cancelled, and shows while it lasts (" + took.ToString("0.00") + "s)");
        }

        // --- Around cover: every stretch of the jagged way is clear.
        {
            int bad = 0, runs = 0, bends = 0;
            for (int i = 0; i < 40; i++)
            {
                var st = State(Runner("p", Team.Player, -12 + i * 0.6f, -10), Dummy("e", Team.Enemy, 30, 30, 5000f));
                st.Terrain = ArenaTerrain();
                var sim = new BattleSimulation(st, 7, null, new BoxedPaths(), enemyAI: new ScriptAI()) { HoldVictory = true };
                var p = sim.GetUnit("p");
                var route = sim.TranscendedMoves.Plan(p, p.Position, new Vector3(12 - i * 0.6f, 0, 10), out _);
                if (route == null) { bad++; continue; }
                runs++; bends += route.Path.Count;
                for (int k = 1; k < route.Path.Count; k++)
                    if (route.Air ? sim.CoverBlocks(route.Path[k - 1] + Vector3.up * 0.9f, route.Path[k] + Vector3.up * 0.9f) : !sim.WalksStraight(p, route.Path[k - 1], route.Path[k], true)) bad++;
            }
            Check(bad == 0 && runs == 40, "Transcended Move: 40 ways across the arena, " + (bends / Mathf.Max(1, runs)) + " points each, " + bad + " stretches blocked");
        }

        // --- Up onto a ledge there is no walking to: straight there through the air, no orders until it is there; no recovery.
        {
            var sim = LedgeSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20, 20, 5000f));
            var p = sim.GetUnit("p");
            bool given = false; float asked = -1f, air = -1f, bend = 0f, drift = 0f; Vector3 to = new Vector3(0, 2, 8);
            var way = sim.TranscendedMoves.Plan(p, p.Position, to, out _);
            RunTo(sim, 5f, u =>
            {
                if (u.Id != "p") return null;
                if (!given) { given = true; return Transcend("p", new Vector3(0, 2, 8)); }
                if (asked < 0f) { asked = sim.Now; air = u.TranscendedFlight != null ? 1f : 0f; }
                return UnitCommand.Idle("p", 0.1f);
            }, () => { if (p.TranscendedFlight != null) bend = Mathf.Max(bend, Mathf.Abs(p.Position.y - 2f * p.Position.z / 8f)); else if (asked < 0f) drift = Mathf.Max(drift, p.Position.magnitude); });
            var up = Ev(sim, EventType.TranscendedFlight).Single(); var land = Ev(sim, EventType.Landed).Single();
            Check(Mathf.Abs(StrainOf(sim, "p") - 20f) < 0.01f && (p.Position - to).magnitude < 0.02f && air == 0f && Mathf.Abs(asked - land.SimTime) < 0.03f
                && Mathf.Abs(land.SimTime - up.SimTime - ((MoveInfo)up.Payload).SecondsFor(FlightSystem.Length(((MoveInfo)up.Payload).Path))) < 0.03f,
                "Transcended Move: up onto a 2m ledge through the air (" + ((MoveInfo)up.Payload).Path.Count + " points, up to " + bend.ToString("0.0") + "m off the diagonal), no orders until it lands at " + land.SimTime.ToString("0.00") + "s");
            Check(drift < 0.01f && Mathf.Abs(up.SimTime - sim.TranscendedMoves.WindupFor(way)) < 0.03f && Mathf.Abs(land.SimTime - sim.TranscendedMoves.SecondsFor(p, way)) < 0.06f && ((MoveInfo)up.Payload).Path.SequenceEqual(way.Path),
                "Transcended Move: stands on the ground (" + drift.ToString("0.00") + "m) until it has wound up at " + up.SimTime.ToString("0.00") + "s, then flies the way it was given");
        }

        // --- Walkable, but only the long way round by a ramp: through the air. A gentle ramp straight there is walked.
        {
            var sim = LedgeSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20, 20, 5000f));
            var p = sim.GetUnit("p");
            var flat = sim.TranscendedMoves.Plan(p, p.Position, new Vector3(0, 0, -12), out _);
            var over = sim.TranscendedMoves.Plan(p, p.Position, new Vector3(0, 0, 14), out _);   // behind the block, on the level: round it, on the ground
            var up = sim.TranscendedMoves.Plan(p, p.Position, new Vector3(0, 2, 8), out _);
            Check(!flat.Air && !over.Air && over.Path.All(q => q.y < 0.01f) && up.Air, "Transcended Move: on the level it stays on the ground, round a block too; only up a ledge does it fly");
        }

        // --- A Heavy impact during the windup breaks it off; a light one doesn't; after it, neither does.
        foreach (var hit in new[] { new { at = 0.5f, heavy = true, stops = true }, new { at = 0.5f, heavy = false, stops = false }, new { at = 2.2f, heavy = true, stops = false } })
        {
            var sim = DSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 30, 30, 5000f));
            bool struck = false; var tap = TestStrike(); tap.StunDuration = 0f;
            RunTo(sim, 5f, ThenIdle(Transcend("p", new Vector3(0, 0, 20))), () =>
            {
                if (struck || sim.Now < hit.at) return;
                struck = true;
                sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("e"), Definition = tap, TargetId = "p", IgnoreRange = true, Unerring = true, IgnoreCover = true, Heavy = hit.heavy }, 0f);
            });
            bool stopped = sim.GetUnit("p").Position.z < 10f;
            Check(struck && stopped == hit.stops && Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "p") == hit.stops && Ev(sim, EventType.Damage).Any(x => x.TargetId == "p"),
                "Transcended Move: a " + (hit.heavy ? "Heavy" : "light") + " hit " + hit.at + "s in " + (stopped ? "breaks it off" : "doesn't stop it") + " (z " + sim.GetUnit("p").Position.z.ToString("0.0") + ")");
        }

        // --- The same as it winds up to fly: on the ground until then, so a light hit doesn't knock it down. Shoved, it goes from where it stands by then.
        foreach (string hit in new[] { "heavy", "light", "moved", "rooted" })
        {
            var sim = LedgeSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20, 20, 5000f));
            bool struck = false; var tap = TestStrike(); tap.StunDuration = 0f;
            RunTo(sim, 5f, ThenIdle(Transcend("p", new Vector3(0, 2, 8))), () =>
            {
                var u = sim.GetUnit("p");
                if (struck || sim.Now < 0.5f) return;
                struck = true;
                if (hit == "moved") u.Position += new Vector3(1.5f, 0f, 0f);
                else if (hit == "rooted") sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.Immobilized, SourceId = "e", ExpiresAt = 10f, Flags = StatusFlags.Rooted }, sim.GetUnit("e"));
                else sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("e"), Definition = tap, TargetId = "p", IgnoreRange = true, Unerring = true, IgnoreCover = true, Heavy = hit == "heavy" }, 0f);
            });
            var q = sim.GetUnit("p"); bool there = (q.Position - new Vector3(0, 2, 8)).magnitude < 0.1f, goes = hit == "light" || hit == "moved";
            Check(struck && there == goes && Ev(sim, EventType.TranscendedFlight).Any() == goes && !Ev(sim, EventType.Fall).Any() && q.GetState<TranscendedMoveState>() == null && (goes || q.Position.magnitude < 0.1f),
                "Transcended Move, winding up to fly (" + hit + "): " + (there ? "still gets up there" : "stays on the ground") + " " + q.Position);
        }

        // --- Planned: its trail is the way without its deviations, through the air where it flies.
        foreach (bool ledge in new[] { false, true })
        {
            var u = Runner("p", Team.Player, 0, 0);
            var sim = ledge ? LedgeSim(u, Dummy("e", Team.Enemy, 20, 20, 5000f)) : DSim(u, Dummy("e", Team.Enemy, 30, 30, 5000f));
            var asked = new List<DecisionRequest> { RunToAsk(sim, "p", 1f) };
            var p = sim.GetUnit("p"); Vector3 to = ledge ? new Vector3(0, 2, 8) : new Vector3(0, 0, 24);
            var way = sim.TranscendedMoves.Plan(p, p.Position, to, out _);
            var trail = TacticsGame.Presentation.PlanTrail.From(sim.PredictPlan(new List<UnitCommand> { Transcend("p", to) }, asked), p, new[] { way });
            float bend = trail.Route.Max(x => Mathf.Abs(x.x));
            Check(way.Air == ledge && bend < 0.05f && (trail.Route.Last() - way.End).magnitude < 0.1f && trail.Flown.Count > 0 == ledge && way.Path.Count > way.Plain.Count,
                "Transcended Move" + (ledge ? " (flown)" : "") + ": planned, its trail goes " + trail.Route.Count + " points without its deviations (" + bend.ToString("0.00") + "m)");
        }

        // --- Too much strain: refused, nothing spent.
        {
            var u = Runner("p", Team.Player, 0, 0); u.Strain = u.MaxStrain - 15f;
            var sim = DSim(u, Dummy("e", Team.Enemy, 30, 30, 5000f)); string why;
            bool can = sim.TranscendedMoves.CanUse(sim.GetUnit("p"), out why);
            Check(!can && why == "too much strain", "Transcended Move: without 20 strain to spare it is refused (" + why + ")");
        }

        // --- Hit in the air: straight down, stunned until it lands, fall damage; no dodging up there.
        {
            var r = Runner("p", Team.Player, 0, 0); r.BaseDodge = 1f;
            var sim = LedgeSim(r, Dummy("e", Team.Enemy, 20, 20, 5000f));
            Vector3 at = Vector3.zero; bool struck = false; float dodge = 1f;
            RunTo(sim, 4f, ThenIdle(Transcend("p", new Vector3(0, 2, 8))), () =>
            {
                var u = sim.GetUnit("p");
                if (struck || u.TranscendedFlight == null || u.Position.z < 1.5f) return;
                struck = true; at = u.Position; dodge = u.EffectiveDodge();
                sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("e"), Definition = TestStrike(), TargetId = "p", IgnoreRange = true, IgnoreCover = true, Unerring = true }, 0f);
            });
            var q = sim.GetUnit("p"); Vector3 d = q.Position - at; d.y = 0f;
            Check(struck && dodge == 0f && d.magnitude < 0.9f /* a tick's flight, and a step to where it can stand */ && q.Position.y < 0.01f && !Ev(sim, EventType.Landed).Any() && Ev(sim, EventType.Fall).Any() && q.GetState<TranscendedMoveState>() == null && !q.HasStatus(TranscendedMoveSystem.Status),
                "Transcended Move: hit in mid-air (no dodge there) it falls straight down (" + at + " > " + q.Position + ")");
        }

        // --- An ability queued behind one that flies starts as it lands.
        {
            var r = Runner("p", Team.Player, 0, 0);
            var guard = Fake.Make<ActionDefinition>(); guard.Id = "test_self"; guard.BehaviorId = "self_buff"; guard.Targeting = TargetType.Self; guard.Windup = 0.1f; guard.Recovery = 0.1f;
            r.Actions.Add(guard);
            var sim = LedgeSim(r, Dummy("e", Team.Enemy, 20, 20, 5000f));
            sim.SubmitCommand(Transcend("p", new Vector3(0, 2, 8)));
            sim.SubmitCommand(UnitCommand.UseAction("p", guard, "p"));
            RunTo(sim, 5f, u => UnitCommand.Idle(u.Id, 0.1f));
            float land = Ev(sim, EventType.Landed).Single().SimTime, used = Ev(sim, EventType.ActionStarted).Last(x => x.ActorId == "p" && ((ActionStartedInfo)x.Payload).ActionId == "test_self").SimTime;
            Check(Mathf.Abs(used - land) < 0.04f, "Transcended Move: an ability queued behind it starts " + (used - land).ToString("0.00") + "s after the landing");
        }

        // --- A melee order on an enemy up on a ledge flies at it and strikes; one that can be walked to is walked to.
        foreach (bool high in new[] { true, false })
        {
            var r = Runner("p", Team.Player, 0, 0);
            var e = Dummy("e", Team.Enemy, 0, high ? 7 : -7, 5000f); e.BaseDodge = 0f;
            var sim = LedgeSim(r, e);
            RunTo(sim, 5f, ThenIdle(UnitCommand.UseActionWhenInRange("p", r.Actions[0], "e")));
            var start = Ev(sim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == "p" && ((ActionStartedInfo)x.Payload).ActionId == "test_strike");
            var land = Ev(sim, EventType.Landed).FirstOrDefault();
            Check(Ev(sim, EventType.Damage).Any(x => x.TargetId == "e") && Ev(sim, EventType.TranscendedFlight).Any() == high && (!high || start.SimTime <= land.SimTime + 0.03f),
                "Transcended Move: a melee order on an enemy " + (high ? "on a ledge flies at it and strikes (" + start.SimTime.ToString("0.00") + ", there at " + land.SimTime.ToString("0.00") + ")" : "on the level walks"));
        }

        // --- At a flying enemy: it stands on the ground until it has wound up (a Heavy impact breaks that off, a light one doesn't),
        //     then flies at where the enemy is by then and strikes.
        foreach (string hit in new[] { "none", "light", "heavy" })
        {
            var flyer = Made("e", Team.Enemy, 0f, 10f, 5000f, d => { d.Flies = true; d.FlightHeight = 6f; }); flyer.BaseDodge = 0f;
            var sim = DSim(Runner("p", Team.Player, 0, 0), flyer);
            var p = sim.GetUnit("p"); var e = sim.GetUnit("e");
            var tap = TestStrike(); tap.StunDuration = 0f;
            bool given = false, struck = false, lifted = false; float drift = 0f; Vector3 wasAt = e.Position;
            RunTo(sim, 5f, u =>
            {
                if (u.Id == "e") return sim.Now < 0.3f ? UnitCommand.MoveTo("e", new Vector3(4f, 0f, 10f)) : UnitCommand.Idle("e", 0.1f);
                if (!given) { given = true; return UnitCommand.UseActionWhenInRange("p", u.Actions[0], "e"); }
                return UnitCommand.Idle(u.Id, 0.1f);
            }, () =>
            {
                if (p.TranscendedFlight == null && !lifted) drift = Mathf.Max(drift, p.Position.magnitude);
                lifted |= p.TranscendedFlight != null;
                if (struck || hit == "none" || sim.Now < 0.6f) return;
                struck = true;
                sim.ScheduleStrike(new AttackEffect { Source = e, Definition = tap, TargetId = "p", IgnoreRange = true, Unerring = true, IgnoreCover = true, Heavy = hit == "heavy" }, 0f);
            });
            var off = Ev(sim, EventType.TranscendedFlight).FirstOrDefault(x => x.ActorId == "p");
            bool hurt = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e");
            if (hit == "heavy") Check(!lifted && !hurt && Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "p"), "Transcended Move at a flyer: a Heavy hit as it stands winding up breaks it off");
            else Check(drift < 0.01f && lifted && off.SimTime > 1.4f && hurt && e.Position.x > 2f && Ev(sim, EventType.Fall).Count(x => x.TargetId == "p" || x.ActorId == "p") == 0,
                "Transcended Move at a flyer" + (hit == "light" ? ", hit lightly meanwhile" : "") + ": stands (" + drift.ToString("0.00") + "m) until " + off.SimTime.ToString("0.00") + "s, then flies at it where it is by then and strikes");
        }

        // --- An enemy that could walk rushes its prey only with two others already on it; one that can't walk there goes alone.
        foreach (int others in new[] { 0, 1, 2 })
            foreach (bool ledge in new[] { false, true })
            {
                if (ledge && others > 0) continue;
                var units = new List<Unit> { Dummy("p", Team.Player, 0, ledge ? 7 : -16, 5000f), Runner("v", Team.Enemy, 0, 0) };
                for (int i = 0; i < others; i++) { var o = Runner("o" + i, Team.Enemy, 18 - 36 * i, -16); o.Definition = Fake.Make<UnitDefinition>(); o.Definition.CannotTranscendMove = true; units.Add(o); }
                var sim = LedgeSim(units.ToArray());
                RunTo(sim, 2.5f, u => u.Id == "p" || (u.Id == "v" && sim.Now < 0.25f) ? UnitCommand.Idle(u.Id, 0.3f) : UnitCommand.UseActionWhenInRange(u.Id, u.Actions[0], "p"));
                bool went = Mathf.Abs(StrainOf(sim, "v") - 20f) < 0.01f;
                Check(went == (ledge || others == 2), "Transcended Move: an enemy " + (ledge ? "that can't walk to its prey" : "with " + others + " others on its prey") + (went ? " uses one" : " walks") + " at it");
            }

        // --- An enemy in the air on one is gone after once it lands.
        {
            var sim = LedgeSim(Runner("p", Team.Player, 0, 0), Runner("e", Team.Enemy, 8, 0));
            bool ordered = false, up = false;
            RunTo(sim, 7f, u =>
            {
                if (u.Id == "e") { if (up) return null; up = true; return Transcend("e", new Vector3(3, 2, 8)); }
                if (!ordered && sim.GetUnit("e").TranscendedFlight != null) { ordered = true; return UnitCommand.UseActionWhenInRange("p", u.Actions[0], "e"); }
                return UnitCommand.Idle(u.Id, 0.05f);
            });
            float land = Ev(sim, EventType.Landed).First(x => x.ActorId == "e").SimTime;
            var after = Ev(sim, EventType.TranscendedFlight).FirstOrDefault(x => x.ActorId == "p");
            Check(ordered && after.ActorId == "p" && after.SimTime >= land - 0.02f && Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"), "Transcended Move: an enemy in the air is gone after once it lands (" + after.SimTime.ToString("0.00") + ", landed " + land.ToString("0.00") + ")");
        }

        // --- Void Move: 15 more strain; VOIDED from the end of the windup until it is there, on the ground and in the air.
        foreach (bool ledge in new[] { false, true })
        {
            var g = Grow(x => x.Traits.Add(Trait(EtchingCombat.VoidMove, new BehaviorParam("strain", 15f))));
            var u = Grown("p", 0f, 0f, g, TestStrike()); u.Strain = 0f;
            var sim = LedgeSim(u, Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var p = sim.GetUnit("p"); float from = -1f, until = -1f;
            Vector3 to = ledge ? new Vector3(0, 2, 10) : new Vector3(0, 0, -20);
            float winds = sim.TranscendedMoves.WindupFor(sim.TranscendedMoves.Plan(p, p.Position, to, out _));
            RunTo(sim, 6f, ThenIdle(Transcend("p", to)), () => { if (!sim.IsVoided(p)) return; if (from < 0f) from = sim.Now; until = sim.Now; });
            float end = (ledge ? Ev(sim, EventType.Landed) : Ev(sim, EventType.MoveEnded)).First(x => x.ActorId == "p").SimTime;
            Check(Mathf.Abs(StrainOf(sim, "p") - 35f) < 0.01f && Mathf.Abs(from - winds) < 0.06f && Mathf.Abs(until - end) < 0.06f && !sim.IsVoided(p),
                "Void Move: 35 strain, VOIDED from " + from.ToString("0.00") + "s until it " + (ledge ? "lands" : "arrives") + " at " + end.ToString("0.00") + "s");
        }

        TranscendedMoveBattles(24);
    }

    /// <summary>Whole battles on the raised arena between AI sides: nobody gets stuck, and Transcended Moves are used, not spammed.</summary>
    static void TranscendedMoveBattles(int count)
    {
        var results = new List<int[]>();
        for (int seed = 0; seed < count; seed++)
        {
            var defs = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Melee, enemies.Sniper, enemies.Assassin, squad.Sharpshooter, squad.Melee };
            var st = new BattleState { Terrain = ArenaTerrain() };
            for (int i = 0; i < defs.Length; i++) st.Units.Add(U(defs[i], (i < 4 ? "P_" : "E_") + i, i < 4 ? Team.Player : Team.Enemy, -6 + 4 * (i % 4), i < 4 ? -10 : 10));
            var sim = new BattleSimulation(st, 400 + seed, null, new BoxedPaths());
            var players = new AIRouter();
            Run(sim, u => players.Decide(sim, u), 3000);
            int flown = Ev(sim, EventType.TranscendedFlight).Count(), run = Ev(sim, EventType.MoveStarted).Count(x => ((MoveInfo)x.Payload).Ramp.Boost > 1f && ((MoveInfo)x.Payload).RampElapsed == 0f);
            results.Add(new[] { sim.Outcome == BattleOutcome.InProgress ? 1 : 0, flown, run, flown - Ev(sim, EventType.Landed).Count(),
                Ev(sim, EventType.ActionStarted).Count(x => ((ActionStartedInfo)x.Payload).ActionId != "idle" && ((ActionStartedInfo)x.Payload).ActionId != "wait") });
        }
        int Sum(int i) { return results.Sum(r => r[i]); }
        Check(Sum(0) == 0 && Sum(1) + Sum(2) > 0 && Sum(1) + Sum(2) < Sum(4) / 4, "Transcended Move: " + count + " AI battles: " + Sum(0) + " unfinished, " + Sum(1) + " flown (" + Sum(3) + " cut short), " + Sum(2) + " run, of " + Sum(4) + " abilities");
    }
}
