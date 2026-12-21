using UnityEngine;
using TacticsGame.Core;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Top-right panel listing the battle's controls: each row's key is what its GameControls action is bound to now
    /// (GameInput), read as it comes up. The ToggleControls action (H) shows or hides it; it starts hidden, a note in the
    /// corner naming the key. Whether it is open is kept for the rest of the session: the scene reloads between screens (the
    /// upgrade phase). UI Toolkit (Assets/UI/Controls/ControlsLegend.uxml, a document of its own): under the orders and their
    /// popups in a battle, over the campaign's screens.
    /// </summary>
    public class ControlsLegend : MonoBehaviour, IBattleBound
    {
        private ControlsScreen screen;
        private CampaignScreens campaign;

        /// <summary>Wired by the composition root (BattleScene): the Controls screen its button opens, and the campaign's
        /// screens (the upgrade screen has its ability list where this panel would be).</summary>
        public void Bind(BattleServices s) { screen = s.Controls; campaign = s.Campaign; }

        private bool Upgrading { get { return campaign != null && campaign.isActiveAndEnabled && campaign.Flow.Screen == CampaignScreen.Upgrades; } }

        public bool StartOpen = false;
        [Tooltip("Its UI document (Assets/UI/Controls/ControlsLegend.uxml).")]
        public UIDocument Document;

        /// <summary>One row: its key column is GameText 'KeyId' formatted with the action's bindings ({0}; a text without
        /// {0} is shown as written), its description GameText 'TextId' (an empty one hides the row).</summary>
        private struct Row
        {
            public string KeyId, KeyDefault, TextId, TextDefault;
            public System.Func<InputAction> Action, Action2;
            public string Key
            {
                get
                {
                    var a = Action != null ? Action() : null; var b = Action2 != null ? Action2() : null;
                    return GameText.Format(KeyId, KeyDefault, a != null ? GameInput.Display(a) : "", b != null ? GameInput.Display(b) : "");
                }
            }
            public string Text { get { return GameText.Get(TextId, TextDefault); } }
        }

        private static Row R(string id, string keyDefault, System.Func<InputAction> action, string textDefault, System.Func<InputAction> action2 = null)
        {
            return new Row { KeyId = id + ".key", KeyDefault = keyDefault, TextId = id, TextDefault = textDefault, Action = action, Action2 = action2 };
        }

        private static Row[] CameraKeys()
        {
            var c = GameInput.Camera;
            return new[]
            {
                R("controls.camera.pan", "{0}", () => c.Pan, "Pan"),
                R("controls.camera.pan_drag", "{0}-drag", () => c.DragPan, "Pan"),
                R("controls.camera.rotate_tilt", "{0}-drag", () => c.DragRotate, "Rotate / tilt"),
                R("controls.camera.rotate", "{0}", () => c.Rotate, "Rotate"),
                R("controls.camera.zoom", "{0}", () => c.Zoom, "Zoom"),
                R("controls.camera.center_on_orders", "{0}", () => GameInput.Orders.Recenter, "Center on the unit giving orders"),
                R("controls.camera.center_on_hovered", "Hover timeline", null, "Center on that unit"),
                R("controls.camera.replay_camera", "{0}", () => c.CycleView, "Replay camera: cinematic / none (no cinematic effects)"),
            };
        }

        private static Row[] OrderKeys()
        {
            var o = GameInput.Orders; var r = GameInput.Replay;
            return new[]
            {
                R("controls.orders.ability", "{0}", () => null, "Use ability (again: repeat a follow-up)"),
                R("controls.orders.move", "{0}", () => o.Move, "Move"),
                R("controls.orders.transcended_move", "Hold {0}", () => o.Move, "Transcended Move"),
                R("controls.orders.dash", "{0}", () => o.Dash, "Dash"),
                R("controls.orders.block", "{0}", () => o.Block, "Block (or your class's own guard)"),
                R("controls.orders.focus", "Hold {0}", () => o.Focus, "Focus or keep charging (time slows)"),
                R("controls.orders.pick", "{0}", () => o.Select, "Pick target / point / dash spot"),
                R("controls.orders.free_aim", "Hold {0} 1s", () => o.Select, "Aim a single-target ability that way (hits the closest in a 90\u00b0 cone)"),
                R("controls.orders.details", "Hold {0}", () => GameInput.UI.Details, "Over an ability: its stats and related abilities"),
                R("controls.orders.queue", "{0}", () => o.Queue, "Planning Mode: queue several orders (again: send them)"),
                R("controls.orders.confirm", "{0}", () => o.Confirm, "Send the plan"),
                R("controls.orders.undo", "{0}", () => o.Undo, "Undo the last planned order"),
                R("controls.orders.cycle", "{0}", () => o.CycleUnit, "Next unit that can act or is on its way (cancel its move)"),
                R("controls.orders.back", "{0} / {1}", () => o.Context, "Back", () => o.Back),
                R("controls.orders.replay", "{0}", () => r.Watch, "Replay (after the battle)"),
                R("controls.orders.replay_play", "{0} / {1}", () => r.PlayPause, "Replay: pause or play / back to the start", () => r.Restart),
                R("controls.orders.replay_seek", "{0} / {1}", () => r.SeekBack, "Replay: 5s back / ahead (or drag the bar)", () => r.SeekForward),
                R("controls.orders.replay_speed", "{0} / {1}", () => r.Slower, "Replay: slower / faster", () => r.Faster),
                R("controls.orders.dev_tools", "{0}", () => GameInput.Dev.DevMenu, "Dev tools (win, heal, god mode...)"),
            };
        }

        /// <summary>The ability slots' keys in one line ("1 - 0, -, =, [, ], \\" by default): each slot's first binding.</summary>
        private static string SlotKeys()
        {
            var keys = new System.Collections.Generic.List<string>();
            for (int i = 0; i < GameInput.AbilitySlots; i++) keys.Add(GameInput.DisplayFirst(GameInput.AbilitySlot(i)));
            return string.Join(" ", keys);
        }

        private static string KeyOf(Row row)
        {
            if (row.KeyId == "controls.orders.ability.key") return GameText.Format(row.KeyId, row.KeyDefault, SlotKeys());
            return row.Key;
        }

        private const float UnderOrders = -7f, OverCampaign = 5f;   // the document's sorting: the HUD is -10, the orders -5, the campaign 1, Controls 10

        private bool open;
        private static bool? remembered;   // open or not, across scene loads (null: not yet decided this session)

        private VisualElement root, layer, closed, panel;
        private float keptClear;   // the room left at the bottom
        private Label closedText, hideText;
        private ScrollView rows;
        private Button change;
        private VisualElement up;   // the one of the two showing

        private void Awake() { open = remembered ?? StartOpen; }

        private bool Ready()
        {
            var r = Document != null ? Document.rootVisualElement : null;
            if (r == null) return false;
            if (r == root) return true;
            root = r;
            closed = closedText = r.Q<Label>("closed");
            layer = r.Q("legendLayer");
            keptClear = 0f;
            panel = r.Q("open");
            rows = r.Q<ScrollView>("rows");
            hideText = r.Q<Label>("hide");
            change = r.Q<Button>("change");
            change.clicked += () => screen.Open();
            up = null;
            UiPointer.Register(r.panel);
            return true;
        }

        private void Update()
        {
            if (!Upgrading && GameInput.Take(GameInput.UI.ToggleControls)) { open = !open; remembered = open; }
        }

        private void LateUpdate()
        {
            if (!Ready()) return;
            // Not under a screen (Controls...), where an enemy's abilities go (EnemyInspector), or in the tactical view (Alt).
            bool shown = !UiModal.Open && !UiModal.InputHeld && !UiDeclutter.On && !Upgrading;
            var now = !shown ? null : open ? panel : closed;
            bool battle = campaign == null || !campaign.isActiveAndEnabled || campaign.Flow.Screen == CampaignScreen.Battle;
            float order = battle ? UnderOrders : OverCampaign;
            if (Document.sortingOrder != order) Document.sortingOrder = order;
            // It ends above the order bar (and scrolls if it must).
            float bottom = battle ? PlayerOrdersUI.BottomReserved * UiSpace.GuiToPanel(root) : 0f;
            if (bottom != keptClear) { keptClear = bottom; layer.style.bottom = bottom; }
            if (now == up) return;
            up = now;
            UiSpace.Show(closed, now == closed);
            UiSpace.Show(panel, now == panel);
            // Written as it comes up: the Controls screen, which rebinds, hides it while it is open.
            if (now == closed) closedText.text = GameText.Format("controls.show", "{0}: show controls", GameInput.Display(GameInput.UI.ToggleControls));
            else if (now == panel) Fill();
        }

        private void Fill()
        {
            rows.Clear();
            Section(GameText.Get("controls.camera", "Camera"), CameraKeys());
            Section(GameText.Get("controls.orders", "Orders"), OrderKeys());
            hideText.text = GameText.Format("controls.hide", "{0}: hide this panel", GameInput.Display(GameInput.UI.ToggleControls));
            change.text = GameText.Get("controls.change", "Change keys...");
            UiSpace.Show(change, screen != null);
        }

        private void Section(string heading, Row[] keys)
        {
            Text(rows, heading, "legend__heading");
            foreach (var key in keys)
            {
                string text = key.Text;
                if (!GameText.Shown(text)) continue;
                var row = new VisualElement();
                row.AddToClassList("legend__row");
                Text(row, KeyOf(key), "legend__key");
                Text(row, text, "legend__text");
                rows.Add(row);
            }
        }

        private static void Text(VisualElement to, string text, string style)
        {
            var label = new Label(text);
            label.AddToClassList(style);
            to.Add(label);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad() { remembered = null; }
    }
}
