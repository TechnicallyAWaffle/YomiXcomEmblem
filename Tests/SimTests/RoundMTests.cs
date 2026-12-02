using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static ProgressionConfig TestProgression(UnitDefinition[] classes)
    {
        var p = Fake.Make<ProgressionConfig>();
        p.Classes = new List<ClassStart>();
        p.Etchings = TestEtchings.All(); p.EtchingsOffered = 6;
        // Fake.Make skips field initializers: the Grasp numbers as the config has them.
        p.OverburdenStrainShare = 0.1f; p.DestroyHoldSeconds = 2f; p.DestroyGraspLoss = 10;
        p.AbilityGrasp = 10; p.AbilityGraspStep = 10; p.EtchingGrasp = 20; p.EtchingGraspStep = 10;
        p.FormStats = ProgressionConfig.DefaultFormStats(); p.Rituals = ProgressionConfig.DefaultRituals();
        foreach (var c in classes)
        {
            var cs = new ClassStart { Class = c, RandomCount = 3, DefaultAbilities = c.Actions.Where(a => a != c.BasicAttack).Take(2).ToList() };
            p.Classes.Add(cs);
        }
        return p;
    }

    static void RoundMTests()
    {
        Console.WriteLine("\nRound M: progression (experience, Grasp, loadouts), waypoints");
        var classes = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm };
        foreach (var c in classes) c.Id = c.DisplayName;
        var catalog = Fake.Make<ContentCatalog>();
        catalog.Units = classes.ToList();
        var config = TestProgression(classes);

        // --- Starting loadouts: the tuned default, or a seeded random handful.
        {
            var def = Progression.NewCampaign(classes, config, LoadoutStart.Default, 1);
            var r1 = Progression.NewCampaign(classes, config, LoadoutStart.Random, 7);
            var r2 = Progression.NewCampaign(classes, config, LoadoutStart.Random, 7);
            var tank = def.Members[2];
            bool defaultOk = tank.Unlocked.SequenceEqual(config.StartFor(squad.Tank).DefaultAbilities.Select(a => a.Id));
            bool randomOk = r1.Members.All(m => m.Unlocked.Count == 3) && r1.Members[0].Unlocked.SequenceEqual(r2.Members[0].Unlocked)
                            && r1.Members.All(m => m.Unlocked.All(id => catalog.Unit(m.Class).Actions.Any(a => a.Id == id)));
            Check(defaultOk && randomOk && def.Members.All(m => m.Progressing), "Loadouts: Default gives each class its tuned set; Random 3 of its own abilities (same seed, same picks)");
            var slot = Campaign.Squad(def, catalog, config).First(s => s.Member == tank);
            Check(slot.Loadout.Select(a => a.Id).SequenceEqual(tank.Unlocked), "Loadouts: a member fights with exactly its unlocked abilities (" + string.Join(", ", tank.Unlocked) + ")");
        }

        // --- Learning abilities with Grasp: 10, then 10 more for each learned; it may go over (Overburdened).
        {
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 1);
            var m = roster.Members[1];   // the Fighter
            var fighter = squad.Melee;
            var locked = Progression.Locked(m, fighter);
            int p1 = Progression.AbilityPrice(m, config);
            bool first = Progression.Learn(m, locked[0], config);
            int p2 = Progression.AbilityPrice(m, config);
            bool second = Progression.Learn(m, locked[1], config);
            Check(first && second && p1 == 10 && p2 == 20 && Progression.UsedGrasp(m) == 30 && m.Unlocked.Contains(locked[0].Id) && !Progression.Locked(m, fighter).Contains(locked[1])
                  && Progression.OverGrasp(m, config) == 30 && !Progression.Learn(m, locked[0], config),
                "Learning: " + locked[0].DisplayName + " for " + p1 + " Grasp, then " + locked[1].DisplayName + " for " + p2 + " (0 max: 30 over); not twice");
        }

        // --- A won mission pays every member its experience and ability points.
        {
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 1);
            var spec = new EncounterSpec { Id = "m1" };
            spec.Enemies.Add(new EnemyEntry { Unit = gunner, Count = 1 });
            spec.Rewards.Experience = 30;
            var st = new BattleState();
            var unitOf = new Dictionary<string, string>();
            var slots = Campaign.Squad(roster, catalog, config);
            for (int i = 0; i < slots.Count; i++) { st.Units.Add(Campaign.MakeUnit(slots[i], "P" + i, new Vector3(-6 + i * 4, 0, -8))); unitOf[slots[i].Member.Id] = "P" + i; }
            st.Units.Add(Unit.FromDefinition(gunner, "E0", Team.Enemy, new Vector3(0, 0, 8)));
            var sim = new BattleSimulation(st, 21, null, new BoxedPaths());   // a bounded field: a lone gunner can't kite forever
            var ai = new AIRouter();
            Run(sim, u => ai.Decide(sim, u), 3000);
            var result = Campaign.Finish(roster, spec, spec.Id, sim, unitOf);
            Check(result.Won && roster.Members.All(m => m.Experience == 30 && Progression.MaxGrasp(m, config) == 100) && result.GraspEarned == 100 && result.ExperienceEarned == 30 && !spec.CarryOverWounds,
                "Rewards: a win gives every member 30 XP and 100 max Grasp; wounds don't carry over by default" + " (" + result.Outcome + " at " + sim.Now.ToString("0") + "s; XP " + string.Join("/", roster.Members.Select(m => m.Experience)) + ")");
        }

        // --- Waypoints: one walk through each point in turn.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(gunner, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 60) });
            var sim = new BattleSimulation(st, 1, enemyAI: new WaitAI());
            int n = 0;
            var via = new List<Vector3> { new Vector3(6, 0, 0), new Vector3(6, 0, 6) };
            Run(sim, u => n++ == 0 ? UnitCommand.MoveVia(u.Id, via, new Vector3(0, 0, 6)) : UnitCommand.Wait(u.Id, 5f), 6);
            var moves = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "p").ToList();
            var path = ((MoveInfo)moves[0].Payload).Path;
            bool throughBoth = via.All(w => path.Any(q => (new Vector3(q.x, 0, q.z) - w).magnitude < 0.3f));
            var end = sim.GetUnit("p").Position;
            int stops = Ev(sim, EventType.MoveEnded).Count(x => x.ActorId == "p" && x.SimTime < sim.Now - 0.1f);
            Check(throughBoth && (new Vector3(end.x, 0, end.z) - new Vector3(0, 0, 6)).magnitude < 0.5f && stops <= 1,
                "Waypoints: one walk through (6,0) and (6,6) to (0,6), without stopping on the way");
        }
    }
}
