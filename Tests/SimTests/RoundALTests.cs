using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundALTests()
    {
        Console.WriteLine("\nRound AL: Deliverance leans toward the squad, Stitches into reinforcements, phase two at a flat 1%");

        // --- Hunts The Squad: a squad unit counts as 1.25x nearer.
        {
            Func<float, bool, string> pick = (squadAt, passive) =>
            {
                var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, squadAt), Dummy("r", Team.Enemy, 10, 0));
                var d = sim.GetUnit("d");
                if (!passive) d.Passives.Remove(DeliverancePassives.HuntsTheSquad);
                var t = DeliveranceAI.PickTarget(sim, d);
                return t != null ? t.Id : "none";
            };
            bool has = U(enemies.Deliverance, "x", Team.Rogue, 0, 0).Passives.Contains(DeliverancePassives.HuntsTheSquad);
            string near = pick(11f, true), plain = pick(11f, false), far = pick(13f, true);
            Check(has && near == "f" && plain == "r" && far == "r",
                "Hunts The Squad: squad 11m vs reinforcement 10m -> " + near + " (without the passive: " + plain + "); squad 13m -> " + far);
            Check(TacticsGame.Presentation.PassiveDisplay.IsHidden(DeliverancePassives.HuntsTheSquad), "Hunts The Squad: hidden from the unit panel");
        }

        // --- Stitch into a reinforcement nearer than the squad, unless at full health with no strain.
        {
            Func<float, float, float, string> decide = (healthShare, strain, squadAt) =>
            {
                var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, squadAt), Dummy("r", Team.Enemy, 1.6f, 0));
                var d = sim.GetUnit("d");
                d.Health = d.MaxHealth * healthShare; d.Strain = strain;
                var cmd = new DeliveranceAI().Decide(sim, d);
                return cmd != null && cmd.Action != null ? cmd.Action.Id + ">" + cmd.TargetUnitId : Show(cmd);
            };
            string hurt = decide(0.6f, 0f, 6f), strained = decide(1f, 20f, 6f), fresh = decide(1f, 0f, 6f), squadCloser = decide(0.6f, 20f, 1.2f);
            Check(hurt == "stitch>r" && strained == "stitch>r", "Stitch: hurt -> " + hurt + "; at full health but strained -> " + strained);
            Check(fresh != "stitch>r", "Stitch: at full health with no strain it leaves the reinforcement be (" + fresh + ")");
            Check(squadCloser != "stitch>r", "Stitch: with the squad nearer than any reinforcement, no detour (" + squadCloser + ")");

            var sim2 = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, 14f), Dummy("r", Team.Enemy, 7f, 0));
            var d2 = sim2.GetUnit("d"); d2.Strain = 30f;
            var walk = new DeliveranceAI().Decide(sim2, d2);
            Check(walk != null && walk.Action != null && walk.Action.Id == "stitch" && walk.TargetUnitId == "r", "Stitch: a reinforcement out of reach is walked to for it (" + Show(walk) + ")");
        }

        // --- Phase two: a flat 1% while orders are given.
        {
            var sim = DSim(U(enemies.Syne, "s", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, 8f));
            Check(Mathf.Abs(sim.Rules.Deliverance.DecisionCreepRate - 0.01f) < 1e-6f && DeliverancePassives.DecisionCreepActive(sim), "Phase two: time creeps at " + (sim.Rules.Deliverance.DecisionCreepRate * 100f).ToString("0.#") + "% of normal speed, however long the orders take");
        }
    }
}
