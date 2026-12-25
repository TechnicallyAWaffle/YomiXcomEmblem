using UnityEngine.InputSystem;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Press Alt to see the battle itself (press it again to bring everything back; BattleHUD says how): every panel, label and popup hides
    /// except the windup bars and the health and strain bars. Each UI script checks On before drawing what should go. In a
    /// live battle (not a replay) it is also the tactical view (TacticalView): terrain and models see-through with solid
    /// edges, no effects, and arrows along every targeting line, weakpoints highlighted (CombatVfx.Tactical).
    /// In a replay it goes through three states: everything, the bars alone, and nothing at all (Bare).
    /// Over an ability with a popup up, the same key is for the popup's details instead (AbilityDetails).
    /// The key flips it as the press comes in (the action's performed callback), so a press counts whichever script reads
    /// On first that frame, or none (it used to be polled with WasPressedThisFrame by whoever asked, and could be missed).
    /// </summary>
    public static class UiDeclutter
    {
        private enum Shown { All, Bars, Nothing }
        private static Shown shown;
        private static bool replay;
        private static GameControls hooked;   // the controls instance the toggle listens to (a new one after a domain reload)

        public static bool On
        {
            get { Listen(); return shown != Shown.All; }
        }

        /// <summary>Nothing of the interface at all: a replay's third state.</summary>
        public static bool Bare { get { Listen(); return shown == Shown.Nothing; } }

        /// <summary>Would the key hide the rest now (a replay down to its bars)?</summary>
        public static bool BareNext { get { Listen(); return replay && shown == Shown.Bars; } }

        /// <summary>Hide (true) or bring back (false) the UI, as Alt does. 'inReplay': a replay (it starts hidden), where Alt
        /// goes through a third state with nothing on screen.</summary>
        public static void Set(bool hidden, bool inReplay = false) { Listen(); shown = hidden ? Shown.Bars : Shown.All; replay = inReplay; }

        private static void Listen()
        {
            var controls = GameInput.Controls;
            if (hooked == controls) return;
            hooked = controls;
            controls.UI.Declutter.performed += Toggle;
        }

        private static void Toggle(InputAction.CallbackContext context)
        {
            if (shown == Shown.All && AbilityDetails.Claims(context.control)) return;   // over an ability, the key opens its popup up
            shown = shown == Shown.All ? Shown.Bars : shown == Shown.Bars && replay ? Shown.Nothing : Shown.All;
        }
    }
}
