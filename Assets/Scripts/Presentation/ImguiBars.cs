using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Health and strain bars for the IMGUI panels that are still IMGUI (UnitPanel). The battle HUD draws its own in UI
    /// Toolkit (HudBar, Assets/UI/Hud); the two follow the same rules: segments of SegmentSize, a shield's blue stretch,
    /// Temperance's gold divider. Goes when the last IMGUI panel does.
    /// </summary>
    public static class ImguiBars
    {
        /// <summary>A shield's stretch of a health bar.</summary>
        public static readonly Color ShieldColor = new Color(0.35f, 0.65f, 1f);
        /// <summary>The gold divider at Temperance's execution threshold on the squad's health bars.</summary>
        public static readonly Color ExecuteDividerColor = new Color(1f, 0.82f, 0.25f);

        /// <summary>
        /// A health bar with its shield in it: health from the left in 'color', then the shield in blue straight after it.
        /// The bar stands for the max health, or for health and shield together when they come to more.
        /// </summary>
        /// <param name="executeAt">Temperance's execution threshold (a share of max health; 0: none): a gold divider there.</param>
        public static void HealthBar(Rect rect, float health, float shield, float max, Color color, float executeAt = 0f)
        {
            health = Mathf.Max(0f, health); shield = Mathf.Max(0f, shield);
            float scale = Mathf.Max(max, health + shield);
            Bar(rect, scale > 0f ? health / scale : 0f, color, scale);
            if (executeAt > 0f && scale > 0f)
            {
                var keep = GUI.color;
                float x = rect.x + rect.width * Mathf.Clamp01(executeAt * max / scale);
                GUI.color = new Color(0f, 0f, 0f, 0.8f);
                GUI.DrawTexture(new Rect(x - 1.5f, rect.y - 3f, 3f, rect.height + 6f), Texture2D.whiteTexture);
                GUI.color = ExecuteDividerColor;
                GUI.DrawTexture(new Rect(x - 0.75f, rect.y - 2f, 1.5f, rect.height + 4f), Texture2D.whiteTexture);
                GUI.color = keep;
            }
            if (shield <= 0f || scale <= 0f) return;
            float x0 = rect.x + rect.width * health / scale, w = rect.width * shield / scale;
            var old = GUI.color;
            GUI.color = ShieldColor;
            GUI.DrawTexture(new Rect(x0, rect.y, Mathf.Max(1f, w), rect.height), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
            GUI.DrawTexture(new Rect(x0, rect.y, Mathf.Max(1f, w), 1f), Texture2D.whiteTexture);   // a lit top edge, so it reads as a layer over the bar
            GUI.color = old;
        }

        /// <summary>A bar filled to 'fill'; with 'max' above 0, cut into segments of SegmentSize.</summary>
        public static void Bar(Rect rect, float fill, Color color, float max = 0f)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(fill), rect.height), Texture2D.whiteTexture);
            GUI.color = old;
            Segments(rect, max);
        }

        /// <summary>How much health or strain each segment of a bar stands for.</summary>
        public const float SegmentSize = 10f;
        /// <summary>Segments closer than this (pixels) are too many to tell apart: none are drawn.</summary>
        public const float MinSegmentWidth = 2.5f;

        /// <summary>Thin dark lines across a bar of 'max' every SegmentSize (the last segment may be shorter).</summary>
        public static void Segments(Rect rect, float max)
        {
            if (max <= SegmentSize + 1e-3f) return;
            float step = rect.width * SegmentSize / max;
            if (step < MinSegmentWidth) return;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.75f);
            for (float v = SegmentSize; v < max - 1e-3f; v += SegmentSize)
                GUI.DrawTexture(new Rect(rect.x + rect.width * v / max - 0.5f, rect.y, 1f, rect.height), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
