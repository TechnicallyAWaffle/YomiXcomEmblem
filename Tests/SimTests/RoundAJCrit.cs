using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void CritRateOverSeeds(Func<string, float, float, Unit> etched)
    {
        var rates = new List<string>(); int total = 0, crits = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var st = new BattleState(); st.Units.Add(etched("f", 0, 0)); st.Units.Add(Dummy("t", Team.Enemy, 0, 1.5f, 1e7f));
            var sim = new BattleSimulation(st, seed, enemyAI: new ScriptAI());
            var u = sim.GetUnit("f");
            for (int i = 0; i < 2000; i++) sim.StrikeNow(new AttackEffect { Source = u, TargetId = "t", Definition = A(u, "slash"), Unerring = true, IgnoreRange = true });
            var fd = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "f").Select(x => (DamageInfo)x.Payload).ToList();
            int c = fd.Count(x => x.Critical); total += fd.Count; crits += c;
            rates.Add((c * 100f / fd.Count).ToString("0.0"));
        }
        float pooled = crits / (float)total;
        Check(pooled > 0.24f && pooled < 0.26f, "Eye For Weakness: " + (pooled * 100f).ToString("0.0") + "% of " + total + " hits critical over ten battles (each: " + string.Join(", ", rates) + "%)");
    }
}
