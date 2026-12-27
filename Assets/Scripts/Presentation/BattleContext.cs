using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The one place scene and simulation meet. Drop on an empty "BattleSetup" object, then list
    /// each placed UnitView with its UnitDefinition and team. It builds the Core.BattleState for the
    /// simulation (using each view's current position, plus every ElevationBlock in the scene as terrain) and the
    /// Id -> UnitView registry for playback.
    /// </summary>
    public class BattleContext : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            maps = s.Maps;
        }

        [System.Serializable]
        public struct Placement
        {
            public UnitView View;
            public UnitDefinition Definition;
            public Team Team;
            /// <summary>The class abilities it brings (set by the pre-battle screen); null = all of its definition's.</summary>
            [System.NonSerialized] public List<ActionDefinition> Loadout;
            /// <summary>Share of max health it starts without (a squad member's wounds from earlier battles); 0 = unhurt.</summary>
            [System.NonSerialized] public float Wounds;
            /// <summary>What it has grown into (a squad member's Etchings); null = nothing.</summary>
            [System.NonSerialized] public UnitGrowth Growth;
            /// <summary>Max health it gets on top of its definition's (a map objective's HealthPerMission); it starts full.</summary>
            [System.NonSerialized] public float ExtraMaxHealth;
            /// <summary>Max strain it gets on top of its definition's (a map objective's StrainPerMission).</summary>
            [System.NonSerialized] public float ExtraMaxStrain;
        }

        public List<Placement> Placements = new List<Placement>();
        public Dictionary<string, UnitView> Registry { get; private set; }

        public BattleState BuildBattleState()
        {
            var state = new BattleState();
            Registry = new Dictionary<string, UnitView>();

            for (int i = 0; i < Placements.Count; i++)
            {
                var p = Placements[i];
                string id = p.Definition.name + "_" + i;
                var unit = Unit.FromDefinition(p.Definition, id, p.Team, p.View.transform.position, p.Loadout, p.Growth);
                if (p.ExtraMaxHealth > 0f) { unit.MaxHealth += p.ExtraMaxHealth; unit.Health += p.ExtraMaxHealth; }
                if (p.ExtraMaxStrain > 0f) unit.MaxStrain += p.ExtraMaxStrain;
                Campaign.ApplyWounds(unit, p.Wounds);
                state.Units.Add(unit);
                p.View.UnitId = id;
                UnitLooks.Apply(p.View, p.Definition);
                Registry[id] = p.View;
            }
            state.Terrain = BuildTerrain();
            return state;
        }

        private MapLoader maps;

        /// <summary>The scene's ground: every ElevationBlock, and a blockout map's climbable heights.</summary>
        public TerrainMap BuildTerrain()
        {
            var terrain = new TerrainMap();
            foreach (var block in FindObjectsByType<ElevationBlock>(FindObjectsSortMode.InstanceID))
                if (block.isActiveAndEnabled) terrain.Blocks.Add(block.ToBlock());
            // A blockout map's climbable ground: its sampled heights.
            var loader = maps;
            if (loader != null && loader.Current != null && loader.Current.Blockout != null && loader.Current.Heights != null && !loader.Current.Heights.IsEmpty)
                terrain.Grid = loader.Current.Heights;
            if (loader != null && loader.Current != null) terrain.Solids = SampleSolids(loader.Current.GroundSize, LayerMask.GetMask(loader.EnvironmentLayer));
            return terrain;
        }

        /// <summary>The top of everything solid on the map (cover, walls, raised ground), as tall as its highest point in each cell.</summary>
        private static HeightGrid SampleSolids(Vector2 ground, int mask)
        {
            const float cell = TerrainMap.SolidStep, above = 100f;
            var grid = new HeightGrid { MinX = -ground.x / 2f, MinZ = -ground.y / 2f, Cell = cell, Width = Mathf.CeilToInt(ground.x / cell), Depth = Mathf.CeilToInt(ground.y / cell) };
            grid.Heights = new float[grid.Width * grid.Depth];
            Physics.SyncTransforms();   // the map may have been built this frame
            var half = new Vector3(cell / 2f - 0.005f, 0.01f, cell / 2f - 0.005f);
            for (int j = 0; j < grid.Depth; j++)
                for (int i = 0; i < grid.Width; i++)
                {
                    RaycastHit hit;
                    if (Physics.BoxCast(grid.Center(i, j) + Vector3.up * above, half, Vector3.down, out hit, Quaternion.identity, above, mask, QueryTriggerInteraction.Ignore))
                        grid.Heights[j * grid.Width + i] = Mathf.Max(0f, above - half.y - hit.distance);
                }
            return grid;
        }

        /// <summary>A saved battle's opening state (its units exactly as they began, on the scene's ground), with the placed
        /// views (Placements, one per unit in the record's order) registered under its units' ids.</summary>
        public BattleState BuildRecordedState(BattleRecord record, IContentResolver resolver)
        {
            var state = record.OpeningState(resolver, BuildTerrain());
            Registry = new Dictionary<string, UnitView>();
            for (int i = 0; i < Placements.Count && i < state.Units.Count; i++)
            {
                var p = Placements[i];
                p.View.UnitId = state.Units[i].Id;
                UnitLooks.Apply(p.View, p.Definition);
                Registry[state.Units[i].Id] = p.View;
            }
            return state;
        }
    }
}
