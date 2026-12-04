using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Is the cursor on the interface rather than the battle? Everything that reads world clicks (the orders) asks OverUi
    /// first. The UI Toolkit screens are asked directly (the topmost pickable element under the cursor, document roots and
    /// anything set to PickingMode.Ignore left out); the IMGUI panels that are still IMGUI say where they are each frame
    /// (Block, from their OnGUI, in UiScale units).
    /// </summary>
    public static class UiPointer
    {
        private static readonly List<IPanel> panels = new List<IPanel>();
        private static readonly List<Rect> blocked = new List<Rect>(), blockedLast = new List<Rect>();
        private static int blockedFrame = -1;

        /// <summary>A UI Toolkit panel to look in (a document's: every document on the same PanelSettings shares one).</summary>
        public static void Register(IPanel panel)
        {
            if (panel != null && !panels.Contains(panel)) panels.Add(panel);
        }

        /// <summary>An IMGUI panel's rect this frame (UiScale units, outside any group): the cursor on it is on the interface.</summary>
        public static void Block(Rect guiRect)
        {
            Roll();
            blocked.Add(guiRect);
        }

        /// <summary>The cursor (GameInput.PointerPosition) is over a pickable UI Toolkit element or a blocking IMGUI rect.</summary>
        public static bool OverUi { get { return Over(GameInput.PointerPosition); } }

        /// <summary>Is 'screen' (pixels, bottom-left origin) over the interface?</summary>
        public static bool Over(Vector2 screen)
        {
            Roll();
            Vector2 top = new Vector2(screen.x, Screen.height - screen.y);
            for (int i = panels.Count - 1; i >= 0; i--)
            {
                var panel = panels[i];
                if (panel == null || panel.visualTree == null) { panels.RemoveAt(i); continue; }
                var picked = panel.Pick(RuntimePanelUtils.ScreenToPanel(panel, top));
                if (picked != null && !IsRoot(picked)) return true;
            }
            // IMGUI rects: this frame's, or the last frame's (OnGUI runs after Update, where clicks are read).
            Vector2 gui = top / UiScale.Factor;
            foreach (var r in blocked) if (r.Contains(gui)) return true;
            foreach (var r in blockedLast) if (r.Contains(gui)) return true;
            return false;
        }

        private static bool IsRoot(VisualElement e)
        {
            return e.parent == null || e.ClassListContains("unity-ui-document__root") || e is TemplateContainer && e.parent.parent == null;
        }

        private static void Roll()
        {
            if (blockedFrame == Time.frameCount) return;
            blockedLast.Clear();
            if (blockedFrame == Time.frameCount - 1) blockedLast.AddRange(blocked);
            blocked.Clear();
            blockedFrame = Time.frameCount;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad() { panels.Clear(); blocked.Clear(); blockedLast.Clear(); blockedFrame = -1; }
    }
}
