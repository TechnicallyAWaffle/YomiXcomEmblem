using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A cooldown wipe over an ability's tile: a dark pie covering the share of the cooldown still to wait, shrinking
    /// clockwise back to 12 o'clock as it runs down. Drawn with Painter2D; its colour is the element's USS 'color'
    /// (cooldown-wipe in Orders.uss). Fills its parent.
    /// </summary>
    [UxmlElement]
    public partial class CooldownWipe : VisualElement
    {
        private float share;

        public CooldownWipe()
        {
            AddToClassList("cooldown-wipe");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>The share (0..1) of the cooldown left; 0 hides it.</summary>
        public float Share
        {
            get { return share; }
            set
            {
                value = Mathf.Clamp01(value);
                if (Mathf.Abs(value - share) < 0.002f) return;
                share = value;
                EnableInClassList("hidden", share <= 0f);
                MarkDirtyRepaint();
            }
        }

        private void Draw(MeshGenerationContext ctx)
        {
            if (share <= 0f) return;
            var r = contentRect;
            if (r.width <= 0f || r.height <= 0f) return;
            Vector2 c = r.center;
            // Big enough to reach the tile's corners; the element clips it (overflow: hidden).
            float radius = Mathf.Sqrt(r.width * r.width + r.height * r.height) * 0.5f + 1f;
            var p = ctx.painter2D;
            p.fillColor = resolvedStyle.color;
            p.BeginPath();
            p.MoveTo(c);
            // The left share ends at the top: from (1 - share) of a turn clockwise from 12 o'clock, round to 12.
            float start = -90f + 360f * (1f - share), end = 270f;
            p.Arc(c, radius, start, end);
            p.ClosePath();
            p.Fill();
        }
    }
}
