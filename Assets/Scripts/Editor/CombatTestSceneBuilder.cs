using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.AI.Navigation;
using Unity.Cinemachine;
using TacticsGame.Core;
using TacticsGame.Presentation;

/// <summary>
/// Tools > Combat Test > Build Scene: lays out CombatTest from the content that is already in the project. It builds the
/// scene's map from a MapTemplate (on the scene's MapLoader), places stand-in units on it (the BattleContext's placements:
/// the campaign's squad against its first mission's enemies), sets up the camera rig and bakes the navmesh. The battle itself
/// (controller, director, launcher, campaign screens, orders, HUD, effects, displays) is the BattleRoot prefab
/// (Assets/Prefabs/BattleRoot.prefab): this places one if the scene has none and names the scene's pieces on it (BattleScene:
/// Context, Maps, Camera, CameraRig, Interaction).
/// It never creates content: abilities, units, Etchings, maps, missions, the campaign and the catalog are assets, made and
/// tuned in the Editor. Anything it needs that is missing is reported and the build stops.
/// Safe to re-run: the stand-ins live under one generated root that is rebuilt each time, and settings on the scene's own
/// components are only set the first time.
/// </summary>
public static class CombatTestSceneBuilder
{
    private const string ScenePath = "Assets/Scenes/CombatTest.unity";
    private const string UnitPrefabPath = "Assets/Prefabs/UnitPrefab.prefab";
    private const string BattleRootPath = "Assets/Prefabs/BattleRoot.prefab";
    private const string DefaultNavMeshPath = "Assets/Scenes/CombatTest/NavMesh-Navmesh.asset";
    private const string GeneratedRootName = "CombatTest_Generated";
    private const string PlayerMaterialPath = "Assets/Materials/Team_Player.mat";
    private const string EnemyMaterialPath = "Assets/Materials/Team_Enemy.mat";
    private const string CoverMaterialPath = "Assets/Materials/Cover.mat";
    private const string ElevationMaterialPath = "Assets/Materials/Elevation.mat";
    private const string ArenaMapPath = "Assets/Maps/Arena.asset";
    private const string CampaignPath = "Assets/Campaign/Campaign.asset";
    private const string TutorialPath = "Assets/Tutorial/Tutorial.asset";
    private const string CatalogPath = "Assets/Resources/" + ContentCatalog.ResourceName + ".asset";
    private const string AbilityIconFolder = "Assets/UI/AbilityIcons";

    // Where the stand-ins go when the map has no spawn for their place: the squad's backliners behind, front line forward.
    private static readonly Vector3[] PlayerFallback = { new Vector3(-6f, 0f, -11f), new Vector3(-1.5f, 0f, -11.5f), new Vector3(2f, 0f, -8f), new Vector3(6f, 0f, -8.5f) };
    private static readonly Vector3[] EnemyFallback = { new Vector3(-5f, 0f, 10f), new Vector3(5f, 0f, 10f), new Vector3(-2f, 0f, 8f), new Vector3(2f, 0f, 8f) };
    private const int StandIns = 4;   // per side

