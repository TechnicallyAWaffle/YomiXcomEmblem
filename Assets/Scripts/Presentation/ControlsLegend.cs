using UnityEngine;
using TacticsGame.Core;
using UnityEngine.InputSystem;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Top-right panel listing the battle's controls: each row's key is what its GameControls action is bound to now
    /// (GameInput), so a rebinding shows at once. The ToggleControls action (H) shows or hides it (it starts open). Whether it
    /// is open is kept for the rest of the session: the scene reloads between screens (the upgrade phase), and a panel hidden
    /// once stays hidden.
    /// </summary>
    public class ControlsLegend : MonoBehaviour, IBattleBound
    {
        private ControlsScreen screen;
        private CampaignScreens campaign;

        /// <summary>Wired by the composition root (BattleScene): the Controls screen its button opens, and the campaign's
        /// screens (the upgrade screen has its ability list where this panel would be).</summary>
        public void Bind(BattleServices s) { screen = s.Controls; campaign = s.Campaign; }

        private bool Upgrading { get { return campaign != null && campaign.isActiveAndEnabled && campaign.Flow.Screen == CampaignScreen.Upgrades; } }

        public bool StartOpen = true;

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

        // Read each time, so wording edits and rebindings show at once.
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
                R("controls.orders.dash", "{0}", () => o.Dash, "Dash"),
                R("controls.orders.block", "{0}", () => o.Block, "Block (or your class's own guard)"),
                R("controls.orders.vault", "{0}", () => o.Vault, "Vault (leap onto ledges)"),
                R("controls.orders.focus", "Hold {0}", () => o.Focus, "Focus or keep charging (time slows)"),
                R("controls.orders.pick", "{0}", () => o.Select, "Pick target / point / dash spot"),
                R("controls.orders.free_aim", "Hold {0} 1s", () => o.Select, "Aim a single-target ability that way (hits the closest in a 90\u00b0 cone)"),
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

        private bool open;
        private static bool? remembered;   // open or not, across scene loads (null: not yet decided this session)
        private GUIStyle keyStyle, textStyle, headStyle;

        private void Awake() { open = remembered ?? StartOpen; }

        private void Update()
        {
            if (!Upgrading && GameInput.Take(GameInput.UI.ToggleControls)) { open = !open; remembered = open; }
        }

        private void OnGUI()
        {
            if (UiModal.Open || UiModal.InputHeld) return;   // a UI Toolkit screen (Controls...) is up over the battle, or an enemy's abilities are where this goes (EnemyInspector)
            if (UiDeclutter.On) return;   // the tactical view (Alt) hides the UI, this panel too
            if (Upgrading) return;
            UiScale.Begin();
            if (keyStyle == null)
            {
                keyStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 13 };
                keyStyle.normal.textColor = new Color(1f, 0.9f, 0.45f);
                textStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
                headStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 13 };
                headStyle.normal.textColor = new Color(0.7f, 0.85f, 1f);
            }

            const float width = 360f, line = 19f, keyWidth = 130f;
            float x = UiScale.Width - width - 10f, y = 10f;
            if (!open)
            {
                UiPointer.Block(new Rect(x + width - 130f, y, 130f, 24f));   // clicks on it are not clicks in the battle
                GUI.Box(new Rect(x + width - 130f, y, 130f, 24f), GUIContent.none);
                GUI.Label(new Rect(x + width - 122f, y + 3f, 120f, line), GameText.Format("controls.show", "{0}: show controls", GameInput.Display(GameInput.UI.ToggleControls)), textStyle);
                return;
            }

            var cameraKeys = CameraKeys(); var orderKeys = OrderKeys();
            float height = 16f + (Shown(cameraKeys) + Shown(orderKeys) + 3) * line;
            UiPointer.Block(new Rect(x, y, width, height));
            GUI.Box(new Rect(x, y, width, height), GUIContent.none);
            float cy = y + 6f;
            GUI.Label(new Rect(x + 8f, cy, width - 16f, line), GameText.Get("controls.camera", "Camera"), headStyle); cy += line;
            cy = Rows(cameraKeys, x + 8f, cy, keyWidth, width - 16f, line);
            GUI.Label(new Rect(x + 8f, cy, width - 16f, line), GameText.Get("controls.orders", "Orders"), headStyle); cy += line;
            cy = Rows(orderKeys, x + 8f, cy, keyWidth, width - 16f, line);
            GUI.Label(new Rect(x + 8f, cy, width - 16f, line), GameText.Format("controls.hide", "{0}: hide this panel", GameInput.Display(GameInput.UI.ToggleControls)), textStyle);
            if (screen != null && GUI.Button(new Rect(x + width - 118f, cy, 110f, line), GameText.Get("controls.change", "Change keys..."))) screen.Open();
        }

        private static int Shown(Row[] rows)
        {
            int n = 0;
            foreach (var row in rows) if (GameText.Shown(row.Text)) n++;
            return n;
        }

        private float Rows(Row[] rows, float x, float y, float keyWidth, float width, float line)
        {
            foreach (var row in rows)
            {
                string text = row.Text;
                if (!GameText.Shown(text)) continue;
                GUI.Label(new Rect(x, y, keyWidth, line), KeyOf(row), keyStyle);
                GUI.Label(new Rect(x + keyWidth, y, width - keyWidth, line), text, textStyle);
                y += line;
            }
            return y;
        }
    }
}
