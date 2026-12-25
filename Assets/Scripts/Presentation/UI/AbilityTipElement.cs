using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The ability popup (the element; Core.AbilityTip is the data) (TipContent: AbilityTipView's sections), the one look it
    /// has in the orders UI (OrdersView) and on the campaign screens (CampaignScreens). A title (and tag; its colour is
    /// the ability's impact) with, while it is short, its windup, recovery and cooldown at the right, the words, then
    /// each section: USE chips, big headline cells, the stat grid, notes and text; a plain button's line of stats and warning
    /// last. Styled in Assets/UI/Theme/AbilityTip.uss. The popups that come up for an ability, and those of the statuses they
    /// name, are an AbilityTipGroup of these.
    /// The owner places it (style.left/top) and sets its width (Width): it starts at AbilityTipPanel.Width and widens
    /// (Widen) while it is taller than the room it has.
    /// </summary>
    [UxmlElement]
    public partial class AbilityTipElement : VisualElement
    {
        private const float MinCellWidth = 128f, CellGap = 4f;

        private readonly Label title, body, stats, warning;
        private readonly VisualElement sections, timing;
        private TipContent shown;
        private float width = AbilityTipPanel.Width;

        public AbilityTipElement()
        {
            AddToClassList("ability-tip");
            pickingMode = PickingMode.Ignore;
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("ability-tip__head");
            Add(head);
            title = Text("ability-tip__title", head);
            timing = new VisualElement { pickingMode = PickingMode.Ignore };
            timing.AddToClassList("ability-tip__timing");
            head.Add(timing);
            body = Text("ability-tip__body");
            sections = new VisualElement { pickingMode = PickingMode.Ignore };
            sections.AddToClassList("ability-tip__sections");
            Add(sections);
            stats = Text("ability-tip__stats");
            warning = Text("ability-tip__warning");
            style.width = width;
        }

        /// <summary>The statuses it has something to say about, for popups beside it (StatusTipStack); null when it shows nothing.</summary>
        public List<string> Statuses { get { return shown != null ? shown.Statuses : null; } }

        private Label Text(string cls, VisualElement into = null)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.AddToClassList(cls);
            (into ?? this).Add(l);
            return l;
        }

        /// <summary>The width it is laid out at.</summary>
        public float Width { get { return width; } }

        /// <summary>Show 'c' (null hides it); true if that changed anything. The same content again keeps the width it widened to.</summary>
        public bool Show(TipContent c)
        {
            EnableInClassList("hidden", c == null);
            if (c == null) { bool was = shown != null; shown = null; return was; }
            if (Same(c, shown)) return false;
            shown = c;
            SetWidth(AbilityTipPanel.Width);
            Build(c);
            return true;
        }

        /// <summary>A step wider (up to 'maxWidth'): for a popup taller than the room above its button.</summary>
        public bool Widen(float maxWidth)
        {
            if (width >= maxWidth - 0.5f) return false;
            SetWidth(Mathf.Min(maxWidth, width + 120f));
            if (shown != null) Build(shown);   // the grid's columns follow the width
            return true;
        }

        private void SetWidth(float w)
        {
            width = w;
            style.width = w;
        }

        private static bool Same(TipContent a, TipContent b)
        {
            if (a == null || b == null) return a == b;
            if (a.Title != b.Title || a.Tag != b.Tag || a.Body != b.Body || a.Stats != b.Stats || a.Warning != b.Warning || a.Impact != b.Impact) return false;
            if ((a.Timing == null) != (b.Timing == null) || (a.Timing != null && !a.Timing.Select(AbilityTipView.ValueText).SequenceEqual(b.Timing.Select(AbilityTipView.ValueText)))) return false;
            int na = a.Sections != null ? a.Sections.Count : 0, nb = b.Sections != null ? b.Sections.Count : 0;
            if (na != nb) return false;
            for (int i = 0; i < na; i++)
            {
                var x = a.Sections[i]; var y = b.Sections[i];
                if (x.Title != y.Title || x.Kind != y.Kind || x.Text != y.Text || x.Cells.Count != y.Cells.Count || x.Notes.Count != y.Notes.Count) return false;
                for (int j = 0; j < x.Cells.Count; j++) if (x.Cells[j].Label != y.Cells[j].Label || x.Cells[j].Value != y.Cells[j].Value || x.Cells[j].Change != y.Cells[j].Change) return false;
                for (int j = 0; j < x.Notes.Count; j++) if (x.Notes[j] != y.Notes[j]) return false;
            }
            return true;
        }

        private void Build(TipContent c)
        {
            title.text = string.IsNullOrEmpty(c.Tag) ? c.Title : c.Title + "  <color=#B9A6E6>(" + c.Tag + ")</color>";
            title.EnableInClassList("ability-tip__title--light", c.Impact == ImpactType.Light);
            title.EnableInClassList("ability-tip__title--heavy", c.Impact == ImpactType.Heavy);
            timing.Clear();
            if (c.Timing != null)
                foreach (var t in c.Timing)
                {
                    var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                    icon.AddToClassList("ability-tip__timing-icon");
                    icon.AddToClassList("ability-tip__timing-icon--" + t.Kind);
                    timing.Add(icon);
                    Text("ability-tip__timing-value", timing).text = AbilityTipView.ValueText(t);
                }
            Set(body, c.Body);
            Set(stats, c.Stats);
            Set(warning, c.Warning);
            sections.Clear();
            if (c.Sections == null) return;
            float inner = width - 18f;
            int cols = Mathf.Max(3, Mathf.FloorToInt((inner + CellGap) / (MinCellWidth + CellGap)));
            foreach (var s in c.Sections) sections.Add(Section(s, cols));
        }

        private static void Set(Label l, string text)
        {
            l.EnableInClassList("hidden", string.IsNullOrEmpty(text));
            l.text = text ?? "";
        }

        private VisualElement Section(TipSection s, int cols)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.AddToClassList("ability-tip__section");
            if (!string.IsNullOrEmpty(s.Title)) Text("ability-tip__section-title", box).text = s.Title;
            int per = s.Kind == TipSectionKind.Chips ? cols + 2 : s.Kind == TipSectionKind.Headline ? Mathf.Max(1, Mathf.Min(AbilityTipView.MaxHeadline, s.Cells.Count)) : cols;
            if (s.Cells.Count > 0)
            {
                var grid = new VisualElement { pickingMode = PickingMode.Ignore };
                grid.AddToClassList("ability-tip__grid");
                box.Add(grid);
                for (int i = 0; i < s.Cells.Count; i++)
                {
                    var cell = new VisualElement { pickingMode = PickingMode.Ignore };
                    cell.AddToClassList("ability-tip__cell");
                    cell.AddToClassList(s.Kind == TipSectionKind.Chips ? "ability-tip__cell--chip" : s.Kind == TipSectionKind.Headline ? "ability-tip__cell--big" : "ability-tip__cell--grid");
                    // Cells per row: a share of the row each, the gap between them (the last of a row has none).
                    cell.style.width = Length.Percent(100f / per);
                    var inner = new VisualElement { pickingMode = PickingMode.Ignore };
                    inner.AddToClassList("ability-tip__cell-inner");
                    cell.Add(inner);
                    var c = s.Cells[i];
                    if (s.Kind == TipSectionKind.Headline)
                    {
                        Text("ability-tip__big-value", inner).text = AbilityTipView.ValueText(c);
                        Text("ability-tip__big-label", inner).text = c.Label;
                    }
                    else
                    {
                        Text("ability-tip__cell-label", inner).text = c.Label;
                        Text("ability-tip__cell-value", inner).text = AbilityTipView.ValueText(c);
                    }
                    grid.Add(cell);
                }
            }
            if (s.Notes.Count > 0) Text("ability-tip__note", box).text = string.Join("\n", s.Notes.Select(n => "• " + n).ToArray());
            if (!string.IsNullOrEmpty(s.Text)) Text("ability-tip__note", box).text = s.Text;
            return box;
        }
    }
}
