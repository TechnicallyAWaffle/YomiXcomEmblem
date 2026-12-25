using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The battle's services: every scene piece the battle's components work with. The composition root (BattleScene)
    /// holds one and hands it to each component (IBattleBound.Bind), so no component looks another up.
    /// </summary>
    [System.Serializable]
    public class BattleServices
    {
        [Header("The battle (on the BattleRoot prefab)")]
        public BattleController Controller;
        public PlaybackDirector Director;
        public BattleLauncher Launcher;
        public CampaignScreens Campaign;
        public PlayerOrdersUI Orders;
        public BattleHUD Hud;
        public CombatVfx Vfx;
        public TimelineBar Timeline;
        public TutorialRunner Tutorial;

        [Header("Displays (on the BattleRoot prefab; each shows only what its battle has)")]
        public DeliveranceDistortion Distortion;
        public SummonViews Summons;
        public DodgeMoment Dodge;
        public ReplayControls Replay;
        public TemperanceDisplay Temperance;
        public TacticalView Tactical;
        public PredictionView Prediction;
        public UnitPanel UnitPanel;
        public EnemyInspector Inspector;
        public DownedMoment Downed;
        public ShowcaseCamera Showcase;
        public ExecutionCamera Execution;

        /// <summary>Focused View: the battle darkened around the units something picks out (made here, not on the prefab).</summary>
        [System.NonSerialized] public readonly FocusedView Focus = new FocusedView();

        [Header("UI Toolkit screens (on the BattleRoot prefab)")]
        public ControlsScreen Controls;
        public NewCampaignView NewCampaign;

        [Header("The scene (set on the scene's instance)")]
        public BattleContext Context;
        public MapLoader Maps;
        public Camera Camera;
        public TacticsCamera CameraRig;
        public InteractionCamera Interaction;
    }

    /// <summary>A component the composition root wires up (BattleScene, before anything's Awake): it takes the services
    /// it needs from 'services' instead of finding them.</summary>
    public interface IBattleBound
    {
        void Bind(BattleServices services);
    }

    /// <summary>
    /// The battle scene's composition root, on the BattleRoot prefab. Before any other battle component wakes, it binds
    /// every IBattleBound under it, and the scene pieces it names (the camera rig, the map loader, the units' context), to
    /// its services. The prefab holds the battle's components (controller, director, launcher, campaign screens, orders,
    /// HUD, effects and the content displays); the scene's instance names the scene's own pieces (Context, Maps, Camera,
    /// CameraRig, Interaction). Tools > Combat Test > Build Scene sets those.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class BattleScene : MonoBehaviour
    {
        public BattleServices Services = new BattleServices();

        private void Awake()
        {
            var s = Services;
            if (s.Controller == null || s.Director == null || s.Context == null || s.Camera == null)
                Debug.LogError("BattleScene: the battle root is missing its Controller, Director, Context or Camera (Tools > Combat Test > Build Scene sets them).", this);
            s.Focus.Camera = s.Camera;
            foreach (var b in GetComponentsInChildren<IBattleBound>(true)) b.Bind(s);
            // The scene's own pieces (not under the root).
            BindOutside(s.Context, s);
            BindOutside(s.Maps, s);
            BindOutside(s.CameraRig, s);
            BindOutside(s.Interaction, s);
        }

        private void OnDestroy() { Services.Focus.Clear(); }

        private void BindOutside(Component c, BattleServices s)
        {
            var b = c as IBattleBound;
            if (b != null && !c.transform.IsChildOf(transform)) b.Bind(s);
        }
    }
}
