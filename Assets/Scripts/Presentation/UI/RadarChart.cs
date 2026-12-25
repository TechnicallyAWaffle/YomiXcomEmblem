using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A radar chart: a value (0 to 'max') along each of its axes, spread evenly round from the top, over a web with a ring for
    /// every whole step, with each axis's name and value past its end. It opens out from the middle over OpenSeconds from the
    /// moment it is given ('since', unscaled time), so one rebuilt meanwhile goes on from where it was. Its size and colours
    /// are USS (Campaign.uss: radar-chart, --radar-web, --radar-line, --radar-fill).
    /// </summary>
    public class RadarChart : VisualElement
    {
        public const float OpenSeconds = 0.5f;
        private const float LabelRoom = 34f;

        private static readonly CustomStyleProperty<Color> WebColor = new CustomStyleProperty<Color>("--radar-web");
        private static readonly CustomStyleProperty<Color> LineColor = new CustomStyleProperty<Color>("--radar-line");
        private static readonly CustomStyleProperty<Color> FillColor = new CustomStyleProperty<Color>("--radar-fill");

        private readonly KeyValuePair<string, float>[] axes;
        private readonly List<Label> labels = new List<Label>();
        private readonly float max, since;
        private Color web = Color.gray, line = Color.white, fill = Color.clear;

        public RadarChart(KeyValuePair<string, float>[] axes, float max, float since)
        {
            this.axes = axes;
            this.max = Mathf.Max(1f, max);
            this.since = since;
            AddToClassList("radar-chart");
            pickingMode = PickingMode.Ignore;
            foreach (var a in axes)
            {
                var l = new Label(a.Key + "\n<b>" + a.Value.ToString("0.#") + "</b>") { pickingMode = PickingMode.Ignore };
                l.AddToClassList("radar-chart__label");
                Add(l);
                labels.Add(l);
            }
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(e => PlaceLabels());
            RegisterCallback<CustomStyleResolvedEvent>(e =>
            {
                Color c;
                if (e.customStyle.TryGetValue(WebColor, out c)) web = c;
                if (e.customStyle.TryGetValue(LineColor, out c)) line = c;
                if (e.customStyle.TryGetValue(FillColor, out c)) fill = c;
                MarkDirtyRepaint();
            });
            bool settled = false;
            schedule.Execute(() => { settled = Opened >= 1f; MarkDirtyRepaint(); }).Every(16).Until(() => settled);
        }

        /// <summary>How far open it is (0..1), easing out.</summary>
        private float Opened
        {
            get { float k = 1f - Mathf.Clamp01((Time.unscaledTime - since) / OpenSeconds); return 1f - k * k * k; }
        }

        private Vector2 Middle { get { return contentRect.center; } }
        private float Radius { get { return Mathf.Max(1f, Mathf.Min(contentRect.width, contentRect.height) * 0.5f - LabelRoom); } }

        private Vector2 At(int axis, float share)
        {
            float a = Mathf.PI * 2f * axis / axes.Length - Mathf.PI * 0.5f;   // from the top, clockwise (y is down)
            return Middle + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (Radius * share);
        }

        private void PlaceLabels()
        {
            for (int i = 0; i < labels.Count; i++)
            {
                Vector2 way = (At(i, 1f) - Middle).normalized, at = At(i, 1f) + new Vector2(way.x * 42f, way.y * 20f);
                labels[i].style.left = at.x;
                labels[i].style.top = at.y;
            }
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            p.lineWidth = 1f;
            p.strokeColor = web;
            for (float ring = 1f; ring <= max; ring++) { Loop(p, i => ring / max); p.Stroke(); }
            for (int i = 0; i < axes.Length; i++)
            {
                p.BeginPath();
                p.MoveTo(Middle);
                p.LineTo(At(i, 1f));
                p.Stroke();
            }
            float open = Opened;
            p.lineWidth = 2f;
            p.strokeColor = line;
            p.fillColor = fill;
            Loop(p, i => axes[i].Value / max * open);
            p.Fill();
            p.Stroke();
            p.fillColor = line;
            for (int i = 0; i < axes.Length; i++)
            {
                p.BeginPath();
                p.Arc(At(i, axes[i].Value / max * open), 3.5f, 0f, 360f);
                p.Fill();
            }
        }

        private void Loop(Painter2D p, System.Func<int, float> share)
        {
            p.BeginPath();
            for (int i = 0; i < axes.Length; i++) if (i == 0) p.MoveTo(At(i, share(i))); else p.LineTo(At(i, share(i)));
            p.ClosePath();
        }
    }
}
