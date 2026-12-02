using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void ProbeStride()
    {
        var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
        foreach (var etching in new[] { "etching_of_complexity", "minds_reach" })
        {
            var e = config.Etching(etching);
            var stride = squad.Strategist.Actions.First(a => a.Id == "stride_in_unison");
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = etching, ActionId = e.Scope == EtchingScope.Unit ? "" : stride.Id } } };
            var g = Progression.Growth(member, config, squad.Strategist);
            var u = Unit.FromDefinition(squad.Strategist, "s", Team.Player, Vector3.zero, null, g);
            var own = u.Actions.First(a => a.Id == "stride_in_unison");
            Console.WriteLine("STRIDE " + etching + ": canEtch " + e.CanEtch(stride) + " mods [" + string.Join(";", g.ActionModifiers.Select(m => m.ActionId + "/" + m.Stat + "/" + m.Op + "/" + m.Value)) + "] range " + u.RangeOf(own).ToString("0.0") + " radius " + u.ActionStat(own, ActionStat.AreaRadius).ToString("0.0")
                + " unitmods [" + string.Join(";", g.UnitModifiers.Select(m => m.Stat + "/" + m.Op + "/" + m.Value)) + "]");
            float far = u.RangeOf(own) * 0.95f;
            var sim = DSim(u, U(squad.Melee, "ally", Team.Player, 1f, 0f), Dummy("e", Team.Enemy, 30f, 30f, 5000f));
            RunTo(sim, 4f, ThenIdle(UnitCommand.UseActionAt("s", own, new Vector3(0f, 0f, far))));
            var s = sim.GetUnit("s");
            Console.WriteLine("STRIDE " + etching + ": aimed " + far.ToString("0.0") + " landed " + new Vector3(s.Position.x, 0f, s.Position.z).magnitude.ToString("0.0"));
        }
    }
}
