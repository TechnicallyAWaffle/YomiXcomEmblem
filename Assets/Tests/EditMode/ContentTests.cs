using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using TacticsGame.Core;
using TacticsGame.Presentation;
using static TacticsGame.ContentTests.ContentKit;

namespace TacticsGame.ContentTests
{
    /// <summary>
    /// EditMode content tests: they load the real assets (the sim tests in /Tests/SimTests use their own fixtures instead)
    /// and check that the content is consistent and that every piece of it can be played without an error. Any
    /// Debug.LogError during a test fails it (the Test Framework's LogAssert), as does an exception or a stuck battle.
    /// Run them from Window > General > Test Runner (EditMode), or `unity command test run`.
    /// </summary>
    public class ContentTests
    {
        // ------------------------------------------------------------------ asset validation

        [Test]
        public void EveryAssetPassesValidateContent()
        {
            var statuses = Resources.Load<StatusCatalog>(StatusCatalog.ResourceName);
            var errors = ContentChecks.Run(All<ActionDefinition>(), All<UnitDefinition>(), All<EtchingDefinition>(), statuses, Describe)
                                      .Where(p => p.IsError).ToList();
            Assert.IsEmpty(errors, "Validate Content errors:\n" + string.Join("\n", errors));
        }

        /// <summary>Every ability field says which section of the Inspector it belongs in.</summary>
        [Test]
        public void EveryAbilityFieldHasASection()
        {
            var missing = typeof(ActionDefinition).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                                                  .Where(f => !f.IsDefined(typeof(SectionAttribute), false)).Select(f => f.Name).ToList();
            Assert.IsEmpty(missing, "ActionDefinition fields without a [Section(...)]: " + string.Join(", ", missing));
        }

        /// <summary>INSANITY is MADNESS with no side: its numbers (BattleRules.Madness) are the ones the MADNESS abilities apply.</summary>
        [Test]
        public void InsanityHasMadnessNumbers()
        {
            var rules = BattleTuning.Shipped().Madness;
            var off = new List<string>();
            foreach (var a in All<ActionDefinition>())
                foreach (var s in a.TargetStatusesOnHit)
                    if (s != null && s.Id == StatusIds.Madness &&
                        !(Mathf.Approximately(s.Total(StatId.ActionSpeed, true), rules.ActionSpeed) && Mathf.Approximately(s.Total(StatId.MoveSpeed, true), rules.MoveSpeed) &&
                          Mathf.Approximately(s.Total(StatId.Dodge, true), rules.Dodge) && Mathf.Approximately(s.Force, rules.Force))) off.Add(a.name);
            Assert.IsEmpty(off, "MADNESS that differs from BattleRules.Madness (INSANITY's numbers): " + string.Join(", ", off));
        }

        /// <summary>Etchings whose wording gives a number on purpose.</summary>
        private static readonly string[] NumberInWords = { "void_move" };

