using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The Controls screen (UI Toolkit: Assets/UI/Controls): every action the player can rebind, with its key or mouse
    /// button and its gamepad button. Clicking one waits for the new key (GameInput.Rebind; Esc cancels); Reset all puts
    /// every binding back. Rebindings are saved at once (GameInput.SaveOverrides) and show everywhere that names a key
    /// (ControlsLegend, the order buttons, the tutorial). Opened from the controls legend and the new-campaign screen; while
    /// it is up the game's controls and the IMGUI panels step aside (UiModal). Cancel (Esc, B) closes it.
    /// Labels: GameText controls.screen.*, controls.map.&lt;Map&gt;, controls.action.&lt;Map&gt;.&lt;Action&gt;[.&lt;part&gt;].
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class ControlsScreen : MonoBehaviour
    {
        /// <summary>The actions offered, by map. The UI map's pointer, navigation and submit/cancel are left out: menus need them as they are.</summary>
        private static readonly string[] Maps = { "Orders", "Camera", "Replay", "UI", "Dev" };
        private static readonly HashSet<string> Fixed = new HashSet<string> { "UI/Point", "UI/Click", "UI/RightClick", "UI/MiddleClick", "UI/ScrollWheel", "UI/Navigate", "UI/Submit", "UI/Cancel" };

        private UIDocument document;
        private VisualElement backdrop;
        private ScrollView list;
        private Label hint;
        private InputActionRebindingExtensions.RebindingOperation rebinding;
        private Button waitingButton;
        // A rebinding asked for by a press that is still held (the click, Enter, A): it starts once that is let go.
        private System.Action pendingRebind;
        private readonly List<System.Action> refreshers = new List<System.Action>();

        public bool IsOpen { get; private set; }
        public event System.Action Closed;

        private void Awake()
        {
            document = GetComponent<UIDocument>();
        }

        private void OnEnable()
        {
            var root = document.rootVisualElement;
            backdrop = root.Q("backdrop");
            list = root.Q<ScrollView>("list");
            hint = root.Q<Label>("hint");
            root.Q<Button>("resetButton").clicked += ResetAll;
            root.Q<Button>("closeButton").clicked += Close;
            Texts(root);
            backdrop.AddToClassList("hidden");
            IsOpen = false;
        }

        private void OnDisable()
        {
            StopRebinding();
            if (IsOpen) { IsOpen = false; UiModal.Pop(); }
        }

        private static void Texts(VisualElement root)
        {
            root.Q<Label>("title").text = GameText.Get("controls.screen.title", "Controls");
            root.Q<Label>("subtitle").text = GameText.Get("controls.screen.subtitle", "Click a binding, then press the key or button to use instead. Esc cancels.");
            root.Q<Label>("actionHeader").text = GameText.Get("controls.screen.action", "Action");
            root.Q<Label>("keyboardHeader").text = GameText.Get("controls.screen.keyboard", "Keyboard and mouse");
            root.Q<Label>("gamepadHeader").text = GameText.Get("controls.screen.gamepad", "Gamepad");
            root.Q<Button>("resetButton").text = GameText.Get("controls.screen.reset", "Reset all");
            root.Q<Button>("closeButton").text = GameText.Get("controls.screen.close", "Close");
        }

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            UiModal.Push();
            Build();
            backdrop.RemoveFromClassList("hidden");
            hint.text = "";
            var close = document.rootVisualElement.Q<Button>("closeButton");
            close.schedule.Execute(() => close.Focus());   // a gamepad can navigate from here
        }

        public void Close()
        {
            if (!IsOpen) return;
            StopRebinding();
            IsOpen = false;
            backdrop.AddToClassList("hidden");
            UiModal.Pop();
            if (Closed != null) Closed();
        }

        private void Update()
        {
            if (!IsOpen) return;
            if (pendingRebind != null)
            {
                if (PressHeld()) return;
                var start = pendingRebind;
                pendingRebind = null;
                start();
                return;
            }
            if (rebinding == null && GameInput.Take(GameInput.UI.Cancel)) Close();
        }

        /// <summary>Is the press that asked for a rebinding still down (it would be taken as the new binding)?</summary>
        private static bool PressHeld()
        {
            var mouse = Mouse.current; var keyboard = Keyboard.current; var pad = Gamepad.current;
            return (mouse != null && mouse.leftButton.isPressed) || (keyboard != null && (keyboard.enterKey.isPressed || keyboard.numpadEnterKey.isPressed || keyboard.spaceKey.isPressed))
                || (pad != null && pad.buttonSouth.isPressed);
        }

        // ------------------------------------------------------------------ the rows

        private void Build()
        {
            list.Clear();
            refreshers.Clear();
            int row = 0;
            foreach (var mapName in Maps)
            {
                var map = GameInput.Controls.asset.FindActionMap(mapName);
                if (map == null) continue;
                var mapLabel = new Label(GameText.Get("controls.map." + mapName, mapName));
                mapLabel.AddToClassList("controls-map");
                bool any = false;
                list.Add(mapLabel);
                foreach (var action in map.actions)
                {
                    if (Fixed.Contains(mapName + "/" + action.name)) continue;
                    foreach (var part in Parts(action))
                    {
                        int key = GameInput.BindingIndex(action, part, false), pad = GameInput.BindingIndex(action, part, true);
                        if (key < 0 && pad < 0) continue;
                        list.Add(Row(mapName, action, part, key, pad, row++ % 2 == 1));
                        any = true;
                    }
                }
                if (!any) list.Remove(mapLabel);
            }
        }

        /// <summary>The rows an action has: one, or one per part of its composites ("up", "down"...; "positive", "negative").</summary>
        private static List<string> Parts(InputAction action)
        {
            var parts = new List<string>();
            bool plain = false;
            foreach (var b in action.bindings)
            {
                if (b.isPartOfComposite) { if (!parts.Contains(b.name)) parts.Add(b.name); }
                else if (!b.isComposite) plain = true;
            }
            if (plain) parts.Insert(0, null);
            return parts;
        }

        private VisualElement Row(string mapName, InputAction action, string part, int keyIndex, int padIndex, bool alt)
        {
            var row = new VisualElement();
            row.AddToClassList("controls-row");
            if (alt) row.AddToClassList("controls-row--alt");
            string id = "controls.action." + mapName + "." + action.name + (part != null ? "." + part : "");
            string name = ObjectNames(action.name) + (part != null ? " (" + part + ")" : "");
            var label = new Label(GameText.Get(id, name));
            label.AddToClassList("controls-action");
            row.Add(label);
            row.Add(Cell(action, keyIndex, false));
            row.Add(Cell(action, padIndex, true));
            return row;
        }

        private Button Cell(InputAction action, int index, bool gamepad)
        {
            var button = new Button();
            button.AddToClassList("controls-binding");
            if (index < 0)
            {
                button.text = GameText.Get("controls.screen.none", "-");
                button.AddToClassList("controls-binding--empty");
                button.SetEnabled(false);
                return button;
            }
            System.Action refresh = () => button.text = Shown(action, index);
            refresh();
            refreshers.Add(refresh);
            button.clicked += () => AskRebind(action, index, gamepad, button);
            return button;
        }

        private static string Shown(InputAction action, int index)
        {
            string s = action.GetBindingDisplayString(index);
            return string.IsNullOrEmpty(s) ? GameText.Get("controls.screen.unbound", "(none)") : s;
        }

        // ------------------------------------------------------------------ rebinding

        private void AskRebind(InputAction action, int index, bool gamepad, Button button)
        {
            if (rebinding != null || pendingRebind != null) return;
            waitingButton = button;
            button.text = GameText.Get(gamepad ? "controls.screen.waiting_pad" : "controls.screen.waiting", gamepad ? "Press a button..." : "Press a key...");
            button.AddToClassList("controls-binding--waiting");
            hint.text = GameText.Get("controls.screen.cancel_hint", "Esc cancels.");
            pendingRebind = () =>
            {
                rebinding = GameInput.Rebind(action, index, gamepad, bound =>
                {
                    rebinding = null;
                    UiModal.Apply();   // the rebinding turned every control back on: the game's stay off while this is up
                    if (waitingButton != null) waitingButton.RemoveFromClassList("controls-binding--waiting");
                    waitingButton = null;
                    hint.text = bound ? Conflict(action, index) : "";
                    foreach (var r in refreshers) r();
                });
            };
        }

        /// <summary>A warning if the new binding is also another action's in the same map (both would act on it).</summary>
        private static string Conflict(InputAction action, int index)
        {
            string path = action.bindings[index].effectivePath;
            foreach (var other in action.actionMap.actions)
            {
                if (other == action) continue;
                foreach (var b in other.bindings)
                    if (b.effectivePath == path)
                        return GameText.Format("controls.screen.conflict", "{0} is also {1}.", action.GetBindingDisplayString(index), GameText.Get("controls.action." + action.actionMap.name + "." + other.name, ObjectNames(other.name)));
            }
            return "";
        }

        private void StopRebinding()
        {
            pendingRebind = null;
            if (rebinding != null) { rebinding.Cancel(); rebinding = null; }
        }

        private void ResetAll()
        {
            StopRebinding();
            GameInput.ResetOverrides();
            hint.text = GameText.Get("controls.screen.reset_done", "Every control is back to its default.");
            foreach (var r in refreshers) r();
        }

        /// <summary>"RotateAim" as "Rotate Aim", "Ability1" as "Ability 1".</summary>
        private static string ObjectNames(string id)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                if (i > 0 && ((char.IsUpper(c) && !char.IsUpper(id[i - 1])) || (char.IsDigit(c) && !char.IsDigit(id[i - 1])))) sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