    [MenuItem("Tools/Combat Test/Build Scene")]
    public static void Build()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(ScenePath);
        }

        int environmentLayer = LayerMask.NameToLayer("Environment");
        int unitLayer = LayerMask.NameToLayer("Units");
        if (environmentLayer < 0 || unitLayer < 0)
        {
            Debug.LogError("CombatTestSceneBuilder: add 'Environment' and 'Units' layers in Project Settings > Tags and Layers first.");
            return;
        }

        // ---- The assets it wires (nothing here makes them)
        var missing = new List<string>();
        Require<GameObject>(UnitPrefabPath, missing);
        var playerMat = Require<Material>(PlayerMaterialPath, missing);
        var enemyMat = Require<Material>(EnemyMaterialPath, missing);
        var coverMat = Require<Material>(CoverMaterialPath, missing);
        var elevationMat = Require<Material>(ElevationMaterialPath, missing);
        var arena = Require<MapTemplate>(ArenaMapPath, missing);
        var catalog = Require<ContentCatalog>(CatalogPath, missing);
        var defaultCampaign = Require<CampaignDefinition>(CampaignPath, missing);
        if (missing.Count > 0)
        {
            Debug.LogError("CombatTestSceneBuilder: missing " + string.Join(", ", missing) + ". Content is made as assets in the Editor (restore these from version control); Build Scene only wires the scene.");
            return;
        }
        FixUnitPrefab(unitLayer);
        var unitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(UnitPrefabPath);

        // ---- Scene
        // A rebuild keeps what is tuned in the Inspector: the settings below on the scene's own components are only set the
        // first time (a scene with no generated root yet), and the camera rig is kept from the old generated root (only what
        // it lacks is made). The rest of the generated root (the stand-in units) is made afresh.
        bool firstBuild = true;
        Transform keptCameras = null;
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go.name != GeneratedRootName) continue;
            firstBuild = false;
            keptCameras = go.transform.Find("Cameras");
            if (keptCameras != null) keptCameras.SetParent(null, true);
        }
        foreach (var go in scene.GetRootGameObjects())
            if (go.name == GeneratedRootName) Object.DestroyImmediate(go);

        var ground = GameObject.Find("Plane");
        if (ground != null)
        {
            ground.transform.position = Vector3.zero;   // 40 x 50 m at the existing scale
            ground.layer = environmentLayer;
        }

        // The battle root (one per scene): placed from its prefab if the scene has none.
        var battle = Object.FindFirstObjectByType<BattleScene>();
        if (battle == null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BattleRootPath);
            if (prefab == null) { Debug.LogError("CombatTestSceneBuilder: no battle root prefab at " + BattleRootPath + "."); return; }
            battle = ((GameObject)PrefabUtility.InstantiatePrefab(prefab, scene)).GetComponent<BattleScene>();
        }
        var services = battle.Services;
        var controller = services.Controller;
        var director = services.Director;
        var context = services.Context != null ? services.Context : Object.FindFirstObjectByType<BattleContext>();
        if (context == null) context = new GameObject("BattleSetup").AddComponent<BattleContext>();
        if (controller == null || director == null)
        {
            Debug.LogError("CombatTestSceneBuilder: the battle root has no BattleController or PlaybackDirector.");
            return;
        }
        var screens = services.Campaign;
        var campaign = screens != null && screens.Campaign != null ? screens.Campaign : defaultCampaign;

        var root = new GameObject(GeneratedRootName);
        var unitsRoot = new GameObject("Units").transform;
        unitsRoot.SetParent(root.transform, false);

        // ---- The map: the scene keeps whichever map it had; a fresh scene starts on the Arena.
        var loader = services.Maps != null ? services.Maps : Object.FindFirstObjectByType<MapLoader>();
        if (loader == null) loader = new GameObject("MapLoader").AddComponent<MapLoader>();   // the scene's: the map is built under it
        loader.Ground = ground != null ? ground.transform : null;
        loader.Surface = Object.FindFirstObjectByType<NavMeshSurface>();
        loader.CoverMaterial = coverMat;
        loader.ElevationMaterial = elevationMat;
        var map = loader.Current != null ? loader.Current : arena;
        loader.Build(map);
        EditorUtility.SetDirty(loader);

        // ---- Stand-ins: the campaign's squad against its first mission's enemies (each at the map's spawn for its place).
        var placements = new List<BattleContext.Placement>();
        int p = 0;
        foreach (var u in campaign.Squad)
            if (u != null && p < StandIns) { placements.Add(Place(unitsRoot, unitPrefab, "Player_" + u.name, u, Team.Player, Spawn(map, Team.Player, p, PlayerFallback[p]), playerMat)); p++; }
        var enemies = FirstMissionEnemies(campaign);
        for (int e = 0; e < enemies.Count; e++)
            placements.Add(Place(unitsRoot, unitPrefab, "Enemy_" + enemies[e].name + "_" + (char)('A' + e), enemies[e], Team.Enemy, Spawn(map, Team.Enemy, e, EnemyFallback[e]), enemyMat));
        if (p == 0 || enemies.Count == 0) Debug.LogWarning("CombatTestSceneBuilder: " + campaign.name + " has " + (p == 0 ? "no squad" : "no hand-made first mission") + ": the scene has no stand-ins for it.");
        context.Placements = placements;
        EditorUtility.SetDirty(context);

        if (firstBuild) controller.EnvironmentMask = (1 << 0) | (1 << environmentLayer);   // static geometry only, never Units
        EditorUtility.SetDirty(controller);

        TacticsCamera rig = null;
        var cam = Camera.main;
        if (cam != null)
        {
            if (firstBuild)
            {
                cam.transform.position = new Vector3(0f, 17f, -19f);
                cam.transform.LookAt(Vector3.zero);
                EditorUtility.SetDirty(cam.transform);
            }
            rig = SetUpCameras(cam, root.transform, keptCameras, director, controller.EnvironmentMask);
            rig.BoundsMax = map.GroundSize / 2f;   // the scene's map (MapLoader.Build sets it again for each battle's map)
            rig.BoundsMin = -rig.BoundsMax;
            EditorUtility.SetDirty(rig);
        }
        else if (keptCameras != null) Object.DestroyImmediate(keptCameras.gameObject);

        // Battle plays at normal speed and only freezes while the player is giving orders (set once: tune it on the director).
        if (firstBuild)
        {
            director.playbackSpeed = 1f;
            director.holdTimescale = 0f;
            EditorUtility.SetDirty(director);
        }

        // The battle's own components are wired by the battle root (BattleScene.Bind); the scene's pieces are named on it.
        var orders = services.Orders;
        // The top row's pictures, only where none is set (one changed in the Inspector stays).
        if (orders != null && orders.MoveIcon == null) { orders.MoveIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(AbilityIconFolder + "/icon_move.png"); EditorUtility.SetDirty(orders); }
        if (orders != null && orders.FocusIcon == null) { orders.FocusIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(AbilityIconFolder + "/icon_focus.png"); EditorUtility.SetDirty(orders); }
        var launcher = services.Launcher;
        if (launcher != null)
        {
            launcher.FallbackUnitPrefab = unitPrefab;
            launcher.PlayerMaterial = playerMat;
            launcher.EnemyMaterial = enemyMat;
            EditorUtility.SetDirty(launcher);
        }
        services.Context = context;
        services.Maps = loader;
        services.Camera = cam;
        services.CameraRig = rig;
        services.Interaction = rig != null ? rig.transform.parent.GetComponentInChildren<InteractionCamera>(true) : null;
        loader.CameraRig = rig;
        EditorUtility.SetDirty(battle);

        // The campaign loop (preparation, battle, upgrades) runs the battles; the tutorial is offered from its menu.
        if (screens != null)
        {
            screens.Catalog = catalog;
            if (screens.Campaign == null) screens.Campaign = campaign;
            if (screens.Tutorial == null) screens.Tutorial = AssetDatabase.LoadAssetAtPath<TutorialDefinition>(TutorialPath);
            EditorUtility.SetDirty(screens);
        }
        if (firstBuild) controller.StartOnPlay = false;   // the campaign starts the battles (set once)
        EditorUtility.SetDirty(controller);

        BakeNavMesh();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AddToBuildSettings(ScenePath);   // New Battle reloads the scene by name
        AssetDatabase.SaveAssets();
        Debug.Log("CombatTestSceneBuilder: CombatTest built (the campaign's squad vs its first mission on the scene map, navmesh). Tools > Combat Test > Map Builder edits maps. Press Play.");
    }

    /// <summary>The asset at 'path', or null with the path added to 'missing'.</summary>
    private static T Require<T>(string path, List<string> missing) where T : Object
    {
        var a = AssetDatabase.LoadAssetAtPath<T>(path);
        if (a == null) missing.Add(path);
        return a;
    }

    /// <summary>The first hand-made mission's enemies that are there from the start, one per unit, up to StandIns.</summary>
    private static List<UnitDefinition> FirstMissionEnemies(CampaignDefinition campaign)
    {
        var list = new List<UnitDefinition>();
        var mission = campaign.Missions != null ? campaign.Missions.Find(m => m != null) : null;
        if (mission == null || mission.Spec == null) return list;
        foreach (var e in mission.Spec.Enemies)
        {
            if (e == null || e.Unit == null || e.ArriveAfter > 0f) continue;
            for (int i = 0; i < Mathf.Max(1, e.Count) && list.Count < StandIns; i++) list.Add(e.Unit);
        }
        return list;
    }

    /// <summary>
    /// Cinemachine rig: a brain on the main camera blending between TacticalCam (player-driven TacticsCamera) and
    /// CinematicCam (posed by InteractionCamera for unit-vs-unit shots), with an impulse source for hit shake.
    /// 'kept': the rig from the last build (taken out of the old generated root), reused as it is, so what is tuned on its
    /// cameras, TacticsCamera, impulse and InteractionCamera stays; only a part it lacks is made, with these defaults. A
    /// brain already on the camera keeps its settings too. The references between them are set every time.
    /// </summary>
    private static TacticsCamera SetUpCameras(Camera cam, Transform root, Transform kept, PlaybackDirector director, LayerMask environmentMask)
    {
        var oldTactics = cam.GetComponent<TacticsCamera>();   // older builds drove the main camera directly
        if (oldTactics != null) Object.DestroyImmediate(oldTactics);

        var brain = cam.GetComponent<CinemachineBrain>();
        if (brain == null)
        {
            brain = cam.gameObject.AddComponent<CinemachineBrain>();
            brain.IgnoreTimeScale = true;   // blends keep going while the world is frozen for orders
            brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, 0.45f);
            EditorUtility.SetDirty(brain);
        }

        var rig = kept != null ? kept : new GameObject("Cameras").transform;
        rig.SetParent(root, true);

        var tacticalT = rig.Find("TacticalCam");
        CinemachineCamera tactical = tacticalT != null ? tacticalT.GetComponent<CinemachineCamera>() : null;
        if (tactical == null)
        {
            if (tacticalT != null) Object.DestroyImmediate(tacticalT.gameObject);
            tactical = new GameObject("TacticalCam").AddComponent<CinemachineCamera>();
            tactical.transform.SetParent(rig, false);
            tactical.transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            tactical.Lens.FieldOfView = cam.fieldOfView;
            tactical.Priority = 10;
        }
        if (tactical.GetComponent<CinemachineImpulseListener>() == null) tactical.gameObject.AddComponent<CinemachineImpulseListener>();
        var tactics = tactical.GetComponent<TacticsCamera>();
        if (tactics == null) tactics = tactical.gameObject.AddComponent<TacticsCamera>();

        var cinematicT = rig.Find("CinematicCam");
        CinemachineCamera cinematic = cinematicT != null ? cinematicT.GetComponent<CinemachineCamera>() : null;
        if (cinematic == null)
        {
            if (cinematicT != null) Object.DestroyImmediate(cinematicT.gameObject);
            cinematic = new GameObject("CinematicCam").AddComponent<CinemachineCamera>();
            cinematic.transform.SetParent(rig, false);
            cinematic.Lens.FieldOfView = 42f;
            cinematic.Priority = 0;
        }
        if (cinematic.GetComponent<CinemachineImpulseListener>() == null) cinematic.gameObject.AddComponent<CinemachineImpulseListener>();

        var shotsT = rig.Find("InteractionCamera");
        var shots = shotsT != null ? shotsT.gameObject : new GameObject("InteractionCamera");
        shots.transform.SetParent(rig, false);
        var impulse = shots.GetComponent<CinemachineImpulseSource>();
        if (impulse == null)
        {
            impulse = shots.AddComponent<CinemachineImpulseSource>();
            impulse.ImpulseDefinition.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform;
            impulse.ImpulseDefinition.ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Bump;
            impulse.ImpulseDefinition.ImpulseDuration = 0.2f;
        }
        var interaction = shots.GetComponent<InteractionCamera>();
        bool newInteraction = interaction == null;
        if (newInteraction) interaction = shots.AddComponent<InteractionCamera>();
        interaction.Director = director;
        interaction.TacticalCam = tactical;
        interaction.CinematicCam = cinematic;
        interaction.Tactics = tactics;
        interaction.Impulse = impulse;
        if (newInteraction) interaction.EnvironmentMask = environmentMask;
        EditorUtility.SetDirty(interaction);
        return tactics;
    }

    private static void AddToBuildSettings(string path)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (scenes.Exists(s => s.path == path)) return;
        scenes.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static BattleContext.Placement Place(Transform parent, GameObject prefab, string name, UnitDefinition def,
                                                 Team team, Vector3 position, Material mat)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.name = name;
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(team == Team.Player ? Vector3.forward : Vector3.back);
        foreach (var r in go.GetComponentsInChildren<Renderer>()) r.sharedMaterial = mat;
        return new BattleContext.Placement { View = go.GetComponent<UnitView>(), Definition = def, Team = team };
    }

    private static Vector3 Spawn(MapTemplate map, Team team, int index, Vector3 fallback)
    {
        var spawns = map != null ? map.Spawns(team) : null;
        return spawns != null && index < spawns.Count ? spawns[index] : fallback;
    }

    /// <summary>Puts the capsule on the unit's feet (the root is the sim position) and onto the Units layer,
    /// which is excluded from sight checks so units never block their own line of sight.</summary>
    private static void FixUnitPrefab(int unitLayer)
    {
        var root = PrefabUtility.LoadPrefabContents(UnitPrefabPath);
        try
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = unitLayer;
            var model = root.transform.Find("Model");
            if (model != null)
            {
                model.localPosition = new Vector3(0f, 1f, 0f);
                model.localRotation = Quaternion.identity;
            }
            var view = root.GetComponent<UnitView>();
            if (view != null && view.VfxAnchor == null)
            {
                var anchor = new GameObject("VfxAnchor");
                anchor.layer = unitLayer;
                anchor.transform.SetParent(root.transform, false);
                anchor.transform.localPosition = new Vector3(0f, 1.2f, 0f);
                view.VfxAnchor = anchor.transform;
            }
            PrefabUtility.SaveAsPrefabAsset(root, UnitPrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    internal static void BakeNavMesh()
    {
        var surface = Object.FindFirstObjectByType<NavMeshSurface>();
        if (surface == null) { Debug.LogWarning("CombatTestSceneBuilder: no NavMeshSurface in the scene; skipping bake."); return; }

        string path = surface.navMeshData != null ? AssetDatabase.GetAssetPath(surface.navMeshData) : null;
        if (string.IsNullOrEmpty(path)) path = DefaultNavMeshPath;

        surface.BuildNavMesh();
        if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
        EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
        AssetDatabase.CreateAsset(surface.navMeshData, path);
        EditorUtility.SetDirty(surface);
    }

    private static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = System.IO.Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(folder));
    }
}
