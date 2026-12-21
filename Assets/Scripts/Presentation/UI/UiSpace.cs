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

        /// <summary>One pixel of the screen in panel units ('e': anything on the panel).</summary>
        public static float Pixel(VisualElement e)
        {
            float scale = e != null && e.panel != null ? e.scaledPixelsPerPoint : 0f;
            return scale > 0f ? 1f / scale : 1f;
        }

        /// <summary>
        /// 'at' on a whole screen pixel. Layout rounds an element's edges to pixels, so the same popup is a pixel wider at one
        /// position than at another, at any scale where its size isn't a whole number of pixels (1920x1080 and 2560x1440, not
        /// 1600x900). One placed from its own size (centred on the cursor) then moves, comes out the other width, and moves
        /// back, every frame. Place those with this and SteadySize.
        /// </summary>
        public static Vector2 Snap(VisualElement e, Vector2 at)
        {
            float px = Pixel(e);
            return new Vector2(Mathf.Round(at.x / px) * px, Mathf.Round(at.y / px) * px);
        }

        /// <summary>A size that only follows a real change: kept while the new one is within a pixel or so of it (rounding:
        /// Snap). Placing from it can't set off the next change of size.</summary>
        public struct SteadySize
        {
            private Vector2 size;
            public Vector2 Of(VisualElement e, float w, float h)
            {
                float slack = Pixel(e) * 1.5f;
                if (Mathf.Abs(w - size.x) > slack || Mathf.Abs(h - size.y) > slack) size = new Vector2(w, h);
                return size;
            }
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