        /// <summary>An Etching's numbers are in its popup, not its Description: none has a digit (but NumberInWords), and every
        /// Param its rule reads has a line (EtchingNumbers).</summary>
        [Test]
        public void EtchingNumbersAreInTheirPopups()
        {
            var problems = new List<string>();
            foreach (var e in All<EtchingDefinition>())
            {
                if ((e.Description ?? "").Any(char.IsDigit) && !NumberInWords.Contains(e.Id)) problems.Add(e.Name + ": a number in its Description");
                foreach (var p in EtchingNumbers.Of(e).Unread()) problems.Add(e.Name + ": no popup line for " + p);
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        /// <summary>A class's passives show on the class selection screen: each has its text and a slot for its icon.</summary>
        [Test]
        public void ClassPassivesCanBeShown()
        {
            var catalog = Resources.Load<PassiveCatalog>(PassiveCatalog.ResourceName);
            Assert.IsNotNull(catalog, "no Resources/" + PassiveCatalog.ResourceName);
            var problems = new List<string>();
            foreach (var u in All<CampaignDefinition>().SelectMany(c => c.Classes).Where(u => u != null).Distinct())
                foreach (var id in u.Passives.Where(p => !PassiveDisplay.IsHidden(p)))
                {
                    if (string.IsNullOrEmpty(PassiveDisplay.DescriptionOf(id))) problems.Add(u.DisplayName + ": no text for " + id + " (PassiveDisplay)");
                    if (!catalog.Passives.Exists(p => p.Id == id)) problems.Add(u.DisplayName + ": no icon slot for " + id + " (PassiveCatalog)");
                }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        /// <summary>An ability's popups show the ones it casts or opens too (RelatedAbilities).</summary>
        [Test]
        public void AbilitiesShowWhatTheyCastAndOpen()
        {
            var all = All<ActionDefinition>();
            foreach (var pair in new[] { "lead>follow", "berserk>blind_rampage", "predestination>closure", "opening_theorem>conjecture", "karraerms_hedron>omen", "destiny_closes_in>witness_to_the_end" })
            {
                var ids = pair.Split('>');
                var related = RelatedAbilities.Of(all.First(a => a.Id == ids[0])).Select(r => r.Def.Id).ToList();
                Assert.Contains(ids[1], related, ids[0] + " doesn't show " + ids[1]);
            }
        }

        [Test]
        public void ClassListsAgree()
        {
            var campaigns = All<CampaignDefinition>();
            Assert.IsNotEmpty(campaigns, "no CampaignDefinition asset");
            var errors = campaigns.SelectMany(c => ContentChecks.Classes(c, c.Classes, c.Squad, Catalog, c.Progression, Describe)).ToList();
            Assert.IsEmpty(errors, "Class lists disagree:\n" + string.Join("\n", errors));
        }

        /// <summary>Every player class has its starter, followup and finisher for an execution (ExecutionSystem).</summary>
        [Test]
        public void EveryClassTakesPartInExecutions()
        {
            var without = Classes().Where(c => !c.CanExecute).Select(c => c.name).ToList();
            Assert.IsEmpty(without, "Without all three execution abilities: " + string.Join(", ", without));
        }

        /// <summary>The basic attack stays on key 1 while one of its linked stages is open (Scepter of Tyranny showing Scepter
        /// of Neglect or Insanity): the slot is the basic attack's, whatever stage it shows (OrderInputState.Slots).</summary>
        [Test]
        public void BasicAttackKeepsKeyOneThroughItsStages()
        {
            var errors = new List<string>();
            foreach (var cls in Classes())
            {
                if (cls.BasicAttack == null) continue;
                var u = Unit.FromDefinition(cls, "me", Team.Player, Vector3.zero);
                var basic = u.Actions.Find(a => a != null && a.Id == u.BasicAttackId);
                if (basic == null) continue;
                var stages = new List<ActionDefinition>();
                for (var at = basic; at != null && stages.Count < 8; )
                {
                    var next = OrderInputState.StagesOf(at).FirstOrDefault(f => f.RequiresLink && u.Actions.Contains(f) && !stages.Contains(f));
                    if (next != null) stages.Add(next);
                    at = next;
                }
                foreach (var stage in stages)
                {
                    u.LinkedOpen.Clear();
                    u.LinkedOpen.Add(stage.Id);
                    var first = OrderInputState.Slots(u).FirstOrDefault();
                    if (first != stage) errors.Add(Describe(cls) + ": with " + stage.Id + " open, key 1 is " + (first != null ? first.Id : "nothing"));
                }
            }
            Assert.IsEmpty(errors, string.Join("\n", errors));
        }

        /// <summary>What a unit says it costs (UnitDefinition.PointCost, which the AI reads) is what the mission builder charges for it.</summary>
        [Test]
        public void PointCostsMatchTheMissionBuilder()
        {
            var errors = All<MissionBuilderDefinition>().SelectMany(b => b.Settings.Enemies).Where(o => o.Unit != null && o.Unit.PointCost != o.Cost)
                                                        .Select(o => Describe(o.Unit) + ": Point Cost " + o.Unit.PointCost + ", mission builder " + o.Cost).ToList();
            Assert.IsEmpty(errors, string.Join("\n", errors));
        }

        // ------------------------------------------------------------------ every ability of every class, once

        public static IEnumerable<TestCaseData> ClassAbilities()
        {
            foreach (var c in Classes())
                foreach (var a in Kit(c))
                    yield return new TestCaseData(c, a).SetName("Ability " + ContentCatalog.IdOf(c) + " / " + a.Id);
        }

        /// <summary>The class uses the ability once on a standing enemy (or itself, an ally, a point, two units) and the
        /// battle runs on for a few seconds: no error, nothing stuck, and the ability started. What it needs first (a
        /// required status, the Diverged form) it is given as the battle starts (ContentKit.Prepare).</summary>
        [TestCaseSource(nameof(ClassAbilities))]
        public void ClassUsesAbility(UnitDefinition cls, ActionDefinition ability)
        {
            string refused;
            int starts = UseOnce(cls, ability, null, out refused);
            Assert.That(starts > 0, "not started against a standing dummy" + (refused != null ? ": " + refused : "") + ".");
        }

        /// <summary>
        /// A battle of 'unit' (class 'cls', with 'growth') against a tough enemy standing 5m away and with a tough ally 2m to
        /// its side; it uses 'ability' at its first decision, and waits from then on. Returns how often the ability
        /// started; 'refused' is why the sim refused the order, if it did.
        /// </summary>
        public static int UseOnce(UnitDefinition cls, ActionDefinition ability, SquadSlot slot, out string refused, float seconds = 8f)
        {
            var state = new BattleState();
            var me = slot != null ? Campaign.MakeUnit(slot, "me", Vector3.zero) : Unit.FromDefinition(cls, "me", Team.Player, Vector3.zero);
            state.Units.Add(me);
            var ally = Dummy(cls, "ally", Team.Player, new Vector3(2f, 0f, 0f));
            var foe = Dummy(cls, "foe", Team.Enemy, new Vector3(0f, 0f, 5f));
            state.Units.Add(ally);
            state.Units.Add(foe);
            var sim = NewBattle(state, 7, new Idle());
            Prepare(sim, sim.GetUnit("me"), ability, sim.GetUnit("foe"), sim.GetUnit("ally"));
            sim.HoldVictory = true;
            bool used = false; string why = null;
            Run(sim, seconds, (u, d) =>
            {
                if (u.Id != "me") return UnitCommand.Wait(u.Id, 0.5f);
                if (used) { if (d.Reason != null && why == null) why = d.Reason; return UnitCommand.Wait(u.Id, 0.5f); }
                used = true;
                return Use(u, ability, sim.GetUnit("foe"), sim.GetUnit("ally"));
            });
            refused = why;
            return Starts(sim, "me", ability.Id);
        }

        // ------------------------------------------------------------------ every mission, played out

        public static IEnumerable<TestCaseData> Missions()
        {
            foreach (var c in All<CampaignDefinition>())
                for (int i = 0; i < c.MissionCount; i++)
                    yield return new TestCaseData(c, i).SetName("Mission " + c.name + " #" + (i + 1));
        }

        /// <summary>The mission is set out as the launcher sets it (the campaign's starting squad, the enemies, the
        /// objectives, later waves, Temperance, mission rules) and played by the AI on both sides to its end or a time cap.</summary>
        [TestCaseSource(nameof(Missions))]
        public void MissionPlaysOut(CampaignDefinition campaign, int index)
        {
            const float Cap = 150f;
            var catalog = Catalog;
            var roster = TacticsGame.Core.Progression.NewCampaign(campaign.Squad, campaign.Progression, LoadoutStart.Default, 1);
            var encounter = campaign.Mission(index, roster, catalog);
            Assert.IsNotNull(encounter, "mission " + (index + 1) + " has no encounter");
            var spec = encounter.Spec;
            var map = encounter.Map;

            var state = new BattleState();
            var squad = Campaign.Squad(roster, catalog, campaign.Progression);
            Assert.IsNotEmpty(squad, "no squad could be made from the campaign's Squad list");
            for (int i = 0; i < squad.Count; i++)
                state.Units.Add(Campaign.MakeUnit(squad[i], "p" + i, Spot(map, Team.Player, i, squad.Count)));
            var enemies = Campaign.Enemies(spec);
            var now = enemies.Where(e => e.ArriveAfter <= 0f).ToList();
            for (int i = 0; i < now.Count; i++)
                state.Units.Add(Unit.FromDefinition(now[i].Definition, "e" + i, now[i].Side, Spot(map, Team.Enemy, i, now.Count)));
            if (spec.Objectives != null)
                for (int i = 0; i < spec.Objectives.Count; i++)
                {
                    var o = spec.Objectives[i];
                    if (o == null || o.Unit == null || o.Unit.Bodiless) continue;
                    var at = map != null && o.SpawnPoint < map.ObjectiveSpawns.Count ? map.ObjectiveSpawns[o.SpawnPoint] : Spot(map, Team.Enemy, i, spec.Objectives.Count) * 0.5f;
                    state.Units.Add(Unit.FromDefinition(o.Unit, "o" + i, o.Side, at));
                }
            if (map != null && map.Blockout != null && map.Heights != null && !map.Heights.IsEmpty) state.Terrain = new TerrainMap { Grid = map.Heights };

            var sim = NewBattle(state, 3 + index);
            foreach (var e in enemies.Where(e => e.ArriveAfter > 0f)) sim.Reinforcements.ScheduleDrop(e.Definition, e.Side, e.ArriveAfter);
            var waves = spec.Waves;
            if (waves != null && waves.Pool != null && waves.Pool.Count > 0)
                sim.Reinforcements.StartWaves(waves.Pool, Team.Enemy, waves.FirstAfter, waves.Every, waves.PerWave, waves.MaxUp);
            if (map != null) { sim.State.Terrain.AreaMax = map.GroundSize / 2f; sim.State.Terrain.AreaMin = -map.GroundSize / 2f; }
            if (spec.Temperance != null && spec.Temperance.Enabled) sim.Temperance.Start(spec.Temperance.ArriveAfter);
            sim.AwaitReinforcements = spec.AwaitReinforcements;
            MissionRules.BeginAll(sim, spec);

            Run(sim, Cap);
            Assert.That(sim.Outcome != BattleOutcome.InProgress || sim.Now >= Cap - 0.5f, "the battle stopped at " + sim.Now.ToString("0.0") + "s without an outcome");
            var squadIds = new HashSet<string>(state.Units.Where(u => u.Team == Team.Player).Select(u => u.Id));
            var squadUses = sim.Timeline.Events.Where(e => e.Type == TacticsGame.Core.EventType.ActionStarted && squadIds.Contains(e.ActorId))
                                               .Select(e => ((ActionStartedInfo)e.Payload).ActionId).Where(id => id != "wait" && id != "idle").ToList();
            Debug.Log(encounter.Title + ": " + sim.Outcome + " at " + sim.Now.ToString("0.0") + "s; the squad used " + squadUses.Count + " abilities ("
                      + string.Join(", ", squadUses.Distinct().Take(12)) + ")");
        }

        /// <summary>Where the i-th of 'count' units of 'team' starts: the map's spawn for it, else a row on its side.</summary>
        private static Vector3 Spot(MapTemplate map, Team team, int i, int count)
        {
            var spawns = map != null ? map.Spawns(team) : null;
            if (spawns != null && spawns.Count > 0) return spawns[i % spawns.Count] + (i >= spawns.Count ? new Vector3(1.5f * (i / spawns.Count), 0f, 0f) : Vector3.zero);
            return new Vector3((i - (count - 1) / 2f) * 2.5f, 0f, team == Team.Player ? -12f : 12f);
        }

        // ------------------------------------------------------------------ every Etching on everything it can go on

        public static IEnumerable<TestCaseData> Etchings()
        {
            foreach (var e in All<EtchingDefinition>())
                yield return new TestCaseData(e).SetName("Etching " + e.Id);
        }

        /// <summary>
        /// The Etching is taken by each class it can go on, on each ability it allows (a pair: that ability and the next it
        /// allows; a unit one: once), and a short battle is played with it: the ability used once (a unit one: the class
        /// played by the AI). No error and nothing stuck.
        /// </summary>
        [TestCaseSource(nameof(Etchings))]
        public void EtchingApplies(EtchingDefinition etching)
        {
            var config = Progression();
            Assert.IsNotNull(config, "no campaign has a Progression config");
            var catalog = Catalog;
            int battles = 0;
            foreach (var cls in Classes())
            {
                var probe = Member(cls, config);
                if (!TacticsGame.Core.Progression.CanBeEtched(probe.m, cls, etching)) continue;
                if (etching.Scope == EtchingScope.Unit)
                {
                    var slot = Etched(cls, config, catalog, etching, null, null);
                    var state = new BattleState();
                    state.Units.Add(Campaign.MakeUnit(slot, "me", Vector3.zero));
                    state.Units.Add(Dummy(cls, "foe", Team.Enemy, new Vector3(0f, 0f, 6f)));
                    var sim = NewBattle(state, 5, new Idle());
                    sim.HoldVictory = true;
                    Run(sim, 6f);
                    battles++;
                    continue;
                }
                var allowed = TacticsGame.Core.Progression.Etchable(probe.m, cls, etching);
                for (int i = 0; i < allowed.Count; i++)
                {
                    var a = allowed[i];
                    var second = etching.Scope == EtchingScope.TwoAbilities ? allowed[(i + 1) % allowed.Count] : null;
                    var slot = Etched(cls, config, catalog, etching, a, second);
                    string refused;
                    UseOnce(cls, a, slot, out refused, 5f);
                    battles++;
                }
            }
            if (battles == 0) Assert.Ignore("no class can take it.");
        }

        /// <summary>A member of 'cls' with every class ability unlocked, alone in a roster.</summary>
        private static (SquadRoster roster, RosterMember m) Member(UnitDefinition cls, ProgressionConfig config)
        {
            var roster = new SquadRoster { Seed = 1 };
            var m = TacticsGame.Core.Progression.AddMember(roster, cls, config, LoadoutStart.Default, new System.Random(1));
            foreach (var a in cls.Actions) if (a != null && a != cls.BasicAttack && !m.Unlocked.Contains(a.Id)) m.Unlocked.Add(a.Id);
            return (roster, m);
        }

        /// <summary>The squad slot of a fresh member of 'cls' who has taken 'e' (on 'a', and 'second' for a pair).</summary>
        private static SquadSlot Etched(UnitDefinition cls, ProgressionConfig config, ContentCatalog catalog, EtchingDefinition e, ActionDefinition a, ActionDefinition second)
        {
            var (roster, m) = Member(cls, config);
            m.Offer.Clear(); m.Offer.Add(e.Id);
            bool took = TacticsGame.Core.Progression.TakeEtching(roster, m, cls, e, config, a != null ? a.Id : null, second != null ? second.Id : null);
            Assert.IsTrue(took, e.Id + " couldn't be taken by " + ContentCatalog.IdOf(cls) + (a != null ? " on " + a.Id : "") + (second != null ? " and " + second.Id : ""));
            var slot = Campaign.Squad(roster, catalog, config).FirstOrDefault(s => s.Member == m);
            Assert.IsNotNull(slot, ContentCatalog.IdOf(cls) + " is not in the content catalog");
            return slot;
        }
    }
}
