using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The game's controls: one GameControls instance (generated from Assets/Input/GameControls.inputactions), its action
    /// maps per context (Orders, Camera, Replay, UI, Dev, Inspect) all enabled; each reader acts only in its own context. Every key and
    /// button the game reads goes through here, so rebinding one rebinds it everywhere and ControlsLegend shows what it is
    /// bound to now. Rebinding overrides are kept as JSON in PlayerPrefs (per machine, not per campaign).
    /// </summary>
    public static class GameInput
    {
        private const string OverridesKey = "input.binding_overrides";
        private const string KeyboardMouse = "Keyboard&Mouse";
        private const string GamepadScheme = "Gamepad";

        private static GameControls controls;

        /// <summary>The controls, created and enabled on first use with the saved overrides.</summary>
        public static GameControls Controls
        {
            get
            {
                if (controls == null)
                {
                    controls = new GameControls();
                    LoadOverrides();
                    controls.Enable();
                }
                return controls;
            }
        }

        public static GameControls.OrdersActions Orders { get { return Controls.Orders; } }
        public static GameControls.CameraActions Camera { get { return Controls.Camera; } }
        public static GameControls.ReplayActions Replay { get { return Controls.Replay; } }
        public static GameControls.UIActions UI { get { return Controls.UI; } }
        public static GameControls.DevActions Dev { get { return Controls.Dev; } }
        public static GameControls.InspectActions Inspect { get { return Controls.Inspect; } }

        /// <summary>The pointer in screen pixels (bottom-left origin), as Input.mousePosition was. The device can report NaN
        /// (the Editor's Game view not focused yet as Play starts): then the last real position, so no caller (camera
        /// drag, picking rays) ever gets NaN.</summary>
        public static Vector3 PointerPosition
        {
            get
            {
                var p = UI.Point.ReadValue<Vector2>();
                if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsInfinity(p.x) || float.IsInfinity(p.y)) return lastPointer;
                lastPointer = p;
                return p;
            }
        }

        private static Vector2 lastPointer;

        /// <summary>Orders' ability slot 'index' (0-based: Ability1 is the first button), or null past the last slot.</summary>
        public static InputAction AbilitySlot(int index)
        {
            return index >= 0 && index < AbilitySlots ? Controls.asset.FindAction("Orders/Ability" + (index + 1)) : null;
        }

        /// <summary>How many ability slots have their own key.</summary>
        public const int AbilitySlots = 15;

        /// <summary>An action by "Map/Action" (a tutorial step's key, for instance); null if there is none.</summary>
        public static InputAction Find(string id)
        {
            return string.IsNullOrEmpty(id) ? null : Controls.asset.FindAction(id, false);
        }

        /// <summary>
        /// What 'action' is bound to now, for the player to read ("F", "W/A/S/D / Arrows", "Hold Space" is the caller's
        /// wording): its keyboard and mouse bindings (or gamepad ones with 'gamepad'), joined with " / ".
        /// </summary>
        public static string Display(InputAction action, bool gamepad = false)
        {
            if (action == null) return "";
            string group = gamepad ? GamepadScheme : KeyboardMouse;
            var parts = new List<string>();
            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                var b = bindings[i];
                if (b.isPartOfComposite) continue;
                if (b.isComposite)
                {
                    // A composite's parts carry the group: show it if its first part is in the scheme.
                    if (i + 1 >= bindings.Count || !InGroup(bindings[i + 1], group)) continue;
                }
                else if (!InGroup(b, group)) continue;
                string s = action.GetBindingDisplayString(i);
                if (!string.IsNullOrEmpty(s) && !parts.Contains(s)) parts.Add(s);
            }
            return string.Join(" / ", parts);
        }

        private static bool InGroup(InputBinding b, string group)
        {
            return !string.IsNullOrEmpty(b.groups) && System.Array.IndexOf(b.groups.Split(InputBinding.Separator), group) >= 0;
        }

        private static int takenFrame = -1;
        private static readonly List<InputControl> taken = new List<InputControl>();

        /// <summary>
        /// Was 'action' pressed this frame, by a key no earlier reader took this frame? Takes it if so: two actions on one key
        /// (Enter: a tutorial's Continue and the orders' Confirm) act once. While an IMGUI text field has the keyboard, keys
        /// are its, not the game's.
        /// </summary>
        public static bool Take(InputAction action)
        {
            if (action == null || !action.WasPressedThisFrame()) return false;
            var control = action.activeControl;
            if (GUIUtility.keyboardControl != 0 && (control == null || control.device is Keyboard)) return false;
            if (takenFrame != Time.frameCount) { takenFrame = Time.frameCount; taken.Clear(); }
            if (control != null)
            {
                if (taken.Contains(control)) return false;
                taken.Add(control);
            }
            return true;
        }

        /// <summary>The first keyboard/mouse binding of 'action' only ("1", not "1 / Num 1"): a button's key label.</summary>
        public static string DisplayFirst(InputAction action)
        {
            string all = Display(action);
            int cut = all.IndexOf(" / ", System.StringComparison.Ordinal);
            return cut >= 0 ? all.Substring(0, cut) : all;
        }

        // ------------------------------------------------------------------ rebinding

        /// <summary>The player's rebindings, as saved.</summary>
        public static void LoadOverrides()
        {
            if (controls == null) return;
            string json = PlayerPrefs.GetString(OverridesKey, "");
            controls.asset.RemoveAllBindingOverrides();
            if (string.IsNullOrEmpty(json)) return;
            try { controls.asset.LoadBindingOverridesFromJson(json); }
            catch (System.Exception e) { Debug.LogWarning("GameInput: saved bindings unreadable, using the defaults (" + e.Message + ")"); }
        }

        /// <summary>Keep the current rebindings for next time.</summary>
        public static void SaveOverrides()
        {
            PlayerPrefs.SetString(OverridesKey, Controls.asset.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
        }

        /// <summary>
        /// The binding of 'action' a rebinding row stands for, in one scheme (keyboard and mouse, or 'gamepad'): the
        /// composite part named 'part' ("up", "positive"...: the first composite of the scheme that has it), or with no part
        /// the first plain binding of a button (not a stick, the scroll wheel or the pointer). -1 if the scheme has none.
        /// </summary>
        public static int BindingIndex(InputAction action, string part, bool gamepad)
        {
            string group = gamepad ? GamepadScheme : KeyboardMouse;
            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                var b = bindings[i];
                if (!InGroup(b, group)) continue;
                if (part != null ? b.isPartOfComposite && b.name == part : !b.isPartOfComposite && Rebindable(b)) return i;
            }
            return -1;
        }

        /// <summary>Can the player rebind this binding to a key or button? Not a stick, the dpad as a whole, the scroll wheel
        /// or the pointer: those are values, not presses.</summary>
        public static bool Rebindable(InputBinding b)
        {
            string p = b.effectivePath ?? "";
            return !(p.Contains("Stick") || p.EndsWith("/dpad") || p.Contains("/scroll") || p.Contains("/position") || p.Contains("/delta"));
        }

        /// <summary>
        /// Wait for the next key or button (of the scheme: keyboard and mouse, or 'gamepad') and bind it to 'action''s binding
        /// 'index'. Every control is off meanwhile, so the press acts nowhere else; Esc cancels. 'done' gets true once it is
        /// bound (and saved), false if cancelled. Returns the operation (Cancel it to stop waiting).
        /// </summary>
        public static InputActionRebindingExtensions.RebindingOperation Rebind(InputAction action, int index, bool gamepad, System.Action<bool> done)
        {
            Controls.Disable();
            var op = action.PerformInteractiveRebinding(index)
                .WithCancelingThrough("<Keyboard>/escape")
                .WithControlsExcluding("<Pointer>/position")
                .WithControlsExcluding("<Pointer>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithControlsExcluding("<Gamepad>/leftStick")
                .WithControlsExcluding("<Gamepad>/rightStick")
                .OnMatchWaitForAnother(0.05f);
            if (gamepad) op.WithControlsHavingToMatchPath("<Gamepad>");
            else { op.WithControlsHavingToMatchPath("<Keyboard>"); op.WithControlsHavingToMatchPath("<Mouse>"); }
            if (action.bindings[index].isPartOfComposite) op.WithExpectedControlType("Button");   // a composite's part is a press
            op.OnComplete(o => { o.Dispose(); Controls.Enable(); SaveOverrides(); if (done != null) done(true); })
              .OnCancel(o => { o.Dispose(); Controls.Enable(); if (done != null) done(false); });
            return op.Start();
        }

        /// <summary>Every binding back to its default (and saved so).</summary>
        public static void ResetOverrides()
        {
            Controls.asset.RemoveAllBindingOverrides();
            SaveOverrides();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad()
        {
            if (controls != null) { controls.Disable(); controls.Dispose(); }
            controls = null;
        }
    }
}
