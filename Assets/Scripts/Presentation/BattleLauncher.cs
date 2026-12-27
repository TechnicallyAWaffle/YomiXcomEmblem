using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Starts a battle from a squad and an encounter, the one entry point for any screen that sends the squad in (the
    /// pre-battle screen now, a mission map later): it builds the map, replaces whatever units stand in the scene with
    /// freshly spawned ones (the squad on the map's player spawns, the enemies on its enemy spawns and in rows behind
    /// them), hands them to the BattleController, and when the battle ends writes the result back into the roster
    /// (Campaign.Finish) and reports it (OnEncounterFinished).
    /// </summary>
    public class BattleLauncher : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Controller = s.Controller;
            Context = s.Context;
            Maps = s.Maps;
        }

        public BattleController Controller;
        public BattleContext Context;
        [Tooltip("Builds the encounter's map. Leave empty to fight on whatever is in the scene.")]
        public MapLoader Maps;
        [Tooltip("Used for units whose definition has no ViewPrefab.")]
        public GameObject FallbackUnitPrefab;
        [Tooltip("Team colours for spawned units (none: the prefab's own; the squad's is taken from a unit placed in the scene if empty).")]
        public Material PlayerMaterial, EnemyMaterial;
        [Tooltip("Units past the map's spawns line up in rows behind them: spacing between units and between rows. RowCenter is the first enemy row's centre when there is no map.")]
        public Vector3 EnemyRowCenter = new Vector3(0f, 0f, 9f);
        public float Spacing = 4f, RowSpacing = 3f;
        [Tooltip("How far apart objectives stand on a map without objective spawn points (on the enemy side).")]
        public float ObjectiveSpread = 6f;
        public int PerRow = 4;

        /// <summary>The battle just finished: how it went (already written into the roster).</summary>
        public event System.Action<EncounterResult> OnEncounterFinished;

        public EncounterResult LastResult { get; private set; }

        private SquadRoster roster;
        private EncounterSpec spec;
        private string encounterId;
        private readonly Dictionary<string, string> unitOfMember = new Dictionary<string, string>();
        private readonly List<EnemySlot> later = new List<EnemySlot>();   // this encounter's reinforcements

        /// <summary>Fight 'encounter' (its map and spec) with the deployable members of 'roster' ('progression': what their
        /// bought stat steps are priced in, if they progress).</summary>
        public void Launch(SquadRoster squad, ContentCatalog catalog, EncounterDefinition encounter, ProgressionConfig progression = null)
        {
            Launch(squad, catalog, encounter.Map, encounter.Spec, encounter.EncounterId, progression);
        }

        /// <summary>Fight 'encounterSpec' on 'map' (null: the loaded one) with the deployable members of 'squad'.</summary>
        public void Launch(SquadRoster squad, ContentCatalog catalog, MapTemplate map, EncounterSpec encounterSpec, string id, ProgressionConfig progression = null)
        {
            roster = squad;
            spec = encounterSpec;
            encounterId = id;
            var memberAt = Deploy(squad, catalog, map, encounterSpec, progression);
            var placements = Context.Placements;
            Controller.OnBattleFinished -= Finished;
            Controller.OnBattleFinished += Finished;
            Controller.OnSimCreated -= ScheduleReinforcements;
            Controller.OnSimCreated += ScheduleReinforcements;
            Controller.StartBattle();
            // The context gave each placed view its unit id while building the battle: remember whose unit is whose.
            unitOfMember.Clear();
            for (int i = 0; i < placements.Count; i++) if (memberAt[i] != null) unitOfMember[memberAt[i]] = placements[i].View.UnitId;
        }

        /// <summary>
        /// Play a saved battle back: its map loaded ('map': the one it names, or null for the scene as it is), a view for each
        /// of its units where it began, then the controller plays it (BattleController.PlayRecord). The record must already
        /// have been checked (BattleRecords.Refusal).
        /// </summary>
        public void PlayRecord(BattleRecord record, MapTemplate map, IContentResolver resolver)
        {
            if (Maps != null && map != null && Maps.Current != map) Maps.Load(map);
            if (PlayerMaterial == null) PlayerMaterial = SceneMaterial(Team.Player);
            foreach (var p in Context.Placements) if (p.View != null) Destroy(p.View.gameObject);
            foreach (var stray in FindObjectsByType<UnitView>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (stray != null) Destroy(stray.gameObject);
            Controller.OnBattleFinished -= Finished;   // a replay isn't a fight: the roster is left alone
            var placements = new List<BattleContext.Placement>();
            foreach (var u in record.Units)
            {
                var def = resolver.Unit(u.DefinitionId);
                var view = def != null ? Spawn(def, u.Team, u.Position, u.Team == Team.Player ? PlayerMaterial : EnemyMaterial, "Replay_" + u.Id) : null;
                if (view == null) { Debug.LogError("Replay: no view for " + u.Id + " (" + u.DefinitionId + ")"); return; }
                placements.Add(new BattleContext.Placement { View = view, Team = u.Team, Definition = def });
            }
            Context.Placements = placements;
            Controller.PlayRecord(record, resolver);
        }

        /// <summary>Set the encounter out without starting it (a mission's preparation screen shows the map and who is on it).</summary>
        public void Preview(SquadRoster squad, ContentCatalog catalog, EncounterDefinition encounter, ProgressionConfig progression = null)
        {
            Deploy(squad, catalog, encounter.Map, encounter.Spec, progression);
        }

        /// <summary>Build the map and swap the units standing in the scene for the squad and the encounter's enemies (as
        /// Context.Placements). Returns, per placement, the roster member it is (null for enemies).</summary>
        private List<string> Deploy(SquadRoster squad, ContentCatalog catalog, MapTemplate map, EncounterSpec encounterSpec, ProgressionConfig progression)
        {
            if (Maps != null && map != null && Maps.Current != map) Maps.Load(map);
            if (PlayerMaterial == null) PlayerMaterial = SceneMaterial(Team.Player);

            foreach (var p in Context.Placements) if (p.View != null) Destroy(p.View.gameObject);
            // Any other unit standing in the scene is a stand-in too (the test scene builder's placeholders, CombatTest_Generated):
            // none of it belongs in this battle.
            foreach (var stray in FindObjectsByType<UnitView>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (stray != null) Destroy(stray.gameObject);
            var placements = new List<BattleContext.Placement>();
            var memberAt = new List<string>();
            var squadSlots = Campaign.Squad(squad, catalog, progression);
            for (int i = 0; i < squadSlots.Count; i++)
            {
                var s = squadSlots[i];
                var view = Spawn(s.Definition, Team.Player, StartBattle(Team.Player, i, squadSlots.Count), PlayerMaterial, "Player_" + s.Definition.DisplayName + "_" + (i + 1));
                if (view == null) continue;
                placements.Add(new BattleContext.Placement
                {
                    View = view, Team = Team.Player, Definition = s.Definition, Loadout = s.Loadout, Wounds = s.Member.Wounds,
                    Growth = s.Growth,
                });
                memberAt.Add(s.Member.Id);
            }
            var enemySlots = Campaign.Enemies(encounterSpec);
            later.Clear();
            later.AddRange(enemySlots.FindAll(e => e.ArriveAfter > 0f));   // later waves drop in from the sky (Launch schedules them)
            enemySlots.RemoveAll(e => e.ArriveAfter > 0f);
            for (int i = 0; i < enemySlots.Count; i++)
            {
                var e = enemySlots[i];
                var view = Spawn(e.Definition, e.Side, StartBattle(Team.Enemy, i, enemySlots.Count), EnemyMaterial, "Enemy_" + e.Definition.DisplayName + "_" + (i + 1));
                if (view == null) continue;
                placements.Add(new BattleContext.Placement { View = view, Team = e.Side, Definition = e.Definition });
                memberAt.Add(null);
            }

            // The encounter's objectives (the Omen), each on the map's objective spawn point it was given.
            var objectiveMap = map != null ? map : Maps != null ? Maps.Current : null;
            if (encounterSpec.Objectives != null)
                foreach (var o in encounterSpec.Objectives)
                {
                    if (o == null || o.Unit == null || o.Unit.Bodiless) continue;   // a bodiless one (Fifth Notion) is only its conditions
                    var view = Spawn(o.Unit, o.Side, ObjectiveSpawn(objectiveMap, o.SpawnPoint), EnemyMaterial, "Objective_" + o.Unit.DisplayName);
                    if (view == null) continue;
                    // Tougher the further the campaign has got (HealthPerMission and StrainPerMission for each mission before this one).
                    int mission = squad != null ? squad.MissionIndex : 0;
                    placements.Add(new BattleContext.Placement
                    {
                        View = view, Team = o.Side, Definition = o.Unit,
                        ExtraMaxHealth = o.Unit.ObjectiveHealthBonus(mission), ExtraMaxStrain = o.Unit.ObjectiveStrainBonus(mission),
                    });
                    memberAt.Add(null);
                }

            Context.Placements = placements;
            return memberAt;
        }

        /// <summary>The encounter's later waves, handed to the battle as it is made: each drops in at its ArriveAfter.</summary>
        private void ScheduleReinforcements(BattleSimulation sim)
        {
            Controller.OnSimCreated -= ScheduleReinforcements;
            foreach (var e in later) sim.Reinforcements.ScheduleDrop(e.Definition, e.Side, e.ArriveAfter);
            var waves = spec != null ? spec.Waves : null;   // endless reinforcements (the final encounter)
            if (waves != null && waves.Pool != null && waves.Pool.Count > 0)
                sim.Reinforcements.StartWaves(waves.Pool, Team.Enemy, waves.FirstAfter, waves.Every, waves.PerWave, waves.MaxUp);
            var map = Maps != null ? Maps.Current : null;
            if (map != null) { sim.State.Terrain.AreaMax = map.GroundSize / 2f; sim.State.Terrain.AreaMin = -map.GroundSize / 2f; }
            if (spec != null && spec.Temperance != null && spec.Temperance.Enabled) sim.Temperance.Start(spec.Temperance.ArriveAfter);
            if (spec != null) sim.AwaitReinforcements = spec.AwaitReinforcements;
            MissionRules.BeginAll(sim, spec);   // the conditions its objectives bring (reinforcements, ...)
        }

        /// <summary>Objective spawn point 'index' on 'map' (past the last: the enemies' rows, so it still stands somewhere).</summary>
        /// <summary>
        /// Where objective spawn point 'index' is: the map's own, or, past them (a map with none), a spot on the enemy side: a
        /// quarter of the way from the enemy start toward the squad's, the k-th past the map's alternating either side of
        /// the middle, ObjectiveSpread apart.
        /// </summary>
        private Vector3 ObjectiveSpawn(MapTemplate map, int index)
        {
            if (map != null && index >= 0 && index < map.ObjectiveSpawns.Count) return map.ObjectiveSpawns[index];
            int k = Mathf.Max(0, index - (map != null ? map.ObjectiveSpawns.Count : 0));
            var enemy = map != null ? map.Spawns(Team.Enemy) : null;
            var squad = map != null ? map.Spawns(Team.Player) : null;
            Vector3 own = enemy != null && enemy.Count > 0 ? Centroid(enemy) : EnemyRowCenter;
            Vector3 theirs = squad != null && squad.Count > 0 ? Centroid(squad) : new Vector3(EnemyRowCenter.x, EnemyRowCenter.y, -EnemyRowCenter.z);
            Vector3 toward = theirs - own; toward.y = 0f;
            if (toward.sqrMagnitude < 1e-4f) toward = Vector3.back;
            Vector3 side = Vector3.Cross(Vector3.up, toward.normalized);
            float offset = (k + 1) / 2 * (k % 2 == 1 ? -1f : 1f) * ObjectiveSpread;   // 0, -1, +1, -2, +2 ... spreads
            return own + toward * 0.25f + side * offset;
        }

        private void Finished(BattleOutcome outcome)
        {
            Controller.OnBattleFinished -= Finished;
            LastResult = Campaign.Finish(roster, spec, encounterId, Controller.Sim, unitOfMember);
            if (OnEncounterFinished != null) OnEncounterFinished(LastResult);
        }

        private UnitView Spawn(UnitDefinition def, Team team, Vector3 pos, Material material, string name)
        {
            var prefab = def.ViewPrefab != null ? def.ViewPrefab : FallbackUnitPrefab;
            if (prefab == null) return null;
            var go = Instantiate(prefab, pos, Facing(team, pos), Context.transform);
            go.name = name;
            if (material != null) foreach (var r in go.GetComponentsInChildren<Renderer>()) r.sharedMaterial = material;
            var view = go.GetComponent<UnitView>();
            if (view == null) Destroy(go);
            return view;
        }

        /// <summary>A team's material from a unit of that team already standing in the scene, if any.</summary>
        private Material SceneMaterial(Team team)
        {
            foreach (var p in Context.Placements)
            {
                if (p.Team != team || p.View == null) continue;
                var r = p.View.GetComponentInChildren<Renderer>();
                if (r != null) return r.sharedMaterial;
            }
            return null;
        }

        // ------------------------------------------------------------------ where units start

        /// <summary>
        /// Where the i-th of 'count' units of 'team' starts: the map's spawns for that team in order, then rows behind them
        /// (away from the other side), or rows around EnemyRowCenter (mirrored for the squad) with no map.
        /// </summary>
        public Vector3 StartBattle(Team team, int i, int count)
        {
            var map = Maps != null ? Maps.Current : null;
            var spawns = map != null ? map.Spawns(team) : null;
            if (spawns != null && i < spawns.Count) return spawns[i];
            int k = spawns != null ? i - spawns.Count : i, overflow = spawns != null ? count - spawns.Count : count;
            Vector3 center = team == Team.Enemy ? EnemyRowCenter : new Vector3(EnemyRowCenter.x, EnemyRowCenter.y, -EnemyRowCenter.z);
            Vector3 away = team == Team.Enemy ? Vector3.forward : Vector3.back;
            if (spawns != null && spawns.Count > 0)
            {
                Vector3 own = Centroid(spawns);
                var other = map.Spawns(team == Team.Player ? Team.Enemy : Team.Player);
                away = other.Count > 0 ? own - Centroid(other) : away;
                away.y = 0f;
                away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
                center = own + away * RowSpacing;
            }
            Vector3 side = Vector3.Cross(Vector3.up, away);
            int perRow = Mathf.Max(1, PerRow);
            int row = k / perRow, col = k % perRow;
            int inRow = Mathf.Min(perRow, overflow - row * perRow);
            return center + side * ((col - (inRow - 1) / 2f) * Spacing) + away * (row * RowSpacing);
        }

        /// <summary>Face the other team's start (or straight across the field without a map).</summary>
        public Quaternion Facing(Team team, Vector3 from)
        {
            var map = Maps != null ? Maps.Current : null;
            var other = map != null ? map.Spawns(team == Team.Player ? Team.Enemy : Team.Player) : null;
            Vector3 look = other != null && other.Count > 0 ? Centroid(other) - from : (team == Team.Player ? Vector3.forward : Vector3.back);
            look.y = 0f;
            return Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look : Vector3.forward);
        }

        private static Vector3 Centroid(List<Vector3> points)
        {
            Vector3 sum = Vector3.zero;
            foreach (var p in points) sum += p;
            return sum / Mathf.Max(1, points.Count);
        }
    }
}
