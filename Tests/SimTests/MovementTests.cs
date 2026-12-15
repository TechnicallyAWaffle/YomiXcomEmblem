using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>
    /// Round MV: walks build up speed (BattleRules.MoveRampStartShare over MoveRampSeconds, again for every walk ordered), and
    /// a player unit walking into danger stops once its reaction time is up (Transcend Move: at once; Void Move: never).
    /// </summary>
    static void MovementTests()
    {
        Console.WriteLine("\nRound MV: walks building up speed, player units stopping for danger, Transcend Move and Void Move");

        // --- The ramp itself: 25% of the speed, all of it after 0.75s; SecondsToCover undoes Distance.
        {
            var ramp = new WalkRamp { StartShare = 0.25f, Seconds = 0.75f };
            float d = ramp.Distance(4f, 0.75f), later = ramp.Distance(4f, 2f);
            bool shape = Mathf.Abs(d - 4f * 0.75f * 0.625f) < 1e-4f && Mathf.Abs(later - d - 4f * 1.25f) < 1e-4f
                         && Mathf.Abs(ramp.Distance(4f, 0.01f) / 0.01f - 1f) < 0.05f;   // starts at 1 m/s
            bool inverse = new[] { 0.2f, 1f, 2.5f, 10f }.All(len => new[] { 0f, 0.3f, 1f }.All(from =>
                Mathf.Abs(ramp.Covered(4f, from, from + ramp.SecondsToCover(4f, from, len)) - len) < 1e-3f));
            bool none = Mathf.Abs(new WalkRamp { StartShare = 1f, Seconds = 0.75f }.SecondsToCover(4f, 0f, 8f) - 2f) < 1e-4f;
            Check(shape && inverse && none, "WalkRamp: 1 m/s rising to 4 m/s over 0.75s (" + d.ToString("0.00") + "m by then); SecondsToCover undoes it");
        }

        // --- A walk: where it is matches the ramp; a speed change goes on with it; the next walk ordered starts it again.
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
            RunTo(sim, 0.5f, decide);
            float at = pu.Position.z, want = sim.MoveRamp.Distance(speed, 0.5f);
            var first = (MoveInfo)Ev(sim, EventType.MoveStarted).First(x => x.ActorId == "p").Payload;
            Check(Mathf.Abs(at - want) < 0.05f && first.RampElapsed == 0f && Mathf.Abs(first.DistanceAt(0.5f) - want) < 1e-4f,
                "Ramp: 0.5s into a walk it is " + at.ToString("0.00") + "m along (" + want.ToString("0.00") + "m at " + speed.ToString("0.0") + " m/s building up), as the views play it");

            sim.ApplyStatus(pu, new StatusEffect { Id = "slowed_test", SourceId = "p", ExpiresAt = 1f, Modifiers = new List<Modifier> { Modifier.Mult(StatId.MoveSpeed, 0.5f) } }, pu);
            var resent = (MoveInfo)Ev(sim, EventType.MoveStarted).Last(x => x.ActorId == "p").Payload;
            Check(Mathf.Abs(resent.RampElapsed - 0.5f) < 1e-3f && Mathf.Abs(resent.Speed - speed * 0.5f) < 1e-3f,
                "Ramp: slowed mid-walk, the rest is sent at the new speed, still " + resent.RampElapsed.ToString("0.00") + "s into the build-up");

            RunTo(sim, 8f, decide);
            var starts = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "p").ToList();
            var back = starts.Select(x => (MoveInfo)x.Payload).LastOrDefault(m => m.Path[m.Path.Count - 1].z < 0.1f);
            Check(back.Path != null && back.RampElapsed == 0f && Mathf.Abs(pu.Position.z) < 0.05f,
                "Ramp: the next walk ordered (from its plan) builds up from the start again");
        }

        // --- An AI's walk in legs keeps its build-up from leg to leg; turning back starts it again; the player's don't carry it.
        {
            var e = Dummy("e", Team.Enemy, 0f, 0f);
            var p = Dummy("p", Team.Player, 0f, -20f);
            var sim = DSim(p, e);
            var legs = new[] { new Vector3(3f, 0f, 0f), new Vector3(6f, 0f, 0.5f), new Vector3(2f, 0f, 0.5f) };   // on, on (a slight turn), back
            int leg = 0; bool queued = false;
            RunTo(sim, 8f, u =>
            {
                if (u.Id == "e") return leg < legs.Length ? UnitCommand.MoveTo("e", legs[leg++]) : UnitCommand.Idle("e", 0.2f);
                if (queued) return UnitCommand.Idle(u.Id, 0.2f);
                queued = true;
                sim.SubmitCommand(UnitCommand.MoveTo("p", new Vector3(0f, 0f, -17f)));
                return UnitCommand.MoveTo("p", new Vector3(0f, 0f, -14f));   // straight on, but ordered by the player
            });
            var es = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "e").Select(x => new { t = x.SimTime, m = (MoveInfo)x.Payload }).ToList();
            var ps = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "p").Select(x => (MoveInfo)x.Payload).ToList();
            bool carried = es.Count == 3 && Mathf.Abs(es[1].m.RampElapsed - (es[1].t - es[0].t)) < 1e-3f && es[1].m.RampElapsed > 0.5f;
            bool turned = es.Count == 3 && es[2].m.RampElapsed == 0f;
            bool player = ps.Count == 2 && ps[1].RampElapsed == 0f;
            Check(carried && turned && player, "Momentum: the AI's next leg the same way goes on building up ("
                + (es.Count > 1 ? es[1].m.RampElapsed.ToString("0.00") : "-") + "s in); turning back starts again; the player's next walk always starts again");
        }

        // --- A player unit walking into an enemy's circle stops once its reaction time is up, its plan dropped, ready for orders.
        Func<UnitGrowth, bool, BattleSimulation> crossing = (growth, transcend) =>
        {
            var zone = ZoneAttack(3f, 4f);
            var e = Dummy("e", Team.Enemy, 0f, -15f, 5000f); e.Actions.Add(zone);
            var p = Grown("p", -8f, 0f, growth, TestStrike());
            p.Strain = 0f;
            var sim = DSim(p, e);
            bool cast = false, ordered = false;
            RunTo(sim, 4.5f, u =>
            {
                if (u.Id == "e") { if (cast) return UnitCommand.Idle("e", 0.2f); cast = true; return UnitCommand.UseActionAt("e", zone, Vector3.zero); }
                if (ordered) return UnitCommand.Idle(u.Id, 0.1f);
                ordered = true;
                var walk = UnitCommand.MoveTo("p", new Vector3(8f, 0f, 0f));
                sim.SubmitCommand(transcend ? walk.Transcended() : walk);
                return UnitCommand.MoveTo("p", new Vector3(8f, 0f, 4f));   // queued: dropped if the walk stops for danger
            });
            return sim;
        };
        Func<BattleSimulation, float> entered = sim =>
        {
            var p = sim.GetUnit("p");
            var walk = (MoveInfo)Ev(sim, EventType.MoveStarted).First(x => x.ActorId == "p").Payload;
            float t0 = Ev(sim, EventType.MoveStarted).First(x => x.ActorId == "p").SimTime;
            return t0 + walk.SecondsFor(8f - 3f - p.BodyRadius);   // from x -8 to the circle's edge (3m + its body)
        };
        Func<BattleSimulation, float> stoppedAt = sim =>
        {
            var end = FirstEv(sim, EventType.MoveEnded, x => x.ActorId == "p");
            return end != null ? end.Value.SimTime : -1f;
        };

        {
            var sim = crossing(new UnitGrowth(), false);
            var p = sim.GetUnit("p");
            float inAt = entered(sim), stop = stoppedAt(sim), late = stop - inAt;
            int walks = Ev(sim, EventType.MoveStarted).Count(x => x.ActorId == "p");
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "p");
            // It looks every 0.2s while it walks, and reacts 0.5-1.5 x its 0.25s Reaction Speed after it sees the circle.
            Check(stop > 0f && late >= 0.125f - 0.03f && late <= 0.375f + 0.2f + 0.03f && p.Position.x < 0f && walks == 1,
                "Danger: walking into the circle at " + inAt.ToString("0.00") + "s, it stops " + late.ToString("0.00") + "s later at x " + p.Position.x.ToString("0.0")
                + ", its queued walk dropped (" + walks + " walk)" + (hit ? ", hit where it stood" : ""));
            bool decided = Ev(sim, EventType.UnitReady).Any(x => x.ActorId == "p" && Mathf.Abs(x.SimTime - stop) < 1e-3f);
            Check(decided && Mathf.Abs(sim.ReactionSecondsOf(p) - 0.25f) < 1e-4f, "Danger: once stopped it is ready for the player's orders; its reaction time is its Reaction Speed (0.25s)");
        }

        // --- Transcend Move: a Transcended walk reacts at once (reaction time 0), and still walks twice as fast.
        {
            var g = Grow(x => x.Traits.Add(Trait(EtchingCombat.TranscendMove, new BehaviorParam("speed", 1f))));
            var sim = crossing(g, true);
            var p = sim.GetUnit("p");
            var walk = (MoveInfo)Ev(sim, EventType.MoveStarted).First(x => x.ActorId == "p").Payload;
            float inAt = entered(sim), stop = stoppedAt(sim), late = stop - inAt;
            Check(stop > 0f && late >= -0.03f && late <= 0.2f + 0.03f && Mathf.Abs(walk.Speed - 2f * p.EffectiveMoveSpeed()) < 0.05f && Ev(sim, EventType.MoveStarted).Count(x => x.ActorId == "p") == 1,
                "Transcend Move: twice as fast (" + walk.Speed.ToString("0.0") + " m/s), it stops at its first look inside the circle (" + late.ToString("0.00") + "s after entering), no reaction time");
        }

        // --- Void Move: VOIDED on its Transcended walk, it doesn't look out for danger: it walks straight through.
        {
            var g = Grow(x => x.Traits.Add(Trait(EtchingCombat.VoidMove, new BehaviorParam("strain_per_second", 5f))));
            var sim = crossing(g, true);
            var p = sim.GetUnit("p");
            var ends = Ev(sim, EventType.MoveEnded).Where(x => x.ActorId == "p").ToList();
            var first = ends.Count > 0 ? ((MoveEndedInfo)ends[0].Payload).Position : Vector3.zero;
            Check(ends.Count >= 1 && first.x > 7.9f && !Ev(sim, EventType.Damage).Any(x => x.TargetId == "p"),
                "Void Move: VOIDED, it walks right through the circle to x " + first.x.ToString("0.0") + " without stopping, unharmed");
        }

        // --- An enemy winding up an attack on a walking player unit: it rolls its reaction the moment the windup starts (no
        //     waiting for its next look), and stops when that is up; with Transcend Move, at once.
        Func<UnitGrowth, bool, bool, BattleSimulation> aimedAtAs = (growth, transcend, noReaction) =>
        {
            var shot = TestStrike(2f, 30f); shot.Id = "aimed_shot"; shot.IsRanged = true; shot.NoWalkReaction = noReaction;
            var e = Dummy("e", Team.Enemy, 0f, -10f, 5000f); e.Actions.Add(shot);
            var p = Grown("p", -8f, 0f, growth, TestStrike()); p.Strain = 0f;
            var sim = DSim(p, e);
            bool fired = false, ordered = false;
            RunTo(sim, 3f, u =>
            {
                if (u.Id == "e") { if (fired || sim.Now < 0.61f) return UnitCommand.Idle("e", 0.05f); fired = true; return UnitCommand.UseAction("e", shot, "p"); }
                if (ordered) return UnitCommand.Idle(u.Id, 0.1f);
                ordered = true;
                var walk = UnitCommand.MoveTo("p", new Vector3(8f, 0f, 0f));
                return transcend ? walk.Transcended() : walk;
            });
            return sim;
        };
        Func<UnitGrowth, bool, BattleSimulation> aimedAt = (growth, transcend) => aimedAtAs(growth, transcend, false);
        Func<BattleSimulation, float> aimDelay = sim =>
        {
            var start = FirstEv(sim, EventType.ActionStarted, x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "aimed_shot");
            float stop = stoppedAt(sim);
            return start != null && stop > 0f ? stop - start.Value.SimTime : -1f;
        };
        {
            var sim = aimedAt(new UnitGrowth(), false);
            float late = aimDelay(sim);
            Check(late >= 0.125f - 0.03f && late <= 0.375f + 0.03f && sim.GetUnit("p").Position.x < 7f,
                "Aimed at: a windup on the walking unit has it react " + late.ToString("0.00") + "s after the windup starts (0.5-1.5 x 0.25s, rolled at once)");

            // The views are told (the camera films the reaction window): who stopped, for whom, from when, and where it lands.
            var start = FirstEv(sim, EventType.ActionStarted, x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "aimed_shot");
            var reacted = Ev(sim, EventType.DangerReaction).ToList();
            bool told = reacted.Count == 1 && start != null && reacted[0].ActorId == "p" && reacted[0].TargetId == "e";
            var info = told ? (DangerReactionInfo)reacted[0].Payload : default(DangerReactionInfo);
            Check(told && Mathf.Abs(info.NoticedAt - start.Value.SimTime) < 1e-4f && !info.Area && info.ActionId == "aimed_shot"
                && Mathf.Abs(reacted[0].SimTime - (start.Value.SimTime + late)) < 1e-4f,
                "Aimed at: the stop is a DangerReaction (p, for e's aimed_shot, not an area), its window from the windup's start");
        }
        {
            // An attack marked NoWalkReaction (one that comes again and again, the Wraith's rend) doesn't stop the walk.
            var sim = aimedAtAs(new UnitGrowth(), false, true);
            bool started = FirstEv(sim, EventType.ActionStarted, x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "aimed_shot") != null;
            var end = FirstEv(sim, EventType.MoveEnded, x => x.ActorId == "p");
            var landed = FirstEv(sim, EventType.ActionResolved, x => x.ActorId == "e");
            Check(started && end != null && landed != null && end.Value.SimTime >= landed.Value.SimTime - 1e-4f && !Ev(sim, EventType.DangerReaction).Any(),
                "Aimed at: a windup marked NoWalkReaction doesn't stop the walk (it walks on till the attack lands)");
        }
        {
            var g = Grow(x => x.Traits.Add(Trait(EtchingCombat.TranscendMove, new BehaviorParam("speed", 1f))));
            var sim = aimedAt(g, true);
            float late = aimDelay(sim);
            Check(late >= 0f && late <= 0.03f, "Aimed at: on a Transcend Move walk it stops as the windup starts (" + late.ToString("0.00") + "s)");
        }

        // --- An ordinary (not Transcended) walk with Void Move does stop: only its Transcend keeps it from reacting.
        {
            var g = Grow(x => x.Traits.Add(Trait(EtchingCombat.VoidMove, new BehaviorParam("strain_per_second", 5f))));
            var sim = crossing(g, false);
            float stop = stoppedAt(sim);
            Check(stop > 0f && sim.GetUnit("p").Position.x < 0f, "Void Move: a walk not Transcended stops for danger as usual");
        }
    }
}
