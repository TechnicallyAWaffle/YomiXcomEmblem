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
            return terrain;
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
