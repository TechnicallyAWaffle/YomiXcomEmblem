using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBZTests()
    {
        Console.WriteLine("\nRound BZ: area radius follows range multipliers; dodges only against attacks that would hit");

        // --- An area grows with its ability's reach: Multiply modifiers on Range also scale AreaRadius; flat range doesn't.
        {
            var trap = Ability("trap", "area_attack", TargetType.Position, 12f);
            trap.Shape = AreaShape.Circle; trap.AreaRadius = 4f;
            var other = Ability("other", "area_attack", TargetType.Position, 12f);
            other.Shape = AreaShape.Circle; other.AreaRadius = 4f;
            var p = Made("p", Team.Player, 0, 0, 100f, null, trap, other);
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 30));
            p = sim.GetUnit("p");
            float before = p.ActionStat(trap, ActionStat.AreaRadius);
            sim.ApplyStatus(p, new StatusEffect
            {
                Id = "ascension_test", SourceId = "p", ExpiresAt = sim.Now + 5f,
                ActionModifiers = new List<ActionModifier> { new ActionModifier(null, ActionStat.Range, ModOp.Multiply, 1.5f), new ActionModifier("trap", ActionStat.Range, ModOp.Add, 3f) },
            }, p);
            float after = p.ActionStat(trap, ActionStat.AreaRadius), range = p.ActionStat(trap, ActionStat.Range);
            Check(Mathf.Approximately(before, 4f) && Mathf.Approximately(after, 6f) && Mathf.Approximately(range, 22.5f),
                  "Range x1.5 (+3m) widens a 4m circle to 6m (was " + before + ", now " + after + ", range " + range + ")");
            sim.RemoveStatus(p, "ascension_test");
            Check(Mathf.Approximately(p.ActionStat(trap, ActionStat.AreaRadius), 4f), "the radius goes back with the status");
        }

        // --- Dodges: a sure miss is never dodged; a sure hit is (dodge chance 1).
        {
            Func<float, BattleSimulation> fight = accuracy =>
            {
                var strike = TestStrike(0.5f, 2f); strike.BaseAccuracy = accuracy;
                var e = Dummy("e", Team.Enemy, 0, 1.5f); e.BaseDodge = 1f;
                var sim = DSim(Made("p", Team.Player, 0, 0, 100f, null, strike), e);
                RunTo(sim, 1.2f, ThenIdle(UnitCommand.UseAction("p", strike, "e")));
                return sim;
            };
            var hits = fight(1f);
            var misses = fight(0f);
            int dodgedHit = Ev(hits, EventType.Dodge).Count(x => x.TargetId == "e");
            int dodgedMiss = Ev(misses, EventType.Dodge).Count(x => x.TargetId == "e");
            bool missed = Ev(misses, EventType.Miss).Any(x => x.TargetId == "e" && ((MissInfo)x.Payload).Reason == "miss");
            Check(dodgedHit > 0, "a strike that would hit is dodged (" + dodgedHit + " dodge)");
            Check(dodgedMiss == 0 && missed, "a strike that would miss is not dodged, and misses (" + dodgedMiss + " dodges, missed " + missed + ")");
        }
    }
}
