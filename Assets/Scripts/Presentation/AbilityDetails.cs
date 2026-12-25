using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The held key (UI/Details, Alt by default) that opens an ability's popup up: its stats, the popups for the statuses it
    /// names (StatusTipStack) and the abilities it casts or opens. Without it the popup is the ability's words and a prompt naming the key (AbilityTipGroup).
    /// It shares its default key with the tactical view (UiDeclutter): over an ability the press is for its details.
    /// </summary>
    public static class AbilityDetails
    {
        private static int shownFrame = -10;

        public static bool Held { get { return GameInput.UI.Details.IsPressed(); } }

        public static string Prompt
        {
            get { return GameText.Format("tip.details_prompt", "Hold {0} to view details", GameInput.DisplayFirst(GameInput.UI.Details).ToUpperInvariant()); }
        }

        /// <summary>The key was pressed this frame for the details of the popup that is up.</summary>
        internal static bool Pressed { get { return Time.frameCount - shownFrame <= 1 && GameInput.UI.Details.WasPressedThisFrame(); } }

        /// <summary>A popup with details to open is up this frame.</summary>
        internal static void NoteShown() { shownFrame = Time.frameCount; }

        /// <summary>Is the press of 'control' coming in for the details of the popup that is up: did it press their key too?</summary>
        internal static bool Claims(InputControl control)
        {
            if (Time.frameCount - shownFrame > 1) return false;
            // Not by comparing controls: one key can be two of them ("alt" and "leftAlt", when only one of the actions is rebound).
            foreach (var c in GameInput.UI.Details.controls)
            {
                var button = c as ButtonControl;
                if (button != null && button.device == control.device && button.wasPressedThisFrame) return true;
            }
            return false;
        }
    }
}
