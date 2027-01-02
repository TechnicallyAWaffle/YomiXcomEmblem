using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A bar for the battle HUD (UI Toolkit): a fill from the left, optionally a shield's stretch after it, divider ticks
    /// (Temperance's execution threshold, where UNMAKE Unravels it) and thin segment lines every SegmentSize of 'max'. Its look is USS (Assets/UI/Theme/HudBar.uss:
    /// hud-bar, hud-bar__fill, __shield, __tick, __tick--unravel, __segment); code sets only the geometry (fill and stretch widths, line
    /// places) and, for a colour that comes from data (a status's), the fill's colour.
    /// </summary>
    [UxmlElement]
    public partial class HudBar : VisualElement
    {
        public const string UssClass = "hud-bar";
        /// <summary>How much health or strain each segment of a bar stands for.</summary>
        public const float SegmentSize = 10f;
        /// <summary>Real seconds of one pulse of a Pending stretch.</summary>
        public const float PulseSeconds = 0.9f;
        /// <summary>Segments closer than this (panel units) are too many to tell apart: none are drawn.</summary>
        public const float MinSegmentWidth = 2.5f;

        private readonly VisualElement fill, shield, tick, unravelTick, segments, pending;
        private float pendingFrom = -1f, pendingWidth = -1f;
        private float fillShare = -1f, shieldStart = -1f, shieldWidth = -1f, tickAt = -2f, unravelAt = -2f, segmentMax = -1f, segmentWidth = -1f;
        private Color? fillColor;

        public HudBar()
        {
            AddToClassList(UssClass);
            pickingMode = PickingMode.Ignore;
            fill = Part("hud-bar__fill");
            pending = Part("hud-bar__pending");
            pending.AddToClassList("hidden");
            shield = Part("hud-bar__shield");
            segments = Part("hud-bar__segments");
            tick = Part("hud-bar__tick");
            unravelTick = Part("hud-bar__tick");
            unravelTick.AddToClassList("hud-bar__tick--unravel");
            unravelTick.AddToClassList("hidden");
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

        /// <summary>A stretch about to go or come (what an ability being aimed would do), pulsing: from 'from' to 'to' (shares
        /// of the bar; none: not shown).</summary>
        public void Pending(float from, float to)
        {
            from = Mathf.Clamp01(from); to = Mathf.Clamp01(to);
            float width = Mathf.Max(0f, to - from);
            if (width > 0f) pending.style.opacity = 0.2f + 0.8f * (0.5f + 0.5f * Mathf.Cos(Time.unscaledTime * 2f * Mathf.PI / PulseSeconds));   // per frame
            if (Mathf.Approximately(from, pendingFrom) && Mathf.Approximately(width, pendingWidth)) return;
            pendingFrom = from; pendingWidth = width;
            pending.EnableInClassList("hidden", width <= 0f);
            pending.style.left = Length.Percent(from * 100f);
            pending.style.width = Length.Percent(width * 100f);
        }

        /// <summary>The divider at 'at' (a share of the bar; 0 or less: none).</summary>
        public void Tick(float at) { Put(tick, at, ref tickAt); }

        private static void Put(VisualElement divider, float at, ref float was)
        {
            if (Mathf.Approximately(at, was)) return;
            was = at;
            divider.EnableInClassList("hidden", at <= 0f);
            if (at > 0f) divider.style.left = Length.Percent(Mathf.Clamp01(at) * 100f);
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
        public void Strain(float strain, float max, bool flash = true, float change = 0f)
        {
            float after = Mathf.Clamp(strain + change, 0f, Mathf.Max(0f, max));
            Fill(max > 0f ? Mathf.Min(strain, after) / max : 0f);
            Pending(max > 0f ? Mathf.Min(strain, after) / max : 0f, max > 0f ? Mathf.Max(strain, after) / max : 0f);
            Segments(max);
            bool full = flash && max > 0f && strain >= max - 1e-3f;
            EnableInClassList("hud-bar--flash", full && Mathf.Repeat(Time.unscaledTime * 3f, 1f) < 0.5f);
        }

        /// <summary>A health bar: health in its fill, the shield's stretch after it, the bar standing for max health or for
        /// health and shield together when they come to more; 'executeAt' (a share of max health) puts the divider there.</summary>
        /// <param name="unravelsAt">The share of max health UNMAKE Unravels it at (0: none): a divider of its own.</param>
        /// <param name="lose">Health about to be lost (below 0: regained) and shield about to be used up: the stretch pulses.</param>
        public void Health(float health, float shieldAmount, float max, float executeAt, float unravelsAt = 0f, float lose = 0f, float loseShield = 0f)
        {
            health = Mathf.Max(0f, health); shieldAmount = Mathf.Max(0f, shieldAmount);
            float scale = Mathf.Max(max, health + shieldAmount);
            float after = Mathf.Clamp(health - lose, 0f, Mathf.Max(health, max));
            Fill(scale > 0f ? Mathf.Min(health, after) / scale : 0f);
            Pending(scale > 0f ? Mathf.Min(health, after) / scale : 0f, scale > 0f ? Mathf.Max(health, after) / scale : 0f);
            float kept = Mathf.Max(0f, shieldAmount - loseShield);
            Shield(scale > 0f ? health / scale : 0f, scale > 0f && kept > 0f ? Mathf.Max(0.01f, kept / scale) : 0f);
            Tick(executeAt > 0f && scale > 0f ? executeAt * max / scale : 0f);
            Put(unravelTick, unravelsAt > 0f && scale > 0f ? unravelsAt * max / scale : 0f, ref unravelAt);
            Segments(scale);
        }
    }
}
