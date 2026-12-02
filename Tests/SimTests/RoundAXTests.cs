using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundAXTests()
    {
        Console.WriteLine("\nRound AX: Makina take ally abilities, Zola holds its aura, Etching stacks, free aim, blockout heights");

        // --- Ally-targeted abilities work on Makina: Grasp and Impel too.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, -3f, 0), U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            RunTo(sim, 1.6f, ThenIdle(UnitCommand.UseActionAt("s", A(sim.GetUnit("s"), "termouls_monolith"), new Vector3(0, 0, 6f))));
            var m = Makina(sim, "The Monolith"); var t = sim.GetUnit("t");
            var grasp = A(t, "grasp_and_impel");
            string why;
            Check(ActionBehaviors.Get(grasp.BehaviorId).CanStart(sim, t, UnitCommand.UseAction("t", grasp, m.Id), out why) && sim.CanUse(t, grasp, m, out why),
                "Grasp and Impel: a Makina can be grasped (" + why + ")");
            RunTo(sim, 2.6f, ThenIdle(UnitCommand.UseAction("t", grasp, m.Id)));
            Check(t.Grapple != null && t.Grapple.TargetId == m.Id, "Grasp and Impel: the Tank holds The Monolith");
        }

        // --- Zola walks to keep the squad inside Wasteful Thought (7m); fleeing comes first.
        {
            var sim = DSim(U(enemies.Zola, "z", Team.Enemy, 0, 0), Dummy("a", Team.Player, 11f, 0f, 5000f), Dummy("b", Team.Player, 13f, 2f, 5000f));
            var z = sim.GetUnit("z");
            foreach (var a in z.Actions) if (a != null && !a.InnatePassive) z.CooldownReadyAt[a.Id] = 999f;   // its blasts down: only where it stands is left to decide
            var ai = new ZolaAI();
            var cmd = ai.Decide(sim, z);
            bool holds = cmd.Type == CommandType.Move && FlatD(cmd.TargetPos, sim.GetUnit("a").Position) < 5.6f && FlatD(cmd.TargetPos, sim.GetUnit("b").Position) < 5.6f;
            Check(holds, "Zola: walks to a spot that holds both squad units inside its aura (to " + cmd.TargetPos.ToString("0.0") + ")");
            var sim2 = DSim(U(enemies.Zola, "z", Team.Enemy, 0, 0), Dummy("a", Team.Player, 2f, 0f, 5000f), Dummy("b", Team.Player, 9f, 0f, 5000f));
            var z2 = sim2.GetUnit("z");
            foreach (var a in z2.Actions) if (a != null && !a.InnatePassive) z2.CooldownReadyAt[a.Id] = 999f;
            var near = ai.Decide(sim2, z2);
            bool both = near.Type == CommandType.Move && FlatD(near.TargetPos, sim2.GetUnit("a").Position) < 5.6f && FlatD(near.TargetPos, sim2.GetUnit("b").Position) < 5.6f;
            Check(both, "Zola: with one inside and one out, it moves to hold both rather than only the near one");
        }

        // --- Copies of one Etching are listed once, with a count.
        {
            var notes = new List<EtchingNote>
            {
                new EtchingNote { Name = "Hone The Body", ActionId = "" }, new EtchingNote { Name = "Hone The Body", ActionId = "" },
                new EtchingNote { Name = "Imprinted Memory", ActionId = "slash" }, new EtchingNote { Name = "Imprinted Memory", ActionId = "bash" },
                new EtchingNote { Name = "Hone The Body", ActionId = "" },
            };
            var stacks = EtchingStacks.Of(notes);
            Check(stacks.Count == 3 && stacks[0].Value == 3 && stacks[1].Value == 1 && EtchingStacks.Times(3) == "  x3" && EtchingStacks.Times(1) == "",
                "Etchings: three Hone The Body read as one (x3); one on two different abilities stays two entries");
            var picks = EtchingStacks.Of(new[] { new EtchingPick { Id = "steady_center" }, new EtchingPick { Id = "steady_center" }, new EtchingPick { Id = "incessant", ActionId = "slash" } });
            Check(picks.Count == 2 && picks[0].Value == 2, "Etchings: the campaign list groups taken copies the same way");
        }

        // --- Free aim: toward a point, no target in the windup; the closest unit in a 90 degree cone in range is hit as it lands.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("near", Team.Enemy, 0.4f, 1.4f, 5000f), Dummy("far", Team.Enemy, -0.3f, 1.9f, 5000f), Dummy("behind", Team.Enemy, 0f, -1.2f, 5000f));
            var f = sim.GetUnit("f");
            var slash = A(f, "slash");
            Check(BattleSimulation.CanFreeAim(slash) && !BattleSimulation.CanFreeAim(A(sim.GetUnit("f"), "dash")), "Free aim: a single-target ability can be aimed freely; a point-aimed one can't");
            RunTo(sim, 0.9f, ThenIdle(UnitCommand.UseActionToward("f", slash, new Vector3(0, 0, 5f))));
            var start = EvAF(sim, EventType.ActionStarted).First(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "slash");
            var hits = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "f").Select(x => x.TargetId).ToList();
            var misses = EvAF(sim, EventType.Miss).Where(x => x.ActorId == "f").Select(x => x.TargetId).ToList();
            Check(start.TargetId == null && (hits.Concat(misses)).SequenceEqual(new[] { "near" }), "Free aim: it winds up with no target and lands on the closest in the cone (" + string.Join(",", hits.Concat(misses)) + ")");
        }
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("behind", Team.Enemy, 0f, -1.2f, 5000f));
            RunTo(sim, 0.9f, ThenIdle(UnitCommand.UseActionToward("f", A(sim.GetUnit("f"), "slash"), new Vector3(0, 0, 5f))));
            Check(!EvAF(sim, EventType.Damage).Any(x => x.ActorId == "f") && !EvAF(sim, EventType.Miss).Any(x => x.ActorId == "f") && EvAF(sim, EventType.ActionResolved).Any(x => x.ActorId == "f"),
                "Free aim: with nobody in the cone it lands on no one");
        }
        {
            // Senses of Closure (faster windups up close) reads the target: not when the ability is aimed freely.
            var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = "senses_of_closure" } } };
            var e = config.Etching("senses_of_closure");
            if (e == null) e = config.Etchings.First(x => x.Trait == EtchingTraits.ClosingWindup);
            member.Etchings[0].Id = e.Id;
            var f = Unit.FromDefinition(squad.Melee, "f", Team.Player, Vector3.zero, null, Progression.Growth(member, config, squad.Melee));
            var sim = DSim(f, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            f = sim.GetUnit("f");
            var slash = A(f, "slash");
            float plain = sim.WindupOf(f, slash);
            RunTo(sim, 0.1f, ThenIdle(UnitCommand.UseActionToward("f", slash, new Vector3(0, 0, 5f))));
            float aimed = ((ActionStartedInfo)EvAF(sim, EventType.ActionStarted).First(x => x.ActorId == "f").Payload).Windup;
            var sim2 = DSim(Unit.FromDefinition(squad.Melee, "f", Team.Player, Vector3.zero, null, Progression.Growth(member, config, squad.Melee)), Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(sim2, 0.1f, ThenIdle(UnitCommand.UseAction("f", A(sim2.GetUnit("f"), "slash"), "e")));
            float targeted = ((ActionStartedInfo)EvAF(sim2, EventType.ActionStarted).First(x => x.ActorId == "f").Payload).Windup;
            Check(Mathf.Abs(aimed - plain) < 1e-3f && targeted < plain - 1e-3f, "Free aim: Senses of Closure doesn't shorten it (" + aimed.ToString("0.000") + "s; at a target " + targeted.ToString("0.000") + "s)");
        }

        // --- A blockout's sampled heights are ground the simulation stands on.
        {
            var terrain = new TerrainMap();
            var grid = new HeightGrid { MinX = -5f, MinZ = -5f, Cell = 0.5f, Width = 20, Depth = 20 };
            grid.Heights = new float[400];
            for (int j = 0; j < 20; j++) for (int i = 10; i < 20; i++) grid.Heights[j * 20 + i] = 1.5f;   // the east half raised 1.5m
            terrain.Grid = grid;
            Check(!terrain.IsFlat && Mathf.Abs(terrain.HeightAt(new Vector3(2f, 0, 0)) - 1.5f) < 1e-4f && terrain.HeightAt(new Vector3(-2f, 0, 0)) == 0f && terrain.HeightAt(new Vector3(9f, 0, 0)) == 0f,
                "Blockout heights: the grid's raised half is 1.5m up, the rest and beyond it 0");
            Check(terrain.FirstEdge(new Vector3(-3f, 0, 0), new Vector3(3f, 0, 0), 0f) > 2.9f && terrain.FirstEdge(new Vector3(-3f, 0, 0), new Vector3(3f, 0, 0), 0f) < 3.1f,
                "Blockout heights: a walk east meets its edge at x = 0 (a jump)");
        }
    }
}
