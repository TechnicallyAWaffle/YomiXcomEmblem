using UnityEngine.InputSystem;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Press Alt to see the battle itself (press it again to bring everything back; BattleHUD says how): every panel, label and popup hides
    /// except the windup bars and the health and strain bars. Each UI script checks On before drawing what should go. In a
    /// live battle (not a replay) it is also the tactical view (TacticalView): terrain and models see-through with solid
    /// edges, no effects, and arrows along every targeting line, weakpoints highlighted (CombatVfx.Tactical).
    /// Over an ability with a popup up, the same key is for the popup's details instead (AbilityDetails).
    /// The key flips it as the press comes in (the action's performed callback), so a press counts whichever script reads
    /// On first that frame, or none (it used to be polled with WasPressedThisFrame by whoever asked, and could be missed).
    /// </summary>
    public static class UiDeclutter
    {
        private static bool on;
        private static GameControls hooked;   // the controls instance the toggle listens to (a new one after a domain reload)

        public static bool On
        {
            get { Listen(); return on; }
        }

        /// <summary>Hide (true) or bring back (false) the UI, as Alt does: a replay starts hidden.</summary>
        public static void Set(bool hidden) { Listen(); on = hidden; }

        private static void Listen()
        {
            var controls = GameInput.Controls;
            if (hooked == controls) return;
            hooked = controls;
            controls.UI.Declutter.performed += Toggle;
        }

        private static void Toggle(InputAction.CallbackContext context)
        {
            if (!on && AbilityDetails.Claims(context.control)) return;   // over an ability, the key opens its popup up
            on = !on;
        }
    }
}
