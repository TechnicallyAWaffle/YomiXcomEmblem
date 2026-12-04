using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void ProbeAnyUnit()
    {
        foreach (var id in new[] { "wrinkles_of_reality", "scepter_of_tyranny", "theory_of_displacement", "stride_in_unison", "conjecture", "lance_of_destiny" })
        {
            var cls = SquadClasses().First(c => ClassActions(c).Any(a => a.Id == id));
            var def = ClassActions(cls).First(a => a.Id == id);
            foreach (float k in new[] { 0.8f, 1.25f })
            {
                float far = def.Range * k;
                var sim = DSim(U(cls, "c", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0f, far, 50000f));
                var c = sim.GetUnit("c"); c.Strain = 0f;
                c.GrowthActionModifiers.Add(new ActionModifier(def.Id, ActionStat.Range, ModOp.Multiply, 1.5f));
                var own = c.Actions.First(a => a.Id == def.Id);
                string why; bool ok = sim.CanUse(c, own, sim.GetUnit("e"), out why);
                var cmd = own.Targeting == TargetType.Position ? UnitCommand.UseActionAt("c", own, new Vector3(0, 0, far)) : UnitCommand.UseAction("c", own, "e");
                RunTo(sim, 4f, ThenIdle(cmd));
                bool started = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "c" && ((ActionStartedInfo)x.Payload).ActionId == own.Id);
                var msgs = sim.Timeline.Events.Where(x => x.ActorId == "c").Select(x => x.Type.ToString()).Distinct();
                Console.WriteLine("ANY " + id + " x" + k + " canUse=" + ok + " (" + why + ") started=" + started + " cd=" + own.Cooldown + " events " + string.Join(",", msgs));
            }
        }
    }
}
