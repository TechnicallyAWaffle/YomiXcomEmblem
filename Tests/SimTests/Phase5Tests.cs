using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void Phase5Tests()
    {
        Console.WriteLine("\nPhase 5: behavior numbers as data, roster and encounters");

        // --- Behaviors' own numbers: declared with the old values, overridable per ability.
        {
            float P(string behavior, string key) { return ActionBehaviors.Get(behavior).Parameters.First(p => p.Key == key).Value; }
            Check(P("rapid_slices", "followup_cost") == 0.5f && P("rapid_slices", "followups") == 4f && P("flowing_death", "windup_step") == 0.1f
                  && P("bash", "wall_multiplier") == 2f && P("repel", "wall_multiplier") == 1f && P("charge", "speed") == 18f && P("final_cut", "kill_extends") == 3f
                  && P("steady_strikes", "transcend_accuracy") == 0.2f && P("phantom_strike", "strike_reach") == 2f,
                "Behavior numbers: every former constant is declared with its old value (Repel: no wall bonus)");

            var flow = enemies.Skirmisher.Actions.First(a => a.BehaviorId == "flowing_death");
            var u = U(enemies.Skirmisher, "s", Team.Enemy, 0, 0);
            u.Statuses.Add(new StatusEffect { Id = StatusIds.Flow, SourceId = "s", ExpiresAt = 99f, Stacks = 2 });
            var b = ActionBehaviors.Get(flow.BehaviorId);
            float before = b.WindupSeconds(null, u, flow);
            var saved = flow.Params; flow.Params = new List<BehaviorParam> { new BehaviorParam("windup_step", 0.15f) };
            float after = b.WindupSeconds(null, u, flow);
            flow.Params = saved;
            Check(Math.Abs(before - (flow.Windup - 0.2f)) < 1e-5f && Math.Abs(after - (flow.Windup - 0.3f)) < 1e-5f,
                "Behavior numbers: an ability's Params override (Flowing Death 0.15s per stack: " + after.ToString("0.00") + "s at 2 stacks)");
            var fields = BattleTuning.TunableFields().Select(f => f.Name).ToList();
            Check(fields.Contains("ReactionWindup") && fields.Contains("DodgeStrainRelief"), "Battle rules: the reaction windup and the dodge passive's strain relief are tunable");
        }

        // --- The roster: deployable members with their loadouts and wounds; enemies expanded.
        var classes = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm };
        foreach (var c in classes) c.Id = c.DisplayName;   // (the harness's assets have no names to fall back on)
        var catalog = Fake.Make<ContentCatalog>();
        catalog.Units = classes.ToList();
        {
            var roster = SquadRoster.New(classes);
            var tank = roster.Members[2];
            tank.HasLoadout = true; tank.Loadout.Add("bash");
            tank.Wounds = 0.5f;
            roster.Members[3].Wounds = 1f;   // the Paradigm User is down
            var slots = Campaign.Squad(roster, catalog);
            var tankSlot = slots.First(s => s.Member == tank);
            var unit = Campaign.MakeUnit(tankSlot, "t", Vector3.zero);
            Check(slots.Count == 3 && !slots.Any(s => s.Member == roster.Members[3]) && tankSlot.Loadout.Count == 1
                  && unit.MaxHealth == squad.Tank.MaxHealth && Math.Abs(unit.Health - unit.MaxHealth * 0.5f) < 1e-3f && unit.Actions.Count(a => a.Id == "bash") == 1 && !unit.Actions.Any(a => a.Id == "shield_slam"),
                "Roster: 3 of 4 deploy (one is down); the Tank brings only Bash, and half its health from its wounds");
            roster.Rest(0.5f);
            Check(tank.Wounds == 0f && Math.Abs(roster.Members[3].Wounds - 0.5f) < 1e-6f,
                "Roster: resting heals half (the down member is back up at 50%)");
            var spec = new EncounterSpec();
            spec.Enemies.Add(new EnemyEntry { Unit = enemies.Caster, Count = 2 });
            spec.Enemies.Add(new EnemyEntry { Unit = enemies.Brutebeast, Count = 1 });
            var foes = Campaign.Enemies(spec);
            Check(foes.Count == 3 && foes.Count(f => f.Definition == enemies.Caster) == 2 && foes[2].Definition == enemies.Brutebeast, "Encounters: enemy entries expand to 3 units");
        }

        // --- A whole encounter: the result goes back into the roster (wounds, the down, rewards, completion).
        {
            var roster = SquadRoster.New(classes);
            var spec = new EncounterSpec { Id = "first_contact", CarryOverWounds = true };   // (off by default: campaigns heal between missions)
            spec.Enemies.Add(new EnemyEntry { Unit = gunner, Count = 2 });
            var st = new BattleState();
            var unitOf = new Dictionary<string, string>();
            var slots = Campaign.Squad(roster, catalog);
            for (int i = 0; i < slots.Count; i++) { st.Units.Add(Campaign.MakeUnit(slots[i], "P" + i, new Vector3(-6 + i * 4, 0, -10))); unitOf[slots[i].Member.Id] = "P" + i; }
            var foes = Campaign.Enemies(spec);
            for (int i = 0; i < foes.Count; i++) st.Units.Add(Unit.FromDefinition(foes[i].Definition, "E" + i, Team.Enemy, new Vector3(-3 + i * 6, 0, 10)));
            var sim = new BattleSimulation(st, 77, null, new BoxedPaths());   // the scene's walled field: on endless ground a gunner can kite forever
            var players = new AIRouter();
            Run(sim, u => players.Decide(sim, u), 3000);
            var result = Campaign.Finish(roster, spec, spec.Id, sim, unitOf);
            bool woundsMatch = roster.Members.All(m => { var u = sim.GetUnit(unitOf[m.Id]); return Math.Abs(m.Wounds - (u.IsAlive ? 1f - u.Health / u.MaxHealth : 1f)) < 1e-4f; });
            Check(result.Won && roster.CompletedEncounters.Contains("first_contact") && woundsMatch
                  && result.MembersDown.Count == roster.Members.Count(m => m.Down),
                "Encounters: a win marks it done, and every member keeps its wounds (" + string.Join(", ", roster.Members.Select(m => (1f - m.Wounds).ToString("0%"))) + " health)");
        }
    }
}
