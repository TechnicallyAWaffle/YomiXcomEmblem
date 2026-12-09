using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// Slowed, Fated and Unstoppable from several abilities at once (StatusIds.StacksAcrossAbilities): each ability keeps its own
/// timer, their effects multiply, and the view sees one status. ONLY=stk runs this round alone.
/// </summary>
static partial class Program
{
    static void StatusStackingTests()
    {
        Console.WriteLine("\nStatuses: the same one from several abilities");

        var slash = new StatusSpec { Id = StatusIds.MovementSlowed, Duration = 1f }.Mult(StatId.MoveSpeed, 0.5f);
        var quell = new StatusSpec { Id = StatusIds.MovementSlowed, Duration = 2f }.Mult(StatId.MoveSpeed, 0.25f);

        // --- Two abilities multiply, the same one refreshes, and each runs out on its own.
        {
            var sim = DSim(Dummy("p", Team.Player, 0f, 0f), Dummy("e", Team.Enemy, 0f, 8f));
            var p = sim.GetUnit("p"); var e = sim.GetUnit("e");
            Func<float> speed = () => e.EffectiveMoveSpeed() / e.MoveSpeed;
            Func<bool> ended = () => Ev(sim, EventType.StatusExpired).Any(x => x.ActorId == "e" && (string)x.Payload == StatusIds.MovementSlowed);
            sim.ApplyStatus(e, slash.Create(sim.Now, "p"), p);
            sim.ApplyStatus(e, slash.Create(sim.Now, "p"), p);
            bool refreshed = Mathf.Abs(speed() - 0.5f) < 1e-3f;
            sim.ApplyStatus(e, quell.Create(sim.Now, "p"), p);
            Check(refreshed && Mathf.Abs(speed() - 0.125f) < 1e-3f, "Slowed: the same ability refreshes, another one multiplies (" + speed().ToString("0.000") + ")");
            RunTo(sim, 1.5f, u => UnitCommand.Wait(u.Id, 5f));
            Check(Mathf.Abs(speed() - 0.25f) < 1e-3f && !ended(), "Slowed: the shorter one runs out alone, and the status still shows (" + speed().ToString("0.000") + ")");
            RunTo(sim, 2.5f, u => UnitCommand.Wait(u.Id, 5f));
            Check(Mathf.Abs(speed() - 1f) < 1e-3f && ended(), "Slowed: gone once the last one runs out");
        }

        // --- Taking one ability's off leaves the other's; by id, all of them go.
        {
            var sim = DSim(Dummy("p", Team.Player, 0f, 0f), Dummy("e", Team.Enemy, 0f, 8f));
            var p = sim.GetUnit("p"); var e = sim.GetUnit("e");
            sim.ApplyStatus(e, slash.Create(sim.Now, "p"), p);
            sim.ApplyStatus(e, quell.Create(sim.Now, "p"), p);
            sim.RemoveStatus(e, e.GetStatus(StatusIds.MovementSlowed, slash));
            bool left = Mathf.Abs(e.EffectiveMoveSpeed() / e.MoveSpeed - 0.25f) < 1e-3f;
            sim.ApplyStatus(e, slash.Create(sim.Now, "p"), p);
            sim.RemoveStatus(e, StatusIds.MovementSlowed);
            Check(left && !e.HasStatus(StatusIds.MovementSlowed), "Slowed: one ability's comes off alone; removed by id, every one goes");
        }

        // --- Any other status is on a unit once, whichever ability applied it last.
        {
            var sim = DSim(Dummy("p", Team.Player, 0f, 0f), Dummy("e", Team.Enemy, 0f, 8f));
            var p = sim.GetUnit("p"); var e = sim.GetUnit("e");
            sim.ApplyStatus(e, new StatusSpec { Id = StatusIds.Crippled }.Mult(StatId.MoveSpeed, 0.5f).Create(sim.Now, "p"), p);
            sim.ApplyStatus(e, new StatusSpec { Id = StatusIds.Crippled }.Mult(StatId.MoveSpeed, 0.8f).Create(sim.Now, "p"), p);
            Check(Mathf.Abs(e.EffectiveMoveSpeed() / e.MoveSpeed - 0.8f) < 1e-3f, "Crippled: the last ability's replaces the other's");
        }
    }
}
