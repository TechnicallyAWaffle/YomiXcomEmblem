using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A bar for the battle HUD (UI Toolkit): a fill from the left, optionally a shield's stretch after it, a divider tick
    /// (Temperance's execution threshold) and thin segment lines every SegmentSize of 'max'. Its look is USS (Assets/UI/Theme/HudBar.uss:
    /// hud-bar, hud-bar__fill, __shield, __tick, __segment); code sets only the geometry (fill and stretch widths, line
    /// places) and, for a colour that comes from data (a status's), the fill's colour.
    /// </summary>
    [UxmlElement]
    public partial class HudBar : VisualElement
    {
        public const string UssClass = "hud-bar";
        /// <summary>How much health or strain each segment of a bar stands for.</summary>
        public const float SegmentSize = 10f;
        /// <summary>Segments closer than this (panel units) are too many to tell apart: none are drawn.</summary>
        public const float MinSegmentWidth = 2.5f;

        private readonly VisualElement fill, shield, tick, segments;
        private float fillShare = -1f, shieldStart = -1f, shieldWidth = -1f, tickAt = -2f, segmentMax = -1f, segmentWidth = -1f;
        private Color? fillColor;

        public HudBar()
        {
            AddToClassList(UssClass);
            pickingMode = PickingMode.Ignore;
            fill = Part("hud-bar__fill");
            shield = Part("hud-bar__shield");
            segments = Part("hud-bar__segments");
            tick = Part("hud-bar__tick");
            shield.AddToClassList("hidden");
            tick.AddToClassList("hidden");
            RegisterCallback<GeometryChangedEvent>(e => { if (segmentMax > 0f) Segments(segmentMax, true); });
        }

        private VisualElement Part(string ussClass)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(ussClass);
            Add(e);
            return e;
        }

        /// <summary>How full (0..1).</summary>
        public void Fill(float share)
        {
            share = Mathf.Clamp01(share);
            if (Mathf.Approximately(share, fillShare)) return;
            fillShare = share;
            fill.style.width = Length.Percent(share * 100f);
        }

        /// <summary>The fill's colour, when it comes from data (null: the USS's).</summary>
        public void FillColor(Color? color)
        {
            if (color == fillColor) return;
            fillColor = color;
            fill.style.backgroundColor = color.HasValue ? new StyleColor(color.Value) : new StyleColor(StyleKeyword.Null);
        }

        /// <summary>A shield's stretch: from 'start' for 'width' (shares of the bar; width 0: none).</summary>
        public void Shield(float start, float width)
        {
            if (Mathf.Approximately(start, shieldStart) && Mathf.Approximately(width, shieldWidth)) return;
            shieldStart = start; shieldWidth = width;
            shield.EnableInClassList("hidden", width <= 0f);
            if (width <= 0f) return;
            shield.style.left = Length.Percent(Mathf.Clamp01(start) * 100f);
            shield.style.width = Length.Percent(Mathf.Clamp01(width) * 100f);
        }

        /// <summary>The divider at 'at' (a share of the bar; 0 or less: none).</summary>
        public void Tick(float at)
        {
            if (Mathf.Approximately(at, tickAt)) return;
            tickAt = at;
            tick.EnableInClassList("hidden", at <= 0f);
            if (at > 0f) tick.style.left = Length.Percent(Mathf.Clamp01(at) * 100f);
        }

        /// <summary>
        /// Lines every SegmentSize of a bar standing for 'max' (0: none). Too close to tell apart (under
        /// MinSegmentWidth) and none are drawn.
        /// </summary>
        public void Segments(float max, bool force = false)
        {
            float width = resolvedStyle.width;
            if (!force && Mathf.Approximately(max, segmentMax) && Mathf.Approximately(width, segmentWidth)) return;
            segmentMax = max; segmentWidth = width;
            segments.Clear();
            if (max <= SegmentSize + 1e-3f || float.IsNaN(width) || width * SegmentSize / max < MinSegmentWidth) return;
            for (float v = SegmentSize; v < max - 1e-3f; v += SegmentSize)
            {
                var line = new VisualElement { pickingMode = PickingMode.Ignore };
                line.AddToClassList("hud-bar__segment");
                line.style.left = Length.Percent(v / max * 100f);
                segments.Add(line);
            }
        }

        /// <summary>A strain bar: a segment per 10, flashing while it is full ('flash' false: never, as for the fallen). Real
        /// time, so it flashes while the battle is held for orders too.</summary>
        public void Strain(float strain, float max, bool flash = true)
        {
            Fill(max > 0f ? strain / max : 0f);
            Segments(max);
            bool full = flash && max > 0f && strain >= max - 1e-3f;
            EnableInClassList("hud-bar--flash", full && Mathf.Repeat(Time.unscaledTime * 3f, 1f) < 0.5f);
        }

        /// <summary>A health bar: health in its fill, the shield's stretch after it, the bar standing for max health or for
        /// health and shield together when they come to more; 'executeAt' (a share of max health) puts the divider there.</summary>
        public void Health(float health, float shieldAmount, float max, float executeAt)
        {
            health = Mathf.Max(0f, health); shieldAmount = Mathf.Max(0f, shieldAmount);
            float scale = Mathf.Max(max, health + shieldAmount);
            Fill(scale > 0f ? health / scale : 0f);
            Shield(scale > 0f ? health / scale : 0f, scale > 0f && shieldAmount > 0f ? Mathf.Max(0.01f, shieldAmount / scale) : 0f);
            Tick(executeAt > 0f && scale > 0f ? executeAt * max / scale : 0f);
            Segments(scale);
        }
    }
}
