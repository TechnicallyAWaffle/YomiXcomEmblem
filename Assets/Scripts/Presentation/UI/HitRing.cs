using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// An attack's chance to land, as a hollow pie: green for the chance, red for the rest, the percentage in the middle.
    /// When it appears (or is about another attack: the 'restart' of Show) both sides fill from 12 o'clock, green clockwise
    /// and red the other way, meeting after FillSeconds. Drawn with Painter2D; its colours are USS variables
    /// (--hit-ring-hit, --hit-ring-miss) and its size the element's (hit-ring in Orders.uss).
    /// </summary>
    [UxmlElement]
    public partial class HitRing : VisualElement
    {
        /// <summary>Real seconds the two sides take to meet.</summary>
        public const float FillSeconds = 0.2f;
        private const float Thickness = 7f;

        private static readonly CustomStyleProperty<Color> HitColor = new CustomStyleProperty<Color>("--hit-ring-hit");
        private static readonly CustomStyleProperty<Color> MissColor = new CustomStyleProperty<Color>("--hit-ring-miss");

        private readonly Label percent;
        private Color hit = Color.green, miss = Color.red;
        private float chance = -1f, filled, startedAt;

        public HitRing()
        {
            AddToClassList("hit-ring");
            pickingMode = PickingMode.Ignore;
            percent = new Label { pickingMode = PickingMode.Ignore };
            percent.AddToClassList("hit-ring__percent");
            Add(percent);
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(e =>
            {
                Color c;
                if (e.customStyle.TryGetValue(HitColor, out c)) hit = c;
                if (e.customStyle.TryGetValue(MissColor, out c)) miss = c;
                MarkDirtyRepaint();
            });
        }

        /// <summary>Show 'share' (0..1), every frame it is up. 'restart': fill from empty again.</summary>
        public void Show(float share, bool restart)
        {
            share = Mathf.Clamp01(share);
            if (restart) { startedAt = Time.unscaledTime; filled = -1f; }   // real time: the battle is held for orders
            float t = Mathf.Clamp01((Time.unscaledTime - startedAt) / FillSeconds);
            t = 1f - (1f - t) * (1f - t);   // a slight ease out
            if (Mathf.Approximately(t, filled) && Mathf.Approximately(share, chance)) return;
            filled = t;
            chance = share;
            percent.text = GameText.Format("orders.preview.percent", "{0:0}%", share * 100f);
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (chance < 0f || r.width <= 0f || r.height <= 0f) return;
            float radius = (Mathf.Min(r.width, r.height) - Thickness) * 0.5f;
            var p = ctx.painter2D;
            p.lineWidth = Thickness;
            p.lineCap = LineCap.Butt;
            Arc(p, r.center, radius, -90f, -90f + 360f * chance * filled, hit);
            Arc(p, r.center, radius, -90f - 360f * (1f - chance) * filled, -90f, miss);
        }

        private static void Arc(Painter2D p, Vector2 center, float radius, float from, float to, Color color)
        {
            if (to - from < 0.5f) return;
            p.strokeColor = color;
            p.BeginPath();
            p.Arc(center, radius, from, to);
            p.Stroke();
        }
    }
}
