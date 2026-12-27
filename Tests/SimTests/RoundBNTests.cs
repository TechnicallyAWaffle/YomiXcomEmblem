using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static SpawnOption Opt(UnitDefinition u, int cost, int min, int max, int cooldown = 0, int level = 0)
    {
        if (string.IsNullOrEmpty(u.Id)) u.Id = u.DisplayName;
        return new SpawnOption { Unit = u, Cost = cost, MinCount = min, MaxCount = max, MissionCooldown = cooldown, MinimumMissionLevel = level, Rules = new List<MissionRule>() };
    }

    static void RoundBNTests()
    {
        Console.WriteLine("\nRound BN: the mission builder (points, maps, objectives, cooldowns, levels) and Grasp (Form, Cognition, Knowledge, Overburdened)");

        var settings = new MissionBuilderSettings
        {
            StartingPoints = 5, PointsPerMission = 5, ObjectivesMin = 0, ObjectivesMax = 2,
            Enemies = new List<SpawnOption>
            {
                Opt(enemies.Caster, 3, 1, 3), Opt(enemies.Brutebeast, 4, 1, 2), Opt(enemies.Wraith, 1, 2, 4, 0, 2),
                Opt(enemies.Monarch, 9, 1, 1, 2, 3),
            },
            Objectives = new List<SpawnOption> { Opt(enemies.Omen, 3, 1, 2, 1, 0) },
        };
        var maps = new List<string> { "a", "b", "c" };
        Func<string, int> spawns = id => id == "a" ? 2 : id == "b" ? 1 : 0;

        // --- Points: 5 for the first mission, 5 more each after.
        Check(settings.PointsFor(0) == 5 && settings.PointsFor(1) == 10 && settings.PointsFor(9) == 50, "Points: 5, 10, ... 50 by mission 10");

        // --- Maps: each once a round, then the bag refills.
        {
            var run = new MissionRunState(); var rng = new System.Random(4);
            var drawn = Enumerable.Range(0, 3).Select(i => MissionBuilder.DrawMap(maps, run, rng)).ToList();
            string fourth = MissionBuilder.DrawMap(maps, run, rng);
            Check(drawn.Distinct().Count() == 3 && maps.Contains(fourth) && run.MapBag.Count == 2, "Maps: " + string.Join(", ", drawn) + " (each once), then a refill (" + fourth + ")");
        }

        // --- A map override (the dev tools): the next map drawn, once, and out of the bag; one not in the pool is ignored.
        {
            var run = new MissionRunState { MapOverride = "c" }; var rng = new System.Random(4);
            string first = MissionBuilder.DrawMap(maps, run, rng);
            var rest = Enumerable.Range(0, 2).Select(i => MissionBuilder.DrawMap(maps, run, rng)).ToList();
            var stray = new MissionRunState { MapOverride = "zzz" };
            string drawnInstead = MissionBuilder.DrawMap(maps, stray, new System.Random(4));
            Check(first == "c" && run.MapOverride == null && !rest.Contains("c") && rest.Distinct().Count() == 2 && maps.Contains(drawnInstead) && stray.MapOverride == null,
                  "Map override: c first and used once (then " + string.Join(", ", rest) + "); an unknown one is dropped (drew " + drawnInstead + ")");
        }

        // --- Remap: a plan moved to another map keeps its enemies; objectives with a body take the new map's points, none twice,
        // and any past them stand beyond the map's points; bodiless ones keep none.
        {
            var plan = new MissionPlan { MapId = "a" };
            plan.Enemies.Add(new PlannedUnit { UnitId = "x", Count = 2 });
            plan.Objectives.Add(new PlannedObjective { UnitId = "o1", SpawnPoint = 0 });
            plan.Objectives.Add(new PlannedObjective { UnitId = "o2", SpawnPoint = 1 });
            plan.Objectives.Add(new PlannedObjective { UnitId = "o3", SpawnPoint = -1 });
            MissionBuilder.Remap(plan, "b", 1, new System.Random(2));
            var pts = plan.Objectives.Select(o => o.SpawnPoint).ToList();
            Check(plan.MapId == "b" && plan.Enemies.Count == 1 && plan.Enemies[0].Count == 2 && pts.Count(p => p == 0) == 1 && pts.Contains(1) && pts[2] == -1,
                  "Remap onto a 1-point map: points " + string.Join(", ", pts) + ", enemies kept");
            MissionBuilder.Remap(plan, "a", 4, new System.Random(3));
            pts = plan.Objectives.Select(o => o.SpawnPoint).ToList();
            Check(pts[0] != pts[1] && pts[0] >= 0 && pts[0] < 4 && pts[1] >= 0 && pts[1] < 4 && pts[2] == -1, "Remap onto a 4-point map: points " + string.Join(", ", pts));
        }

        // --- Many built runs: within budget, counts, levels, cooldowns, objectives on distinct spawn points.
        {
            bool budget = true, counts = true, levels = true, cooldowns = true, objectives = true, someone = true, monarchLater = false, wraithLater = false;
            for (int seed = 0; seed < 60; seed++)
            {
                var run = new MissionRunState(); var rng = new System.Random(seed);
                var seen = new List<MissionPlan>();
                for (int i = 0; i < 8; i++)
                {
                    var plan = MissionBuilder.Build(settings, i, maps, spawns, run, rng);
                    seen.Add(plan);
                    budget &= plan.PointsSpent <= plan.Points;
                    someone &= plan.Enemies.Count > 0;
                    foreach (var e in plan.Enemies)
                    {
                        var o = settings.Enemies.First(x => x.UnitId == e.UnitId);
                        int total = plan.Enemies.Where(x => x.UnitId == e.UnitId).Sum(x => x.Count);   // a kind can come over several waves
                        counts &= total >= Math.Min(o.MinCount, o.MaxCount) && total <= o.MaxCount;
                        levels &= i >= o.MinimumMissionLevel;
                        if (o.Unit == enemies.Monarch) monarchLater = true;
                        if (o.Unit == enemies.Wraith) wraithLater = true;
                    }
                    int slots = spawns(plan.MapId) > 0 ? spawns(plan.MapId) : settings.ObjectivesMax;   // none on the map: any spot on the enemy side
                    objectives &= plan.Objectives.Count <= Math.Min(2, slots) && plan.Objectives.Select(o => o.SpawnPoint).Distinct().Count() == plan.Objectives.Count
                                  && plan.Objectives.All(o => o.SpawnPoint >= 0 && o.SpawnPoint < slots);
                    // the Monarch (cooldown 2) and the Omen (cooldown 1) sit out the missions after one they were in
                    if (i > 0 && seen[i - 1].Enemies.Any(e => e.UnitId == enemies.Monarch.Id)) cooldowns &= !plan.Enemies.Any(e => e.UnitId == enemies.Monarch.Id);
                    if (i > 1 && seen[i - 2].Enemies.Any(e => e.UnitId == enemies.Monarch.Id)) cooldowns &= !plan.Enemies.Any(e => e.UnitId == enemies.Monarch.Id);
                    if (i > 0 && seen[i - 1].Objectives.Count > 0) cooldowns &= plan.Objectives.Count == 0;
                }
            }
            Check(budget && someone, "Budget: a mission never spends more than its points, and always has an enemy");
            Check(counts, "Counts: each enemy kind comes MinCount to MaxCount strong");
            Check(levels && monarchLater && wraithLater, "Levels: Wraiths only from mission 3, the Monarch from mission 4 (and both do come)");
            Check(cooldowns, "Cooldowns: the Monarch sits out the next 2 missions, the Omen the next one");
            Check(objectives, "Objectives: 0-2, never more than the map's spawn points (if it has any), each on its own point");
        }

        // --- Never more than MaxObjectives (2), whatever the range and the map allow.
        {
            var wide = new MissionBuilderSettings { StartingPoints = 60, PointsPerMission = 0, ObjectivesMin = 5, ObjectivesMax = 5, MaxObjectives = 2, Enemies = settings.Enemies,
                Objectives = new List<SpawnOption> { Opt(enemies.Omen, 1, 1, 5, 0, 0), Opt(enemies.Convergence, 1, 1, 5, 0, 0) } };
            int most = 0;
            for (int seed = 0; seed < 20; seed++)
                most = Math.Max(most, MissionBuilder.Build(wide, 0, maps, id => 6, new MissionRunState(), new System.Random(seed)).Objectives.Count);
            Check(most == 2, "Objective cap: asked for 5 on maps with 6 spawn points, at most " + most);
        }

        // --- Waves: the first fills 6 (+2 a mission here) points; the rest come 10-15 points at a time, 7-10s apart.
        {
            bool firstOk = true, wavesOk = true, gapsOk = true, all = true, some = false;
            var big = new MissionBuilderSettings { StartingPoints = 5, PointsPerMission = 5, Enemies = settings.Enemies, Objectives = new List<SpawnOption>(),
                FirstWavePoints = 6, FirstWavePointsPerMission = 2, WavePointsMin = 10, WavePointsMax = 15, WaveDelayMin = 7f, WaveDelayMax = 10f, MaxObjectives = 2 };
            Func<string, int> cost = id => settings.Enemies.First(o => o.UnitId == id).Cost;
            for (int seed = 0; seed < 40; seed++)
            {
                var run = new MissionRunState(); var rng = new System.Random(seed);
                for (int i = 0; i < 8; i++)
                {
                    var plan = MissionBuilder.Build(big, i, maps, spawns, run, rng);
                    var times = plan.Enemies.Select(e => e.ArriveAfter).Distinct().OrderBy(x => x).ToList();
                    int firstPts = plan.Enemies.Where(e => e.ArriveAfter == 0f).Sum(e => e.Count * cost(e.UnitId));
                    firstOk &= times[0] == 0f && (firstPts <= big.FirstWaveFor(i) || plan.Enemies.Where(e => e.ArriveAfter == 0f).Sum(e => e.Count) == 1);
                    for (int k = 1; k < times.Count; k++)
                    {
                        some = true;
                        var wave = plan.Enemies.Where(e => e.ArriveAfter == times[k]).ToList();
                        int pts = wave.Sum(e => e.Count * cost(e.UnitId));
                        wavesOk &= pts <= 15 || wave.Sum(e => e.Count) == 1;
                        float gap = times[k] - times[k - 1];
                        gapsOk &= gap >= 6.95f && gap <= 10.05f;
                    }
                    all &= plan.Enemies.Sum(e => e.Count * cost(e.UnitId)) <= plan.Points;
                }
            }
            Check(firstOk && some, "Waves: the first wave stays within its points (6, +2 a mission here), the rest come later");
            bool never = Enumerable.Range(0, 20).All(i => settings.PointsFor(i) <= new MissionBuilderSettings().FirstWaveFor(i));
            Check(never, "Waves: with the default numbers (5 +5 points, first wave 10 +5) every enemy fits the first wave");
            var mapless = new MissionBuilderSettings { StartingPoints = 30, Enemies = settings.Enemies, Objectives = settings.Objectives, ObjectivesMin = 1, ObjectivesMax = 1, MaxObjectives = 2 };
            int onBare = 0;
            for (int seed = 0; seed < 10; seed++) onBare += MissionBuilder.Build(mapless, 5, maps, id => 0, new MissionRunState(), new System.Random(seed)).Objectives.Count;
            Check(onBare > 0, "Objectives: a map with no objective spawn points still takes them (" + onBare + " in 10 missions)");
            Check(wavesOk && gapsOk && all, "Waves: each reinforcement wave is at most 15 points (or one unit), 7-10s after the one before");
        }

        // --- A pack (Together) is never split between waves; a lone unit that doesn't fit the first wave still opens the battle.
        {
            var pack = new MissionBuilderSettings { FirstWavePoints = 6, FirstWavePointsPerMission = 0, WavePointsMin = 10, WavePointsMax = 15 };
            pack.Enemies.Add(new SpawnOption { Unit = enemies.Caster, Cost = 3 });
            pack.Enemies.Add(new SpawnOption { Unit = enemies.Wraith, Cost = 2, Together = true });
            bool whole = true, first = true; int later = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var w = MissionBuilder.Waves(pack, 0, new Dictionary<string, int> { { enemies.Caster.Id, 6 }, { enemies.Wraith.Id, 6 } }, new System.Random(seed));
                var packs = w.Where(x => x.UnitId == enemies.Wraith.Id).ToList();
                whole &= packs.Count == 1 && packs[0].Count == 6 && w.Where(x => x.UnitId == enemies.Caster.Id).Sum(x => x.Count) == 6;
                first &= w.Any(x => x.ArriveAfter == 0f) && w.Any(x => x.ArriveAfter > 0f);
                if (packs[0].ArriveAfter > 0f) later++;
            }
            Check(whole && first && later > 0 && later < 60, "Waves: a pack of 6 always comes whole (" + later + " of 60 as reinforcements)");
        }

        // --- Awaiting reinforcements: beating the first wave early doesn't win while more are on their way.
        {
            foreach (bool wait in new[] { false, true })
            {
                var p0 = U(gunner, "p", Team.Player, 0, 0); p0.MaxHealth = p0.Health = 5000f;
                var sim = DSim(p0, Dummy("e", Team.Enemy, 0, 6f, 1f));
                sim.AwaitReinforcements = wait; sim.HoldVictory = false;   // a test sim holds victory: here the rules decide
                sim.Reinforcements.ScheduleDrop(gunner, Team.Enemy, 8f);
                RunTo(sim, 4f, u => u.Id == "p" && sim.GetUnit("e").IsAlive ? UnitCommand.UseAction("p", u.Actions[0], "e") : UnitCommand.Idle(u.Id, 0.2f));
                bool deadEarly = !sim.GetUnit("e").IsAlive;
                if (!wait) Check(deadEarly && sim.Outcome == BattleOutcome.PlayerVictory, "Reinforcements: without waiting, the first wave down wins at once (" + sim.Outcome + ", dead " + deadEarly + ", " + string.Join(" ", Ev(sim, EventType.ActionResolved).Select(x => x.ActorId + "@" + x.SimTime.ToString("0.0"))) + ")");
                else Check(deadEarly && sim.Outcome == BattleOutcome.InProgress, "Reinforcements: waiting, the battle goes on until the wave due at 8s comes (" + sim.Outcome + " at 4s)");
            }
        }

        // --- The same seed builds the same mission; too few points still get the cheapest enemy.
        {
            var a = MissionBuilder.Build(settings, 3, maps, spawns, new MissionRunState(), new System.Random(11));
            var b = MissionBuilder.Build(settings, 3, maps, spawns, new MissionRunState(), new System.Random(11));
            string Sig(MissionPlan p) { return p.MapId + ":" + string.Join(",", p.Enemies.Select(e => e.UnitId + "x" + e.Count)) + "|" + string.Join(",", p.Objectives.Select(o => o.UnitId + "@" + o.SpawnPoint)); }
            var poor = new MissionBuilderSettings { StartingPoints = 0, PointsPerMission = 0, Enemies = settings.Enemies, Objectives = new List<SpawnOption>() };
            var cheap = MissionBuilder.Build(poor, 0, maps, spawns, new MissionRunState(), new System.Random(1));
            Check(Sig(a) == Sig(b) && cheap.Enemies.Count == 1 && cheap.Enemies[0].UnitId == enemies.Caster.Id && cheap.Enemies[0].Count == 1,
                "Seeded: the same mission again (" + Sig(a) + "); with 0 points, one Caster (the cheapest allowed)");
        }

        // --- Objectives' conditions: reinforcements start waves of the mission's own enemies.
        {
            var spec = new EncounterSpec();
            spec.Enemies.Add(new EnemyEntry { Unit = gunner, Count = 1 });
            spec.Rules.Add(new MissionRule { Id = MissionRules.Reinforcements, Params = new List<BehaviorParam> { new BehaviorParam("after", 1f), new BehaviorParam("every", 2f) } });
            var sim = DSim(U(gunner, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30f, 5000f));
            MissionRules.BeginAll(sim, spec);
            RunTo(sim, 3.5f, u => UnitCommand.Idle(u.Id, 0.2f));
            int dropped = sim.State.Units.Count(u => u.Id != "p" && u.Id != "e");
            Check(sim.Reinforcements.WavesRunning && dropped > 0, "Rules: an objective's reinforcements start waves of the mission's enemies (" + sim.State.Units.Count + " units by 3.5s)");
        }

        // ================================================================== Grasp
        var classes = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, squad.Forsaken };
        foreach (var c in classes) c.Id = c.DisplayName;
        var catalog = Fake.Make<ContentCatalog>(); catalog.Units = classes.ToList();
        var config = TestProgression(classes); config.EtchingsOffered = 3; config.AbilitiesOffered = 6;

        // --- Max Grasp: 100 per mission won; Etchings 20 each, taken any number of times, a fresh 3 after each.
        {
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 3);
            var m = roster.Members[1]; var def = squad.Melee;
            Progression.AwardGrasp(roster, 100);
            Progression.BeginUpgrades(roster, config, catalog);
            bool offered = m.Offer.Count == 3 && m.AbilityOffer.Count == Math.Min(6, Progression.Locked(m, def).Count);
            int took = 0;
            for (int i = 0; i < 6; i++)
            {
                var e = m.Offer.Select(config.Etching).FirstOrDefault(x => x.Scope == EtchingScope.Unit);
                if (e == null) { Progression.RedrawEtchings(roster, m, config, def); continue; }
                var before = new List<string>(m.Offer);
                if (Progression.TakeEtching(roster, m, def, e, config)) { took++; offered &= m.Offer.Count == 3 && !m.Offer.Contains(e.Id); }
            }
            int expect = Enumerable.Range(0, took).Sum(k => 20 + 10 * k);
            bool prices = m.Etchings.Select((e, k) => e.Grasp == 20 + 10 * k).All(x => x) && Progression.EtchingPrice(m, config) == 20 + 10 * took;
            Check(offered && took >= 5 && prices && Progression.MaxGrasp(m, config) == 100 && Progression.UsedGrasp(m) == expect && Progression.OverGrasp(m, config) == Math.Max(0, expect - 100),
                "Cognition: " + took + " Etchings at 20, 30, 40... (" + Progression.UsedGrasp(m) + " / 100), a fresh 3 offered after each");
        }

        // --- Form: Graft (10-30% of base, 20), Weave (+50%, 50), Amputate (-30%, +20 max), Perpetuate (locked at base, 100).
        {
            var m = new RosterMember { Class = "Fighter", Progressing = true, GraspEarned = 400 };
            var def = squad.Melee;
            var rng = new System.Random(9);
            var graft = Progression.DoRitual(m, "graft", StatId.MaxHealth, config, rng);
            var weave = Progression.DoRitual(m, "weave", StatId.MaxHealth, config, rng);
            var unit = Unit.FromDefinition(def, "f", Team.Player, Vector3.zero, null, Progression.Growth(m, config, def));
            float expect = def.MaxHealth * (1f + graft.Share + 0.5f);
            Check(graft.Share >= 0.1f && graft.Share <= 0.3f && graft.Grasp == 20 && weave.Share == 0.5f && weave.Grasp == 50 && Mathf.Abs(unit.MaxHealth - expect) < 0.01f,
                "Graft +" + (graft.Share * 100f).ToString("0") + "% and Weave +50% of base Health: " + def.MaxHealth + " -> " + unit.MaxHealth.ToString("0.#"));

            var amp = Progression.DoRitual(m, "amputate", StatId.MoveSpeed, config, rng);
            var u2 = Unit.FromDefinition(def, "f", Team.Player, Vector3.zero, null, Progression.Growth(m, config, def));
            Check(amp.Share == -0.3f && amp.Grasp == 0 && Progression.MaxGrasp(m, config) == 420 && Mathf.Abs(u2.EffectiveMoveSpeed() - def.MoveSpeed * 0.7f) < 0.01f,
                "Amputate: Movement Speed " + def.MoveSpeed + " -> " + u2.EffectiveMoveSpeed().ToString("0.##") + ", max Grasp 400 -> 420");

            // Perpetuate Health: the rituals on it go (their Grasp freed), and an Etching's +50 health no longer counts.
            m.Etchings.Add(new EtchingPick { Id = "hone_the_body", ActionId = "", SecondActionId = "", Grasp = 20 });
            int usedBefore = Progression.UsedGrasp(m);
            var perp = Progression.DoRitual(m, "perpetuate", StatId.MaxHealth, config, rng);
            var u3 = Unit.FromDefinition(def, "f", Team.Player, Vector3.zero, null, Progression.Growth(m, config, def));
            bool refused = Progression.DoRitual(m, "graft", StatId.MaxHealth, config, rng) == null;
            Check(perp != null && perp.Locks && Mathf.Abs(u3.MaxHealth - def.MaxHealth) < 0.01f && refused && Progression.UsedGrasp(m) == usedBefore - 70 + 100,
                "Perpetuate: Health back to " + u3.MaxHealth + " for good (Hone The Body's +50 ignored, no more rituals); Graft and Weave freed, 100 used");

            // Dash Distance is a Form stat (Dodge isn't): a Weave adds half the base dash.
            var fm = new RosterMember { Class = "Fighter", Progressing = true };
            var dodgeRitual = Progression.DoRitual(fm, "graft", StatId.Dodge, config, rng);
            var w = Progression.DoRitual(fm, "weave", StatId.DashDistance, config, rng);
            var fu = Unit.FromDefinition(def, "x", Team.Player, Vector3.zero, null, Progression.Growth(fm, config, def));
            Check(dodgeRitual == null && w != null && Mathf.Abs(fu.DashDistanceNow() - def.DashDistance * 1.5f) < 1e-3f,
                "Dash Distance: a Weave takes the dash " + def.DashDistance + "m -> " + fu.DashDistanceNow().ToString("0.#") + "m; Dodge takes no rituals");
        }

        // --- Ritual warning: does it overburden? A cost past the free Grasp does; Amputate never does; Perpetuate counts what it frees.
        {
            var m = new RosterMember { Class = "Fighter", Progressing = true, GraspEarned = 60 };
            var graft = config.Ritual("graft"); var weave = config.Ritual("weave"); var amp = config.Ritual("amputate"); var perp = config.Ritual("perpetuate");
            bool graftOk = !Progression.RitualOverburdens(m, graft, StatId.MaxHealth, config), weaveOk = !Progression.RitualOverburdens(m, weave, StatId.MaxHealth, config);
            bool ampOk = !Progression.RitualOverburdens(m, amp, StatId.MaxHealth, config);
            Progression.DoRitual(m, "weave", StatId.MaxHealth, config, new System.Random(1));        // 50 of 60 used
            bool graftOver = Progression.RitualOverburdens(m, graft, StatId.MaxHealth, config);     // 70 > 60
            m.GraspEarned = 100;
            bool perpFrees = !Progression.RitualOverburdens(m, perp, StatId.MaxHealth, config);    // 50 + 100 - 50 = 100 of 100
            bool perpOther = Progression.RitualOverburdens(m, perp, StatId.MoveSpeed, config);     // 150 of 100
            Check(graftOk && weaveOk && ampOk && graftOver && perpFrees && perpOther,
                "Ritual warning: Graft over the free Grasp overburdens, Amputate never; Perpetuate counts the Grasp it frees");
        }

        // --- Destroying: an ability (and the Etchings on it) or an Etching, Grasp freed, max Grasp -10 each.
        {
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 3);
            var m = roster.Members[1]; var def = squad.Melee;
            m.GraspEarned = 200;
            var a = Progression.Locked(m, def)[0];
            Progression.Learn(m, a, config);
            m.Etchings.Add(new EtchingPick { Id = "etching_of_summation", ActionId = a.Id, SecondActionId = "", Grasp = 20 });
            m.Etchings.Add(new EtchingPick { Id = "hone_the_mind", ActionId = "", SecondActionId = "", Grasp = 20 });
            int used = Progression.UsedGrasp(m);
            bool gone = Progression.DestroyAbility(m, a.Id, config);
            bool cleared = !m.Unlocked.Contains(a.Id) && m.Etchings.Count == 1 && Progression.UsedGrasp(m) == used - 30 && Progression.MaxGrasp(m, config) == 190;
            bool etch = Progression.DestroyEtching(m, 0, config) && m.Etchings.Count == 0 && Progression.UsedGrasp(m) == 0 && Progression.MaxGrasp(m, config) == 180;
            bool basic = !Progression.DestroyAbility(m, def.BasicAttack.Id, config);
            Check(gone && cleared && etch && basic && Progression.AbilityPrice(m, config) == 10,
                "Destroy: " + a.DisplayName + " (and Summation on it) frees 30, max 200 -> 190; an Etching frees 20, max -> 180; the basic attack can't be");
        }

        // --- Overburdened: 10% of the Grasp over as strain per second in battle, recovery still running.
        {
            var m = new RosterMember { Class = "Fighter", Progressing = true, GraspEarned = 0 };
            m.Etchings.Add(new EtchingPick { Id = "hone_the_mind", ActionId = "", SecondActionId = "", Grasp = 50 });
            var growth = Progression.Growth(m, config, squad.Melee);
            var trait = growth.Traits.FirstOrDefault(t => t.Id == EtchingTraits.Overburdened);
            var p = Unit.FromDefinition(squad.Melee, "p", Team.Player, Vector3.zero, null, growth);
            var q = Unit.FromDefinition(squad.Melee, "q", Team.Player, new Vector3(4f, 0f, 0f));
            p.Strain = q.Strain = 60f;
            var sim = DSim(p, q, Dummy("e", Team.Enemy, 0, 40f, 5000f));
            RunTo(sim, 4f, u => UnitCommand.Idle(u.Id, 0.2f));
            float sp = sim.GetUnit("p").Strain, sq = sim.GetUnit("q").Strain;
            float rate = trait != null ? trait.Param("per_second", 0f) : 0f;
            Check(Progression.OverburdenStrain(m, config) == 5f && Mathf.Abs(rate - 5f) < 1e-4f && sp - sq > 15f && sp - sq < 25f,
                "Overburdened: 50 over -> +" + rate + " strain/s; 4s later it holds " + (sp - sq).ToString("0.#") + " more strain than an unburdened twin (" + sp.ToString("0.#") + " vs " + sq.ToString("0.#") + ")");
        }
    }
}
