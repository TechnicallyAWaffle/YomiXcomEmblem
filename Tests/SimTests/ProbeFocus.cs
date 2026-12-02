using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void ProbeFocus()
    {
        var fighter = squad.Melee;
        var steady = fighter.Actions.First(a => a.Id == "evasive_strike");
        var g = new UnitGrowth(); g.Transcends[steady.Id] = new GrantedTranscend { Kind = TranscendGrant.NoRecovery, Strain = 10f };
        var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, g);
        var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 1.5f, 1000f) });
        var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
        sim.RunUntilDecision();
        sim.SubmitCommand(UnitCommand.UseAction("p", steady, "e").Transcended(true));
        for (int i = 0; i < 3; i++)
        {
            var seg = sim.RunUntilDecision();
            Console.WriteLine(sim.Now.ToString("0.000") + " " + seg.End + " " + string.Join(",", seg.Decisions.Select(d => d.UnitId + ":" + d.Reason)));
            foreach (var x in sim.Timeline.Events.Where(x => x.ActorId == "p").Take(12)) Console.WriteLine("   " + x.SimTime.ToString("0.000") + " " + x.Type);
            sim.SubmitCommand(UnitCommand.Idle("p", 0.5f));
        }
    }
}
