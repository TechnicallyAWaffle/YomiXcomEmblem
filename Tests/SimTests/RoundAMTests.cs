using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundAMTests()
    {
        Console.WriteLine("\nRound AM: windups carry their user's real range and radius (what the view telegraphs)");

        var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
        Func<string, Unit> etched = actionId =>
        {
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = "etching_of_complexity", ActionId = actionId } } };
            return Unit.FromDefinition(squad.Paradigm, "p", Team.Player, Vector3.zero, null, Progression.Growth(member, config, squad.Paradigm));
        };

        // --- Temporal Misalignment with +50% radius: the windup's telegraph and the dome are the same size.
        {
            var sim = DSim(etched("chronosphere"), Dummy("e", Team.Enemy, 0, 6));
            var p = sim.GetUnit("p"); var chrono = A(p, "chronosphere");
            RunTo(sim, 1.5f, Script(UnitCommand.UseAction("p", chrono, "p")));
            var start = EvAF(sim, EventType.ActionStarted).First(x => x.ActorId == "p" && ((ActionStartedInfo)x.Payload).ActionId == "chronosphere");
            var info = (ActionStartedInfo)start.Payload;
            var dome = EvAF(sim, EventType.AuraStarted).Select(x => (AuraInfo)x.Payload).FirstOrDefault(a => a.ActionId == "chronosphere");
            Check(Mathf.Abs(info.Radius - chrono.AreaRadius * 1.5f) < 0.01f && Mathf.Abs(dome.Radius - info.Radius) < 0.01f,
                "Temporal Misalignment, +50% radius: the windup reports " + info.Radius.ToString("0.0") + "m, the dome is " + dome.Radius.ToString("0.0") + "m (its own number: " + chrono.AreaRadius + "m)");
        }

        // --- A ranged ability with +50% range: the start event carries the longer range.
        {
            var p0 = U(squad.Paradigm, "x", Team.Player, 0, 0);
            var shot = p0.Actions.First(a => a != null && a.Targeting == TargetType.Enemy && a.Range > 0f && a.Windup > 0f);
            var sim = DSim(etched(shot.Id), Dummy("e", Team.Enemy, 0, shot.Range * 1.3f));
            var p = sim.GetUnit("p");
            RunTo(sim, 0.3f, Script(UnitCommand.UseAction("p", A(p, shot.Id), "e")));
            var started = EvAF(sim, EventType.ActionStarted).Select(x => (ActionStartedInfo)x.Payload).FirstOrDefault(i => i.ActionId == shot.Id);
            Check(started.ActionId == shot.Id && Mathf.Abs(started.Range - shot.Range * 1.5f) < 0.01f,
                shot.DisplayName + ", +50% range: started from " + (shot.Range * 1.3f).ToString("0.#") + "m off (past its own " + shot.Range + "m), reporting " + started.Range.ToString("0.#") + "m");
        }
    }
}
