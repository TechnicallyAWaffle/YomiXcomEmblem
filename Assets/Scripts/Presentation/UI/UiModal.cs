using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A UI Toolkit screen over the battle (Controls...): while one is up, the game's own controls (Orders, Camera, Replay,
    /// Dev maps) are off and the IMGUI panels don't draw (each checks Open first), so only the screen takes input and shows.
    /// The UI map (pointer, navigate, submit, cancel) stays on for the screen. Screens nest: Push on open, Pop on close.
    /// </summary>
    public static class UiModal
    {
        private static int depth;

        public static bool Open { get { return depth > 0; } }

        public static void Push()
        {
            depth++;
            Apply();
        }

        public static void Pop()
        {
            if (depth == 0) return;
            depth--;
            Apply();
        }

        private static bool inputHeld;

        /// <summary>Something in the battle takes every press for now (EnemyInspector: any of them ends it): the game's own
        /// controls are off as for a screen, and the interface's toggles too, but the battle's interface still shows.</summary>
        public static bool InputHeld
        {
            get { return inputHeld; }
            set { if (inputHeld != value) { inputHeld = value; Apply(); } }
        }

        /// <summary>Set the game's maps to match (after something enabled every map, a finished rebinding say).</summary>
        public static void Apply()
        {
            var c = GameInput.Controls;
            if (Open || inputHeld) { c.Orders.Disable(); c.Camera.Disable(); c.Replay.Disable(); c.Dev.Disable(); }
            else { c.Orders.Enable(); c.Camera.Enable(); c.Replay.Enable(); c.Dev.Enable(); }
            if (inputHeld) { c.UI.ToggleControls.Disable(); c.UI.Declutter.Disable(); }
            else { c.UI.ToggleControls.Enable(); c.UI.Declutter.Enable(); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad() { depth = 0; inputHeld = false; }
    }
}
