using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Builds a MapTemplate into the scene under a "Map" child: cover boxes (Environment layer, cut out of the navmesh),
    /// raised ground (Environment layer, an ElevationBlock each, left out of the navmesh) and spawn points, and sizes the
    /// ground plane. Load also re-bakes the navmesh and fits the camera bounds, so a map can be swapped at runtime (the
    /// pre-battle screen does). Capture goes the other way, for the Map Builder: whatever is under "Map" now, as a template.
    /// </summary>
    public class MapLoader : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            CameraRig = s.CameraRig;
        }

        public const string RootName = "Map";

        [Tooltip("The map built in the scene right now.")]
        public MapTemplate Current;
        [Tooltip("Ground plane (Unity's 10 x 10 m Plane), scaled to the map's GroundSize.")]
        public Transform Ground;
        public NavMeshSurface Surface;
        [Tooltip("The camera rig whose bounds follow the map (set by the battle root, and by Build Scene for the editor).")]
        public TacticsCamera CameraRig;
        public Material CoverMaterial, ElevationMaterial;
        public string EnvironmentLayer = "Environment";

        public Transform Root
        {
            get
            {
                var t = transform.Find(RootName);
                if (t != null) return t;
                t = new GameObject(RootName).transform;
                t.SetParent(transform, false);
                return t;
            }
        }

        /// <summary>Build the map (replacing whatever map is there) and re-bake the navmesh. For play mode.</summary>
        public void Load(MapTemplate map)
        {
            Build(map);
            if (Surface != null) Surface.BuildNavMesh();
            Physics.SyncTransforms();
        }

        /// <summary>Replace the scene's map pieces with this template's. Works in edit mode too (no navmesh bake).</summary>
        public Transform Build(MapTemplate map)
        {
            Clear();
            Current = map;
            var root = Root;
            root.position = Vector3.zero; root.rotation = Quaternion.identity; root.localScale = Vector3.one;
            if (map == null) return root;

            int layer = LayerMask.NameToLayer(EnvironmentLayer);
            foreach (var piece in map.Pieces) CreatePiece(root, piece, layer);
            if (map.Blockout != null) CreateBlockout(root, map.Blockout, layer);
            for (int i = 0; i < map.PlayerSpawns.Count; i++) CreateSpawn(root, Team.Player, i, map.PlayerSpawns[i]);
            for (int i = 0; i < map.EnemySpawns.Count; i++) CreateSpawn(root, Team.Enemy, i, map.EnemySpawns[i]);
            for (int i = 0; i < map.ObjectiveSpawns.Count; i++) CreateObjectiveSpawn(root, i, map.ObjectiveSpawns[i]);
            ApplyGround(map);
            return root;
        }

        /// <summary>Size the ground plane and the camera's bounds to the map's GroundSize (centred on the origin). The Map
        /// Builder's Resize applies a new size this way, leaving the pieces as they are.</summary>
        public void ApplyGround(MapTemplate map)
        {
            if (map == null) return;
            if (Ground != null)
            {
                Ground.position = Vector3.zero;
                Ground.localScale = new Vector3(map.GroundSize.x / 10f, 1f, map.GroundSize.y / 10f);
            }
            var rig = CameraRig;
            if (rig != null)
            {
                rig.BoundsMax = map.GroundSize / 2f;
                rig.BoundsMin = -rig.BoundsMax;
            }
        }

        /// <summary>Remove the map pieces and spawns (not the ground).</summary>
        public void Clear()
        {
            var old = transform.Find(RootName);
            if (old == null) return;
            if (Application.isPlaying)
            {
                // Out of physics, the navmesh sources and FindObjectsByType right away; destroyed at the end of the frame.
                old.gameObject.SetActive(false);
                old.name = RootName + " (old)";
                Destroy(old.gameObject);
            }
            else DestroyImmediate(old.gameObject);
        }

        public GameObject CreatePiece(Transform root, MapPiece piece, int layer = -1)
        {
            if (layer < 0) layer = LayerMask.NameToLayer(EnvironmentLayer);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = string.IsNullOrEmpty(piece.Name) ? piece.Kind.ToString() : piece.Name;
            if (layer >= 0) go.layer = layer;
            go.transform.SetParent(root, false);
            bool elevation = piece.Kind == MapPieceKind.Elevation;
            go.transform.position = piece.Position + Vector3.up * (piece.Size.y / 2f);
            go.transform.rotation = Quaternion.Euler(0f, elevation ? 0f : piece.Yaw, 0f);
            go.transform.localScale = piece.Size;
            var mat = elevation ? ElevationMaterial : CoverMaterial;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            go.AddComponent<MapPieceTag>().Kind = piece.Kind;
            if (elevation) go.AddComponent<ElevationBlock>();
            else
            {
                // The surface only collects objects marked with a modifier: cover cuts holes in the navmesh. Raised
                // ground has none, so the navmesh runs on underneath it and the sim adds the height (see ElevationBlock).
                var modifier = go.AddComponent<NavMeshModifier>();
                modifier.overrideArea = true;
                modifier.area = NavMesh.GetAreaFromName("Not Walkable");
            }
            return go;
        }

        /// <summary>
        /// The look of cover the battle put down (WallSystem.PlaceCover: the tutorial's): a box from 'from' to 'to' along the
        /// ground, 'height' tall and 'thickness' deep, in the cover material, that walks are routed around (a carving
        /// NavMeshObstacle). Not on the Environment layer: the simulation's own wall already blocks sight and shots.
        /// </summary>
        public GameObject CreatePlacedCover(Vector3 from, Vector3 to, float height, float thickness)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Placed cover";
            Destroy(go.GetComponent<Collider>());
            Vector3 along = to - from; along.y = 0f;
            float length = Mathf.Max(0.1f, along.magnitude);
            go.transform.position = (from + to) / 2f + Vector3.up * (height / 2f);
            go.transform.rotation = along.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(Vector3.Cross(along.normalized, Vector3.up)) : Quaternion.identity;
            go.transform.localScale = new Vector3(length, height, Mathf.Max(0.1f, thickness));
            if (CoverMaterial != null) go.GetComponent<Renderer>().sharedMaterial = CoverMaterial;
            var obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one;   // the cube's own size, scaled with it
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;
            return go;
        }

        /// <summary>
        /// A map's blockout, as it was built: on the Environment layer (it blocks sight, and dashes and shoves stop at it);
        /// its cover parts (BlockoutCover) are cut out of the navmesh, while its climbable parts are left out of the bake like
        /// raised ground, the simulation taking their height from the map's Heights.
        /// </summary>
        public GameObject CreateBlockout(Transform root, GameObject prefab, int layer = -1)
        {
            if (layer < 0) layer = LayerMask.NameToLayer(EnvironmentLayer);
            var go = Instantiate(prefab, root, false);
            go.name = prefab.name;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) if (layer >= 0) t.gameObject.layer = layer;
            foreach (var cover in go.GetComponentsInChildren<BlockoutCover>(true))
            {
                var modifier = cover.gameObject.GetComponent<NavMeshModifier>();
                if (modifier == null) modifier = cover.gameObject.AddComponent<NavMeshModifier>();
                modifier.overrideArea = true;
                modifier.area = NavMesh.GetAreaFromName("Not Walkable");
            }
            return go;
        }

        public GameObject CreateSpawn(Transform root, Team team, int index, Vector3 position)
        {
            var go = new GameObject((team == Team.Player ? "PlayerSpawn_" : "EnemySpawn_") + (index + 1));
            go.transform.SetParent(root, false);
            go.transform.position = position;
            var spawn = go.AddComponent<MapSpawnPoint>();
            spawn.Team = team;
            spawn.Index = index;
            return go;
        }

        /// <summary>An objective spawn point's marker (MapObjectiveMarker): the Map Builder moves it about; a mission's objectives stand on these.</summary>
        public GameObject CreateObjectiveSpawn(Transform root, int index, Vector3 position)
        {
            var go = new GameObject("ObjectiveSpawn_" + index);
            go.transform.SetParent(root, false);
            go.transform.position = position;
            go.AddComponent<MapObjectiveMarker>().Index = index;
            return go;
        }

        /// <summary>
        /// Write the pieces and spawns under "Map" into 'into' (its name, description and ground size are kept). Cover
        /// keeps its Y rotation; raised ground is saved axis-aligned. Positions are snapped to 'snap' meters on the ground
        /// (0 = as is).
        /// </summary>
        public void Capture(MapTemplate into, float snap = 0f)
        {
            into.Pieces.Clear();
            into.PlayerSpawns.Clear();
            into.EnemySpawns.Clear();
            var root = transform.Find(RootName);
            if (root == null) return;
            // The blockout (and its heights) stay as they are: only boxes and spawns are read back from the scene.
            foreach (var tag in root.GetComponentsInChildren<MapPieceTag>())
            {
                var t = tag.transform;
                Vector3 size = t.lossyScale;
                size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
                into.Pieces.Add(new MapPiece
                {
                    Name = tag.name, Kind = tag.Kind, Size = size,
                    Position = Snap(t.position - Vector3.up * (size.y / 2f), snap),
                    Yaw = tag.Kind == MapPieceKind.Elevation ? 0f : Mathf.Round(t.eulerAngles.y * 10f) / 10f,
                });
            }
            var spawns = new List<MapSpawnPoint>(root.GetComponentsInChildren<MapSpawnPoint>());
            spawns.Sort((a, b) => a.Index.CompareTo(b.Index));
            foreach (var s in spawns) into.Spawns(s.Team).Add(Snap(s.transform.position, snap));
            into.ObjectiveSpawns.Clear();
            var markers = new List<MapObjectiveMarker>(root.GetComponentsInChildren<MapObjectiveMarker>());
            markers.Sort((a, b) => a.Index.CompareTo(b.Index));
            foreach (var o in markers) into.ObjectiveSpawns.Add(Snap(o.transform.position, snap));
            Current = into;
        }

        private static Vector3 Snap(Vector3 p, float snap)
        {
            if (snap <= 0f) return p;
            // Heights keep finer steps (0.05 m): tiers like 0.9 or 1.2 m rarely sit on the ground grid.
            return new Vector3(Mathf.Round(p.x / snap) * snap, Mathf.Round(p.y * 20f) / 20f, Mathf.Round(p.z / snap) * snap);
        }
    }
}
