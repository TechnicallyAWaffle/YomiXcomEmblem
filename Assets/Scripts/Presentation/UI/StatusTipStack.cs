using System.Collections.Generic;
using TacticsGame.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The popups beside an ability or Etching popup, one for each status its text names (StatusRichText.PopupIds), stacked
    /// top to bottom. Each one shows the status's name in its colour and its catalog description, styled the same way.
    /// It sits to the right of what it is beside, or to the left when there is no room, kept on screen. Styled in
    /// Assets/UI/Theme/StatusTip.uss.
    /// AbilityTipElement keeps one beside itself. Other popups (the Etching list, the campaign's hover text, the enemy
    /// inspect list) own one: Show what to pop up, and Beside what it goes next to.
    /// Beside an Etching it starts with a card of the Etching's stats (Show(EtchingStats)).
    /// </summary>
    [UxmlElement]
    public partial class StatusTipStack : VisualElement
    {
        public const float Gap = 6f, Margin = 4f;

        private readonly List<string> shown = new List<string>();
        private EtchingStats etching;   // the card on top; null: statuses alone
        private VisualElement anchor;
        private Vector2 at;
        private bool placed, left;
        private UiSpace.SteadySize steady;

        public StatusTipStack()
        {
            AddToClassList("status-tips");
            AddToClassList("hidden");
            pickingMode = PickingMode.Ignore;
            RegisterCallback<GeometryChangedEvent>(_ => Place());
            // What it is beside can move without it being laid out again (its popup's container is placed): keep up.
            schedule.Execute(Place).Every(16);
        }

        /// <summary>Whether it has popups up.</summary>
        public bool Showing { get { return shown.Count > 0 || (etching != null && !etching.Empty); } }

        /// <summary>Show a popup for each of 'ids' (null or none: hide). The same list again changes nothing.</summary>
        public void Show(IList<string> ids) { Show(ids, null); }

        /// <summary>Show an Etching's stats, then a popup for each status it names (null: hide). Build 'e' once per hover: the
        /// same one again changes nothing.</summary>
        public void Show(EtchingStats e) { Show(e != null ? e.Statuses : null, e); }

        private void Show(IList<string> ids, EtchingStats e)
        {
            int n = ids != null ? ids.Count : 0;
            bool same = n == shown.Count && e == etching;
            for (int i = 0; same && i < n; i++) same = ids[i] == shown[i];
            if (same) return;
            shown.Clear();
            etching = e;
            if (ids != null) shown.AddRange(ids);
            Clear();
            EnableInClassList("hidden", !Showing);
            if (!Showing) return;
            if (e != null && !e.Empty) Add(Card(e));
            foreach (var id in shown) Add(Card(id));
            placed = left = false;
            style.visibility = Visibility.Hidden;   // until it has a size and is placed
        }

        /// <summary>Keep it beside 'e' (null: nowhere): to its right, or its left when the right has no room. Its top is
        /// level with e's, moved up if it would run off the bottom. It follows e as e (or anything holding it) moves.</summary>
        public void Beside(VisualElement e)
        {
            if (e == anchor) return;
            anchor = e;
            Place();
        }

        private void Place()
        {
            if (!Showing || panel == null || parent == null || anchor == null || anchor.panel != panel) return;
            var a = anchor.worldBound;
            if (float.IsNaN(a.width) || a.width <= 0f) return;
            float w = resolvedStyle.width, h = resolvedStyle.height;
            if (float.IsNaN(w) || float.IsNaN(h) || w <= 0f || h <= 0f) return;   // not laid out yet
            var size = steady.Of(this, w, h);
            w = size.x; h = size.y;
            var screen = panel.visualTree.worldBound;
            float px = UiSpace.Pixel(this);
            // Once on the left it stays there until the right has room to spare: a pixel's difference never flips it.
            left = a.xMax + Gap + w > screen.xMax - Margin - (left ? 8f : 0f);
            float x = left ? a.xMin - Gap - w : a.xMax + Gap;
            if (x < screen.xMin + Margin) x = Mathf.Max(screen.xMin + Margin, screen.xMax - Margin - w);
            float y = Mathf.Clamp(a.yMin, screen.yMin + Margin, Mathf.Max(screen.yMin + Margin, screen.yMax - Margin - h));
            var local = parent.WorldToLocal(UiSpace.Snap(this, new Vector2(x, y))) - new Vector2(parent.resolvedStyle.borderLeftWidth, parent.resolvedStyle.borderTopWidth);
            // Only a real move (more than a pixel) sets it again: placing it fires GeometryChanged, which places it again.
            if (!placed || Mathf.Abs(at.x - local.x) > px * 1.25f || Mathf.Abs(at.y - local.y) > px * 1.25f)
            {
                at = local;
                style.left = local.x;
                style.top = local.y;
            }
            if (!placed) { placed = true; style.visibility = StyleKeyword.Null; }
        }

        /// <summary>An Etching's card: the abilities it is on, its words, then a row for each number.</summary>
        private static VisualElement Card(EtchingStats e)
        {
            var card = new VisualElement { pickingMode = PickingMode.Ignore };
            card.AddToClassList("status-tip");
            foreach (var a in e.On)
            {
                string name = CampaignScreens.PairName(a);
                var row = Row(card, "etching-stats__ability");
                row.Add(EtchingTile.IconOf(a.Icon, name));
                Text(Row(row, "etching-stats__ability-text"), name, "etching-stats__ability-name");
            }
            if (!string.IsNullOrEmpty(e.Body)) Text(Row(card, "etching-stats__words"), e.Body, "etching-stats__body");
            foreach (var c in e.Cells)
            {
                var row = Row(card, "etching-stats__row");
                Text(Row(row, "etching-stats__label-box"), c.Label, "etching-stats__label");
                Text(row, c.Value, "etching-stats__value");
            }
            if (!string.IsNullOrEmpty(e.Note)) Text(Row(card, "etching-stats__after"), e.Note, "etching-stats__note");
            if (!string.IsNullOrEmpty(e.Warning)) Text(Row(card, "etching-stats__after"), e.Warning, "etching-stats__warning");
            return card;
        }

        private static VisualElement Row(VisualElement into, string cls)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList(cls);
            into.Add(row);
            return row;
        }

        private static void Text(VisualElement into, string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = true };
            l.AddToClassList(cls);
            into.Add(l);
        }

        private static VisualElement Card(string id)
        {
            var card = new VisualElement { pickingMode = PickingMode.Ignore };
            card.AddToClassList("status-tip");
            var color = StatusRichText.ColorOf(id);
            card.style.borderLeftColor = color;   // the status's own colour
            var title = new Label(StatusDisplay.NameOf(id).ToUpperInvariant()) { pickingMode = PickingMode.Ignore };
            title.AddToClassList("status-tip__title");
            title.style.color = color;
            card.Add(title);
            var body = new Label(StatusRichText.Format(StatusGlossary.Describe(id) ?? "")) { pickingMode = PickingMode.Ignore, enableRichText = true };
            body.AddToClassList("status-tip__body");
            card.Add(body);
            return card;
        }
    }
}
