using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>RunTo, calling 'each' between every short stretch (to change the world mid-action).</summary>
    static void RunTo(BattleSimulation sim, float until, Func<Unit, UnitCommand> decide, Action each)
    {
        sim.EnemyAI = new ScriptAI { F = decide };
        for (int i = 0; i < 20000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            each();
            var seg = sim.RunUntilDecision(Mathf.Min(0.05f, until - sim.Now + 0.001f));
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                var u = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(u.Id, 0); continue; }
                if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(u)); continue; }
                sim.SubmitCommand(decide(u) ?? UnitCommand.Wait(u.Id, 0.2f));
            }
        }
    }

    static void RoundAVTests()
    {
        Console.WriteLine("\nRound AV: hits land on arrival, dashes follow their target, Maddened Makina, Stride's ring");

        // --- A dash's hit lands when the dasher gets there, not as it sets off.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var f = sim.GetUnit("f");
            RunTo(sim, 1.2f, ThenIdle(UnitCommand.UseAction("f", A(f, "phantom_strike"), "e")));
            float resolved = EvAF(sim, EventType.ActionResolved).Where(x => x.ActorId == "f" && ((ActionResolvedInfo)x.Payload).ActionId == "phantom_strike").Select(x => x.SimTime).FirstOrDefault();
            var hit = EvAF(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "phantom_strike");
            var miss = EvAF(sim, EventType.Miss).FirstOrDefault(x => x.TargetId == "e");
            float landed = hit.Type == EventType.Damage ? hit.SimTime : miss.SimTime;
            Check(resolved > 0f && Mathf.Abs(landed - resolved - BattleSimulation.DashDuration) < 0.03f,
                "Phantom Strike: the hit lands as the dash arrives (" + (landed - resolved).ToString("0.00") + "s after it sets off)");
        }
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 9f, 5000f));
            RunTo(sim, 1.6f, ThenIdle(UnitCommand.UseActionAt("s", A(sim.GetUnit("s"), "termouls_monolith"), new Vector3(0, 0, 8f))));
            var m = Makina(sim, "The Monolith");
            var fall = EvAF(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == m.Id && ((DashInfo)x.Payload).Fall);
            float lands = fall.SimTime + ((DashInfo)fall.Payload).Duration;
            var hit = EvAF(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "crash_down");
            var fx = EvAF(sim, EventType.AbilityFx).FirstOrDefault(x => x.ActorId == m.Id && ((FxInfo)x.Payload).Kind == "crash");
            Check(hit.Type == EventType.Damage && Mathf.Abs(hit.SimTime - lands) < 0.03f && fx.Type == EventType.AbilityFx && Mathf.Abs(fx.SimTime - lands) < 0.03f,
                "Crash Down: the damage and the shockwave come as The Monolith lands (" + (hit.SimTime - fall.SimTime).ToString("0.00") + "s into its fall)");
        }

        // --- A dash at a unit follows it: the target moves during the dash, the dasher still ends beside it and strikes.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            var ps = A(f, "phantom_strike");
            float resolveAt = -1f;
            RunTo(sim, 2f, u =>
            {
                if (u.Id == "f" && resolveAt < 0f) { resolveAt = 0f; return UnitCommand.UseAction("f", ps, "e"); }
                return UnitCommand.Idle(u.Id, 0.1f);
            }, () =>
            {
                // As soon as the dash is under way, the target steps 3m to the side.
                if (sim.IsGliding(f) && e.Position.x < 1f) e.Position = e.Position + new Vector3(3f, 0f, 0f);
            });
            var hit = EvAF(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "phantom_strike");
            var outOfRange = EvAF(sim, EventType.Miss).Any(x => x.TargetId == "e" && ((MissInfo)x.Payload).Reason == "out_of_range");
            Check(e.Position.x > 2f && FlatD(f.Position, e.Position) < 1.6f && !outOfRange,
                "Phantom Strike: its dash follows the target 3m aside and ends beside it (" + FlatD(f.Position, e.Position).ToString("0.0") + "m off" + (hit ? ", hit" : ", missed on the roll") + ")");
        }

        // --- A Maddened Makina uses its main ability on the nearest enemy, as its basic attack.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 9f, 5000f), Dummy("far", Team.Enemy, 0, 30f, 5000f));
            RunTo(sim, 1.6f, ThenIdle(UnitCommand.UseActionAt("s", A(sim.GetUnit("s"), "termouls_monolith"), new Vector3(0, 0, 8f))));
            var m = Makina(sim, "The Monolith");
            Check(m != null && MaddenedAI.MainAbility(m) != null && MaddenedAI.MainAbility(m).Id == "crash_down", "Madness: The Monolith's main ability is Crash Down");
            sim.ApplyStatus(m, new StatusEffect { Id = StatusIds.Madness, SourceId = "s", ExpiresAt = sim.Now + 6f, Flags = StatusFlags.Maddened }, sim.GetUnit("s"));
            float t0 = sim.Now;
            RunTo(sim, sim.Now + 3.5f, u => UnitCommand.Idle(u.Id, 0.2f));   // the player only ever waits
            var used = EvAF(sim, EventType.ActionStarted).Where(x => x.ActorId == m.Id && x.SimTime > t0 && ((ActionStartedInfo)x.Payload).ActionId == "crash_down").ToList();
            bool atNearest = used.Count > 0 && FlatD(((ActionStartedInfo)used[0].Payload).TargetPos, sim.GetUnit("e").Position) < 1.5f;
            Check(used.Count > 0 && atNearest, "Madness: The Monolith crashes down on its own, at the nearest enemy (" + used.Count + " uses)");
            var hedronProbe = A(sim.GetUnit("s"), "karraerms_hedron").SummonUnit;
            var stell = A(sim.GetUnit("s"), "schalys_convextion").SummonUnit;
            var hu = Unit.FromDefinition(hedronProbe, "h", Team.Player, Vector3.zero);
            var su = Unit.FromDefinition(stell, "st", Team.Player, Vector3.zero);
            Check(MaddenedAI.MainAbility(hu).Id == "massacre" && MaddenedAI.MainAbility(su).Id == "outburst", "Madness: The Hedron's is Massacre; The Stellation's, its only active one, Outburst");
        }

        // --- Stride In Unison takes along the allies within its radius (the aiming ring's size).
        {
            var probe = U(squad.Strategist, "x", Team.Player, 0, 0);
            var stride = A(probe, "stride_in_unison");
            Check(Mathf.Abs(ActionBehaviors.Get(stride.BehaviorId).GatherRadius(probe, stride) - 5f) < 0.01f && ActionBehaviors.Get("basic_attack").GatherRadius(probe, stride) == 0f,
                "Stride In Unison: its take-along ring is 5m; other abilities have none");
        }
    }
}
