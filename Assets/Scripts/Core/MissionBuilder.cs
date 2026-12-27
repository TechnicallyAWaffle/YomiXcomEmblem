using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    // ------------------------------------------------------------------ what the builder can spawn

    /// <summary>
    /// One enemy or map objective the mission builder may spawn (MissionBuilderSettings.Enemies / Objectives): what it costs
    /// out of the mission's points, how many come when it is picked, how long it sits out after a mission it was in, and
    /// from which mission on it can show up. An objective's Rules are conditions it puts on the mission (MissionRules).
    /// </summary>
    [System.Serializable]
    public class SpawnOption
    {
        public UnitDefinition Unit;
        [Tooltip("Points each one costs out of the mission's budget.")]
        [Range(1, 10)] public int Cost = 3;
        [Tooltip("When picked, at least this many come (skipped if that many don't fit the points left).")]
        [Min(1)] public int MinCount = 1;
        [Tooltip("At most this many in one mission.")]
        [Min(1)] public int MaxCount = 3;
        [Tooltip("Missions it sits out after one it was in (0: it can come every mission).")]
        [Min(0)] public int MissionCooldown = 0;
        [Tooltip("Missions the squad must have got through before it can come (0: from the first).")]
        [Min(0)] public int MinimumMissionLevel = 0;
        [Tooltip("Enemies: only comes to a mission with an objective standing on the map (one it can guard), and is there from the start.")]
        public bool NeedsObjective;
        [Tooltip("Enemies: all of them come in the same wave.")]
        public bool Together;
        [Tooltip("Objectives: conditions it puts on the mission it is in (MissionRules: reinforcements, ...).")]
        public List<MissionRule> Rules = new List<MissionRule>();

        public string UnitId { get { return ContentCatalog.IdOf(Unit); } }
    }

    /// <summary>A condition put on a mission (by an objective in it): a MissionRules id and its numbers.</summary>
    [System.Serializable]
    public class MissionRule
    {
        [Tooltip("A MissionRules id: reinforcements.")]
        public string Id = "";
        public List<BehaviorParam> Params = new List<BehaviorParam>();

        public float Param(string key, float fallback)
        {
            if (Params != null) foreach (var p in Params) if (p.Key == key) return p.Value;
            return fallback;
        }
    }

    /// <summary>The mission builder's numbers (MissionBuilderDefinition holds them with the maps).</summary>
    [System.Serializable]
    public class MissionBuilderSettings
    {
        [Tooltip("Points the first mission is built with.")]
        [Min(0)] public int StartingPoints = 5;
        [Tooltip("Points added for every mission after the first.")]
        [Min(0)] public int PointsPerMission = 5;
        [Tooltip("Objectives a mission gets, at random in this range (also capped by Max Objectives, the map's objective spawn points and the points).")]
        [Min(0)] public int ObjectivesMin = 0;
        [Min(0)] public int ObjectivesMax = 1;
        [Tooltip("The most objectives a mission can ever have, whatever the range above says.")]
        [Min(0)] public int MaxObjectives = 2;
        public List<SpawnOption> Objectives = new List<SpawnOption>();
        public List<SpawnOption> Enemies = new List<SpawnOption>();

        [Header("Waves")]
        [Tooltip("Enemy points on the field at the start of the first mission; past them, enemies come as reinforcements.")]
        [Min(0)] public int FirstWavePoints = 10;
        [Tooltip("First-wave points added for every mission after the first. Below Points Per Mission, later missions get " +
                 "more reinforcement waves; at or above it, every enemy fits the first wave.")]
        [Min(0)] public int FirstWavePointsPerMission = 5;
        [Tooltip("Each reinforcement wave takes the next this-many points of enemies (rolled per wave in this range).")]
        [Min(1)] public int WavePointsMin = 10;
        [Min(1)] public int WavePointsMax = 15;
        [Tooltip("Seconds after the wave before it that a reinforcement wave drops in (rolled per wave in this range; the first: after the battle starts).")]
        [Min(0f)] public float WaveDelayMin = 7f;
        [Min(0f)] public float WaveDelayMax = 10f;

        /// <summary>The points mission 'index' (0: the first) is built with.</summary>
        public int PointsFor(int index) { return StartingPoints + PointsPerMission * Mathf.Max(0, index); }

        /// <summary>The enemy points on the field when mission 'index' starts.</summary>
        public int FirstWaveFor(int index) { return FirstWavePoints + FirstWavePointsPerMission * Mathf.Max(0, index); }
    }

    // ------------------------------------------------------------------ what it built (saved on the roster)

    /// <summary>Some of one unit in a built mission, in one wave: on the field at the start (ArriveAfter 0) or dropped in then.</summary>
    [System.Serializable]
    public class PlannedUnit
    {
        public string UnitId;
        public int Count;
        public float ArriveAfter;
    }

    /// <summary>A map objective in a built mission, at one of its map's objective spawn points.</summary>
    [System.Serializable]
    public class PlannedObjective
    {
        public string UnitId;
        public int SpawnPoint;       // -1: none (a bodiless objective)
        public string CarrierUnitId; // an objective one of the enemies carries (Fifth Notion): that enemy's kind
    }

    /// <summary>A mission the builder made: its map, its points, who is in it. Saved, so a reload fights the same one.</summary>
    [System.Serializable]
    public class MissionPlan
    {
        public int MissionIndex = -1;
        public string MapId;
        public int Points, PointsSpent;
        public List<PlannedUnit> Enemies = new List<PlannedUnit>();
        public List<PlannedObjective> Objectives = new List<PlannedObjective>();
    }

    /// <summary>A unit sitting out missions (SpawnOption.MissionCooldown): it can come again from mission index 'From'.</summary>
    [System.Serializable]
    public class SpawnCooldown
    {
        public string UnitId;
        public int From;
    }

    /// <summary>What the builder remembers across a run: the maps not used yet this round, who is sitting out, the mission made.</summary>
    [System.Serializable]
    public class MissionRunState
    {
        public List<string> MapBag = new List<string>();
        public List<SpawnCooldown> Cooldowns = new List<SpawnCooldown>();
        public MissionPlan Plan;
        /// <summary>The map the next mission built is on, instead of one drawn from the bag (the dev tools set it); used once. Null: none.</summary>
        public string MapOverride;

        public bool OnCooldown(string unitId, int missionIndex)
        {
            var c = Cooldowns.Find(x => x.UnitId == unitId);
            return c != null && missionIndex < c.From;
        }

        public void SitOut(string unitId, int missionIndex, int missions)
        {
            if (missions <= 0) return;
            Cooldowns.RemoveAll(x => x.UnitId == unitId);
            Cooldowns.Add(new SpawnCooldown { UnitId = unitId, From = missionIndex + 1 + missions });
        }
    }

    // ------------------------------------------------------------------ the builder

    /// <summary>
    /// Builds a mission out of points: a map drawn from a bag (each map once a round, then the bag refills), then a random
    /// number of objectives (ObjectivesMin..Max, at most MaxObjectives, as the map's objective spawn points (any number on a
    /// map with none) and the points allow, always leaving enough for the cheapest enemy), then the rest of the points spent on a random spread of
    /// enemies, split into a first wave and reinforcements (Waves). A unit is only picked if it is past its minimum mission level and off
    /// cooldown; picked, it comes at least MinCount strong and at most MaxCount. Everything used then sits out its cooldown.
    /// Objectives take turns by category (UnitDefinition.Category): with two, one is an Objective and the other a Disruptor.
    /// One that needs an objective (NeedsObjective) is only picked once one stands on the map.
    /// </summary>
    public static class MissionBuilder
    {
        /// <param name="missionIndex">0 for the first mission (also how many the squad has got through).</param>
        /// <param name="mapIds">Every map it may use.</param>
        /// <param name="objectiveSpawns">How many objective spawn points a map (by id) has.</param>
        public static MissionPlan Build(MissionBuilderSettings settings, int missionIndex, IList<string> mapIds, System.Func<string, int> objectiveSpawns,
                                        MissionRunState run, System.Random rng)
        {
            var plan = new MissionPlan { MissionIndex = missionIndex, Points = settings.PointsFor(missionIndex) };
            plan.MapId = DrawMap(mapIds, run, rng);
            int left = plan.Points;

            // ---- objectives first, leaving enough for the cheapest enemy that may come
            int reserve = int.MaxValue;
            foreach (var o in settings.Enemies)
                if (Eligible(o, missionIndex, run) && !o.NeedsObjective) reserve = Mathf.Min(reserve, o.Cost * Mathf.Min(Mathf.Max(1, o.MinCount), Mathf.Max(1, o.MaxCount)));
            if (reserve == int.MaxValue) reserve = 0;
            int slots = plan.MapId != null && objectiveSpawns != null ? Mathf.Max(0, objectiveSpawns(plan.MapId)) : 0;
            int lo = Mathf.Min(settings.ObjectivesMin, settings.ObjectivesMax), hi = Mathf.Max(settings.ObjectivesMin, settings.ObjectivesMax);
            // A map with no objective spawn points still takes them: the launcher stands each on the enemy side
            // (BattleLauncher.ObjectiveSpawn, a SpawnPoint past the map's).
            if (slots == 0 && plan.MapId != null) slots = hi;
            // Objectives with a body each take a spawn point; bodiless ones (Fifth Notion) take none.
            int wanted = Mathf.Min(rng.Next(lo, hi + 1), settings.MaxObjectives);
            var taken = new Dictionary<string, int>();
            var spawnPoints = new List<int>();
            for (int i = 0; i < slots; i++) spawnPoints.Add(i);
            var enemyCounts = new Dictionary<string, int>();
            var firstWave = new List<string>();   // carriers and guards: on the field from the start
            var inCategory = new int[System.Enum.GetValues(typeof(ObjectiveCategory)).Length];   // how many of each it has so far
            while (plan.Objectives.Count < wanted)
            {
                SpawnOption carrier;
                var option = PickObjective(settings, missionIndex, run, taken, inCategory, left, reserve, spawnPoints.Count, rng, out carrier);
                if (option == null) break;
                int category = (int)option.Unit.Category;
                if (carrier != null)
                {
                    // Assigned to one of the mission's enemies: that enemy comes (at its MinCount), and the objective costs its
                    // own points plus its share of the carrier's. One with a body (a Totalizer) stands on a spawn point too.
                    int cn = Mathf.Min(Mathf.Max(1, carrier.MinCount), Mathf.Max(1, carrier.MaxCount)), spot = -1;
                    if (!option.Unit.Bodiless)
                    {
                        int k = rng.Next(spawnPoints.Count);
                        spot = spawnPoints[k];
                        spawnPoints.RemoveAt(k);
                    }
                    plan.Objectives.Add(new PlannedObjective { UnitId = option.UnitId, SpawnPoint = spot, CarrierUnitId = carrier.UnitId });
                    inCategory[category]++;
                    Count(enemyCounts, carrier.UnitId, cn);
                    if (!firstWave.Contains(carrier.UnitId)) firstWave.Add(carrier.UnitId);
                    Count(taken, option.UnitId, 1);
                    left -= CarrierObjectiveCost(option, carrier) + carrier.Cost * cn;
                    continue;
                }
                var planned = new PlannedObjective { UnitId = option.UnitId, SpawnPoint = -1 };
                if (!option.Unit.Bodiless)
                {
                    int k = rng.Next(spawnPoints.Count);
                    planned.SpawnPoint = spawnPoints[k];
                    spawnPoints.RemoveAt(k);
                }
                plan.Objectives.Add(planned);   // one at a time: the next is the other category's
                inCategory[category]++;
                Count(taken, option.UnitId, 1);
                left -= option.Cost;
            }

            // ---- the rest on enemies, one pick at a time
            bool standing = plan.Objectives.Exists(o => o.SpawnPoint >= 0);
            var pool = settings.Enemies.FindAll(o => o != null && (standing || !o.NeedsObjective));
            while (true)
            {
                var option = Pick(pool, missionIndex, run, enemyCounts, left, int.MaxValue, rng);
                if (option == null) break;
                int n = enemyCounts.ContainsKey(option.UnitId) ? 1 : option.MinCount;
                Count(enemyCounts, option.UnitId, n);
                if (option.NeedsObjective && !firstWave.Contains(option.UnitId)) firstWave.Add(option.UnitId);
                left -= option.Cost * n;
            }
            // A mission always has someone to fight: too few points for anyone, the cheapest who may come.
            if (enemyCounts.Count == 0)
            {
                SpawnOption cheapest = null;
                foreach (var o in pool)
                    if (Eligible(o, missionIndex, run) && (cheapest == null || o.Cost < cheapest.Cost)) cheapest = o;
                if (cheapest != null) { enemyCounts[cheapest.UnitId] = 1; left -= cheapest.Cost; }
            }
            plan.Enemies = Waves(settings, missionIndex, enemyCounts, rng, firstWave);
            plan.PointsSpent = plan.Points - left;

            // ---- whoever came sits out its cooldown
            foreach (var o in settings.Objectives) if (o != null && o.Unit != null && taken.ContainsKey(o.UnitId)) run.SitOut(o.UnitId, missionIndex, o.MissionCooldown);
            foreach (var o in settings.Enemies) if (o != null && o.Unit != null && enemyCounts.ContainsKey(o.UnitId)) run.SitOut(o.UnitId, missionIndex, o.MissionCooldown);
            run.Plan = plan;
            return plan;
        }

        /// <summary>
        /// Split the enemies into waves: in a random order, they fill the first wave (on the field at the start) up to
        /// FirstWaveFor(missionIndex) points; the rest come as reinforcements, each wave the next WavePointsMin..Max points of
        /// them (at least one), dropping in WaveDelayMin..Max seconds after the wave before. Those that come Together aren't split.
        /// </summary>
        /// <param name="firstWave">Kinds one of which must be on the field from the start (an objective's carrier or guard).</param>
        public static List<PlannedUnit> Waves(MissionBuilderSettings settings, int missionIndex, Dictionary<string, int> counts, System.Random rng, IList<string> firstWave = null)
        {
            var order = new List<SpawnOption>();
            foreach (var o in settings.Enemies)   // the pool's order, then shuffled with the seeded rng: the same split every time
            {
                int n;
                if (o == null || o.Unit == null || !counts.TryGetValue(o.UnitId, out n) || order.Exists(x => x.UnitId == o.UnitId)) continue;
                for (int i = 0; i < n; i++) order.Add(o);
            }
            for (int i = order.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); var t = order[i]; order[i] = order[j]; order[j] = t; }
            if (firstWave != null)   // one of each carrier to the front of the queue: the first wave takes it
                for (int f = 0; f < firstWave.Count; f++)
                {
                    int at0 = order.FindIndex(x => x.UnitId == firstWave[f]);
                    if (at0 > f) { var t = order[at0]; order.RemoveAt(at0); order.Insert(Mathf.Min(f, order.Count), t); }
                }

            for (int i = 0; i < order.Count; i++)   // a pack queues up behind its first, and is taken whole
            {
                var o = order[i];
                if (!o.Together || (i > 0 && order[i - 1] == o)) continue;
                int n = order.RemoveAll(x => x == o);
                for (int j = 0; j < n; j++) order.Insert(i, o);
            }

            var waves = new List<PlannedUnit>();
            int k = 0, budget = settings.FirstWaveFor(missionIndex);
            float at = 0f;
            while (k < order.Count)
            {
                int spent = 0;
                // Whoever fits the wave's points (a wave always takes at least one, or one pack).
                while (k < order.Count)
                {
                    int n = order[k].Together ? counts[order[k].UnitId] : 1;
                    if (spent > 0 && spent + order[k].Cost * n > budget) break;
                    spent += order[k].Cost * n;
                    var into = waves.Find(w => w.UnitId == order[k].UnitId && Mathf.Abs(w.ArriveAfter - at) < 1e-3f);
                    if (into != null) into.Count += n; else waves.Add(new PlannedUnit { UnitId = order[k].UnitId, Count = n, ArriveAfter = at });
                    k += n;
                }
                if (k >= order.Count) break;
                float lo = Mathf.Min(settings.WaveDelayMin, settings.WaveDelayMax), hi = Mathf.Max(settings.WaveDelayMin, settings.WaveDelayMax);
                at += lo + (float)rng.NextDouble() * (hi - lo);
                at = Mathf.Round(at * 10f) / 10f;
                int plo = Mathf.Min(settings.WavePointsMin, settings.WavePointsMax), phi = Mathf.Max(settings.WavePointsMin, settings.WavePointsMax);
                budget = rng.Next(plo, phi + 1);
            }
            return waves;
        }

        /// <summary>A map out of the bag (refilled with every map once it runs out), taken out of it.</summary>
        public static string DrawMap(IList<string> mapIds, MissionRunState run, System.Random rng)
        {
            if (mapIds == null || mapIds.Count == 0) return null;
            run.MapBag.RemoveAll(id => !mapIds.Contains(id));   // maps no longer in the pool
            if (run.MapBag.Count == 0) foreach (var id in mapIds) if (!string.IsNullOrEmpty(id) && !run.MapBag.Contains(id)) run.MapBag.Add(id);
            if (!string.IsNullOrEmpty(run.MapOverride))
            {
                string chosen = run.MapOverride;
                run.MapOverride = null;
                if (mapIds.Contains(chosen)) { run.MapBag.Remove(chosen); return chosen; }   // taken out of the bag as if drawn
            }
            if (run.MapBag.Count == 0) return null;
            int k = rng.Next(run.MapBag.Count);
            string map = run.MapBag[k];
            run.MapBag.RemoveAt(k);
            return map;
        }

        /// <summary>
        /// Move a plan already made onto another map, keeping its enemies and objectives: each objective with a body gets one
        /// of the new map's spawn points (at random, none twice). More of them than points: the rest take a SpawnPoint past
        /// the map's, which the launcher stands on the enemy side (as on a map with none).
        /// </summary>
        public static void Remap(MissionPlan plan, string mapId, int objectiveSpawns, System.Random rng)
        {
            plan.MapId = mapId;
            var free = new List<int>();
            for (int i = 0; i < objectiveSpawns; i++) free.Add(i);
            int past = Mathf.Max(0, objectiveSpawns);
            foreach (var o in plan.Objectives)
            {
                if (o.SpawnPoint < 0) continue;   // bodiless or carried: no point
                if (free.Count == 0) { o.SpawnPoint = past++; continue; }
                int k = rng.Next(free.Count);
                o.SpawnPoint = free[k];
                free.RemoveAt(k);
            }
        }

        /// <summary>Can 'o' come in mission 'missionIndex' at all: past its minimum level, off cooldown?</summary>
        public static bool Eligible(SpawnOption o, int missionIndex, MissionRunState run)
        {
            return o != null && o.Unit != null && missionIndex >= o.MinimumMissionLevel && !run.OnCooldown(o.UnitId, missionIndex);
        }

        /// <summary>A random option that can still come and fits: a new one at its MinCount (within 'room'), one already in at one more.</summary>
        private static SpawnOption Pick(List<SpawnOption> pool, int missionIndex, MissionRunState run, Dictionary<string, int> counts, int points, int room, System.Random rng)
        {
            var fits = new List<SpawnOption>();
            foreach (var o in pool)
            {
                if (!Eligible(o, missionIndex, run) || fits.Exists(f => f.UnitId == o.UnitId)) continue;
                int have;
                counts.TryGetValue(o.UnitId, out have);
                int max = Mathf.Max(1, o.MaxCount);
                if (have >= max) continue;
                int need = have > 0 ? 1 : Mathf.Min(Mathf.Max(1, o.MinCount), max);
                if (need > room || o.Cost * need > points) continue;
                fits.Add(o);
            }
            return fits.Count > 0 ? fits[rng.Next(fits.Count)] : null;
        }

        /// <summary>What a carried objective 'o' (UnitDefinition.CarrierMinCost) costs with 'carrier' carrying it: its own points
        /// plus its CarrierCostShare of the carrier's, rounded up (the carrier's own cost is paid as an enemy).</summary>
        public static int CarrierObjectiveCost(SpawnOption o, SpawnOption carrier)
        {
            return o.Cost + Mathf.CeilToInt(carrier.Cost * o.Unit.CarrierCostShare - 1e-4f);
        }

        /// <summary>
        /// A random objective that can come and fits: one with a body needs a free spawn point and its points (out of
        /// 'left' less 'reserve', what the cheapest enemy needs); a carried one (Fifth Notion) needs an eligible enemy costing
        /// at least its CarrierMinCost that fits 'left' with it ('carrier': the one picked), and comes once a mission. Only
        /// from the category the mission has fewest of ('inCategory').
        /// </summary>
        private static SpawnOption PickObjective(MissionBuilderSettings settings, int missionIndex, MissionRunState run, Dictionary<string, int> taken,
                                                 int[] inCategory, int left, int reserve, int freeSpots, System.Random rng, out SpawnOption carrier)
        {
            carrier = null;
            var fits = new List<KeyValuePair<SpawnOption, SpawnOption>>();
            foreach (var o in settings.Objectives)
            {
                if (!Eligible(o, missionIndex, run) || fits.Exists(f => f.Key.UnitId == o.UnitId)) continue;
                if (inCategory[(int)o.Unit.Category] > Mathf.Min(inCategory)) continue;
                int have;
                taken.TryGetValue(o.UnitId, out have);
                if (have >= Mathf.Max(1, o.MaxCount)) continue;
                if (!o.Unit.Bodiless && freeSpots < 1) continue;
                if (o.Unit.CarrierMinCost > 0)
                {
                    if (have > 0) continue;
                    var carriers = new List<SpawnOption>();
                    foreach (var e in settings.Enemies)
                    {
                        if (!Eligible(e, missionIndex, run) || e.NeedsObjective || e.Cost < o.Unit.CarrierMinCost) continue;
                        int cn = Mathf.Min(Mathf.Max(1, e.MinCount), Mathf.Max(1, e.MaxCount));
                        if (CarrierObjectiveCost(o, e) + e.Cost * cn <= left) carriers.Add(e);
                    }
                    if (carriers.Count > 0) fits.Add(new KeyValuePair<SpawnOption, SpawnOption>(o, carriers[rng.Next(carriers.Count)]));
                    continue;
                }
                if (o.Cost > left - reserve) continue;
                fits.Add(new KeyValuePair<SpawnOption, SpawnOption>(o, null));
            }
            if (fits.Count == 0) return null;
            var pick = fits[rng.Next(fits.Count)];
            carrier = pick.Value;
            return pick.Key;
        }


        private static void Count(Dictionary<string, int> counts, string id, int n)
        {
            int have;
            counts.TryGetValue(id, out have);
            counts[id] = have + n;
        }
    }

    // ------------------------------------------------------------------ conditions objectives put on a mission

    /// <summary>A condition on a mission, started with the battle (MissionRules).</summary>
    public interface IMissionRule
    {
        void Begin(BattleSimulation sim, EncounterSpec spec, MissionRule rule);
    }

    /// <summary>
    /// The conditions objectives can put on the missions they are in, by id (MissionRule.Id). New ones register here:
    ///   reinforcements: endless waves of the mission's own enemies, starting 'after' seconds in (20), one wave 'every'
    ///                   (12) of 'per_wave' (2), none while 'max_up' (6) of them are up.
    ///   fifth_notion:   BROKEN ASCENSION for one of the carrier's kind 'strike_after' (3) seconds in; Temperance 'hasten'
    ///                   (15) seconds sooner each time a unit it was cast for dies (FifthNotionRule).
    ///   martyr:         one of the carrier's kind is the Martyr, known 'reveal_after' (15) seconds in; 'cast_after' (5)
    ///                   later it casts PURPOSE, 'radius_mult' (2) times as wide (MartyrRule).
    /// </summary>
    public static class MissionRules
    {
        public const string Reinforcements = "reinforcements";

        private static readonly Dictionary<string, IMissionRule> rules = new Dictionary<string, IMissionRule>
        {
            { Reinforcements, new ReinforcementsRule() },
            { FifthNotionRule.Id, new FifthNotionRule() },
            { MartyrRule.Id, new MartyrRule() },
        };

        public static void Register(string id, IMissionRule rule) { rules[id] = rule; }

        public static IMissionRule Get(string id) { IMissionRule r; return id != null && rules.TryGetValue(id, out r) ? r : null; }

        /// <summary>Start every condition on 'spec' (EncounterSpec.Rules) in 'sim'.</summary>
        public static void BeginAll(BattleSimulation sim, EncounterSpec spec)
        {
            if (spec == null || spec.Rules == null) return;
            foreach (var r in spec.Rules)
            {
                var rule = r != null ? Get(r.Id) : null;
                if (rule != null) rule.Begin(sim, spec, r);
            }
        }

        private class ReinforcementsRule : IMissionRule
        {
            public void Begin(BattleSimulation sim, EncounterSpec spec, MissionRule rule)
            {
                var pool = new List<UnitDefinition>();
                foreach (var e in spec.Enemies) if (e != null && e.Unit != null && !e.Unit.Boss && !pool.Contains(e.Unit)) pool.Add(e.Unit);
                if (pool.Count == 0) return;
                sim.Reinforcements.StartWaves(pool, Team.Enemy, rule.Param("after", 20f), rule.Param("every", 12f), Mathf.RoundToInt(rule.Param("per_wave", 2f)), Mathf.RoundToInt(rule.Param("max_up", 6f)));
            }
        }
    }
}
