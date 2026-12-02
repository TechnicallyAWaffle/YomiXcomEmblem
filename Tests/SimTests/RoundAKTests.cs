using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Where 'cmd' would take 'u' (its move's end, or its dash or Slip's target), or null if it doesn't move it.</summary>
    static Vector3? Destination(BattleSimulation sim, Unit u, UnitCommand cmd)
    {
        if (cmd == null) return null;
        if (cmd.Type == CommandType.Move) return cmd.TargetPos;
        if (cmd.Action != null && (cmd.Action.BehaviorId == "dash" || cmd.Action.BehaviorId == "perplexity_step"))
            return cmd.Action.BehaviorId == "dash" ? cmd.TargetPos : sim.GetUnit(cmd.TargetUnitId).Position;
        return null;
    }

    static string Show(UnitCommand c) { return c == null ? "nothing" : c.Type + (c.Action != null ? " " + c.Action.Id : ""); }

    static void RoundAKTests()
    {
        Console.WriteLine("\nRound AK: Deliverance never backs off; Stitch sheds strain");

        // --- High strain, a foe 6m off: it doesn't go somewhere safer to rest; it fights.
        {
            var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, 6));
            var d = sim.GetUnit("d"); d.Strain = d.MaxStrain * 0.95f;
            var cmd = new DeliveranceAI().Decide(sim, d);
            var to = Destination(sim, d, cmd);
            bool fights = cmd != null && cmd.Type != CommandType.Wait && (to == null || FlatD(to.Value, sim.GetUnit("f").Position) < 6f);
            Check(fights, "Deliverance at 95% strain with a foe near: " + Show(cmd) + ", not a retreat to rest");
        }

        // --- An attack winding up on it, its Block down, a perplexed foe far off: no dash or Slip away.
        {
            var door = Dummy("door", Team.Enemy, 0, -16);
            var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, 1.5f), door);
            sim.ApplyStatus(sim.GetUnit("door"), new StatusEffect { Id = StatusIds.Perplexity, SourceId = "d", ExpiresAt = 99f }, sim.GetUnit("d"));
            int n = 0;
            for (int k = 0; k < 20 && sim.GetUnit("f").Phase != UnitPhase.Windup; k++)
                RunTo(sim, sim.Now + 0.05f, u => u.Id == "f" && n++ == 0 ? UnitCommand.UseAction("f", A(u, "slash"), "d") : UnitCommand.Wait(u.Id, 0.5f));
            var d = sim.GetUnit("d");
            sim.BlockDownFor(d, 10f);
            bool windingUp = sim.GetUnit("f").Phase == UnitPhase.Windup;
            var cmd = new DeliveranceAI().Decide(sim, d);
            var to = Destination(sim, d, cmd);
            bool stays = to == null || FlatD(to.Value, sim.GetUnit("f").Position) <= FlatD(d.Position, sim.GetUnit("f").Position) + 0.5f;
            Check(windingUp && stays, "Deliverance under a Slash with no Block: " + Show(cmd) + ", no dash or Slip away");
        }

        // --- Stitch: 7 strain off per 0.1s while melded, 70 over its 1s meld.
        {
            var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Tank, "t", Team.Player, 0, 1.8f));
            var d = sim.GetUnit("d"); d.Strain = 120f;
            var stitch = A(d, "stitch");
            int n = 0;
            RunAll(sim, u => u.Id == "d" && n++ == 0 ? UnitCommand.UseAction("d", stitch, "t") : UnitCommand.Wait(u.Id, 0.3f), 4);
            var meldOn = EvAF(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "d" && (string)x.Payload == StatusIds.Melded);
            var meldOff = EvAF(sim, EventType.StatusExpired).FirstOrDefault(x => x.TargetId == "d" && (string)x.Payload == StatusIds.Melded);
            float offAt = meldOff.Type == EventType.StatusExpired ? meldOff.SimTime : float.MaxValue;
            var steps = EvAF(sim, EventType.StrainChanged).Where(x => x.ActorId == "d" && meldOn.Type == EventType.StatusApplied && x.SimTime >= meldOn.SimTime && x.SimTime <= offAt + 1e-4f).Select(x => ((StrainInfo)x.Payload).Amount).ToList();
            var relief = steps.Where(a => a < -5f).ToList();   // the meld's steps (the rest: ordinary recovery)
            float shed = -relief.Sum();
            bool sevens = relief.Count > 0 && relief.All(a => Mathf.Abs(a + 7f * BattleSimulation.RateTicks * BattleSimulation.TickLength / 0.1f) < 0.01f);
            Check(meldOn.Type == EventType.StatusApplied && sevens && Mathf.Abs(shed - 70f) < 0.5f, "Stitch: " + relief.Count + " steps of " + (relief.Count > 0 ? relief[0].ToString("0.#") : "?") + " strain shed over its 1s meld (7 per 0.1s), " + shed.ToString("0") + " in all");
        }
    }
}
