using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Where things are on a UI Toolkit panel (panel units, top-left origin): its size, the cursor, a world point, and the
    /// scale against the IMGUI (UiScale) units the remaining IMGUI panels and their rects (ScreenRect, BottomReserved) use.
    /// The PanelSettings match UiScale, so the scale is 1 in practice; converting keeps it right if they ever differ.
    /// </summary>
    public static class UiSpace
    {
        /// <summary>The panel's width and height ('root': a document's root), the screen in GUI units until it is laid out.</summary>
        public static Vector2 Size(VisualElement root)
        {
            float w = root != null ? root.resolvedStyle.width : float.NaN, h = root != null ? root.resolvedStyle.height : float.NaN;
            return new Vector2(float.IsNaN(w) || w <= 0f ? UiScale.Width : w, float.IsNaN(h) || h <= 0f ? UiScale.Height : h);
        }

        /// <summary>Panel units per IMGUI (UiScale) unit.</summary>
        public static float GuiToPanel(VisualElement root) { return UiScale.Factor * Size(root).x / Mathf.Max(1, Screen.width); }

        /// <summary>A panel rect in IMGUI units (empty stays empty).</summary>
        public static Rect ToGui(VisualElement root, Rect panelRect)
        {
            if (panelRect.width <= 0f || float.IsNaN(panelRect.height)) return new Rect();
            float k = GuiToPanel(root);
            return new Rect(panelRect.x / k, panelRect.y / k, panelRect.width / k, panelRect.height / k);
        }

        /// <summary>
        /// The cursor in panel units. 'hover': only while it should hover anything (the window focused, the cursor on the
        /// screen), as IMGUI's UiScale.Hovering did; a press is read either way.
        /// </summary>
        public static bool Pointer(VisualElement root, out Vector2 at, bool hover)
        {
            at = Vector2.zero;
            if (root == null || root.panel == null) return false;
            Vector2 p = GameInput.PointerPosition;
            if (hover && (!Application.isFocused || p.x < 0f || p.y < 0f || p.x > Screen.width || p.y > Screen.height)) return false;
            at = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(p.x, Screen.height - p.y));
            return true;
        }

        /// <summary>A world point in panel units; false behind the camera.</summary>
        public static bool WorldToPanel(VisualElement root, Camera cam, Vector3 world, out Vector2 at)
        {
            at = Vector2.zero;
            if (cam == null || root == null || root.panel == null || cam.WorldToScreenPoint(world).z <= 0f) return false;
            at = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, world, cam);
            return true;
        }

        /// <summary>Show or hide 'e' (the theme's .hidden).</summary>
        public static void Show(VisualElement e, bool shown) { e.EnableInClassList("hidden", !shown); }
    }
}
